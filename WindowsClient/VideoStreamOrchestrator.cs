using System.Collections.Concurrent;

namespace WdaProductionClient;

/// <summary>
/// Global farm-level video scheduler. Exactly the selected device receives Focus H.264 by default;
/// hovered devices may be PreFocus; visible cards receive low-frequency JPEG snapshots; invisible
/// cards receive no visual traffic. The scheduler prevents a UI with dozens of devices from
/// accidentally creating dozens of 1080p/30fps decoders.
/// </summary>
public sealed class VideoStreamOrchestrator : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, DeviceVideoRegistration> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly IThumbnailProvider _thumbnails;
    private readonly VideoResourceBudget _budget;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _reconcileGate = new(1, 1);
    private readonly SemaphoreSlim _thumbnailConcurrency = new(4, 4);
    private readonly Task _previewLoop;

    public event Action<string, Exception>? ModeTransitionFailed;

    public VideoStreamOrchestrator(IThumbnailProvider thumbnails, VideoResourceBudget? budget = null)
    {
        _thumbnails = thumbnails ?? throw new ArgumentNullException(nameof(thumbnails));
        _budget = budget ?? new VideoResourceBudget();
        _budget.Validate();
        _previewLoop = PreviewLoopAsync(_cts.Token);
    }

    public void Register(DeviceVideoRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (!_devices.TryAdd(registration.Udid, registration)) throw new InvalidOperationException($"Device {registration.Udid} is already registered.");
    }

    public async Task UnregisterAsync(string udid, CancellationToken cancellationToken = default)
    {
        if (!_devices.TryRemove(udid, out var registration)) return;
        registration.ModeCts?.Cancel();
        await ApplyModeAsync(registration, DeviceVideoMode.Off, cancellationToken).ConfigureAwait(false);
        await registration.Session.StopThumbnailForwardAsync(cancellationToken).ConfigureAwait(false);
        registration.Gate.Dispose();
    }

    public async Task UpdateUiStateAsync(string udid, bool isVisible, bool isHovered, bool isSelected,
        CancellationToken cancellationToken = default)
    {
        if (!_devices.TryGetValue(udid, out var registration)) throw new KeyNotFoundException(udid);
        registration.IsVisible = isVisible;
        registration.IsHovered = isHovered;
        if (isSelected)
        {
            foreach (var other in _devices.Values) other.IsSelected = false;
            registration.IsSelected = true;
        }
        else registration.IsSelected = false;
        await ReconcileAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken = default)
    {
        await _reconcileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var selected = _devices.Values.Where(d => d.IsSelected).Take(_budget.MaxFocusStreams).ToHashSet();
            var prefocus = _devices.Values.Where(d => !selected.Contains(d) && d.IsVisible && d.IsHovered)
                .Take(_budget.MaxPreFocusStreams).ToHashSet();

            var transportTasks = new List<Task>();
            foreach (var device in _devices.Values)
            {
                var target = selected.Contains(device) ? DeviceVideoMode.Focus
                    : prefocus.Contains(device) ? DeviceVideoMode.PreFocus
                    : DeviceVideoMode.Off; // Cards use snapshots rather than continuous H.264.
                if (device.AppliedMode != target) _ = DebouncedApplyAsync(device, target, _cts.Token);

                // Keep the tiny 9202 forward only while a non-selected card is actually visible.
                transportTasks.Add(device.IsVisible && !device.IsSelected
                    ? device.Session.EnsureThumbnailForwardAsync(cancellationToken)
                    : device.Session.StopThumbnailForwardAsync(cancellationToken));
            }
            await Task.WhenAll(transportTasks).ConfigureAwait(false);
        }
        finally { _reconcileGate.Release(); }
    }

    private async Task DebouncedApplyAsync(DeviceVideoRegistration device, DeviceVideoMode mode, CancellationToken lifetimeToken)
    {
        device.ModeCts?.Cancel();
        device.ModeCts?.Dispose();
        device.ModeCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
        var token = device.ModeCts.Token;
        try
        {
            await Task.Delay(_budget.ModeDebounce, token).ConfigureAwait(false);
            await ApplyModeAsync(device, mode, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { ModeTransitionFailed?.Invoke(device.Udid, ex); }
    }

    private static async Task ApplyModeAsync(DeviceVideoRegistration device, DeviceVideoMode mode, CancellationToken cancellationToken)
    {
        await device.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (device.AppliedMode == mode) return;
            if (mode is DeviceVideoMode.Focus or DeviceVideoMode.PreFocus)
            {
                await device.Session.StartVideoAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                await device.ControlClient.SetModeAsync(mode, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                try { await device.ControlClient.SetModeAsync(DeviceVideoMode.Off, cancellationToken).ConfigureAwait(false); }
                catch { /* control forward may already be gone; StopVideo still releases local resources */ }
                await device.Session.StopVideoAsync(cancellationToken).ConfigureAwait(false);
            }
            device.AppliedMode = mode;
        }
        finally { device.Gate.Release(); }
    }

    private async Task PreviewLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            var candidates = _devices.Values
                .Where(d => d.IsVisible && !d.IsSelected)
                .OrderByDescending(d => d.IsHovered)
                .ThenBy(d => d.LastThumbnailAt)
                .Take(_budget.MaxVisibleThumbnailRefreshes)
                .ToArray();

            var work = candidates.Select(d => RefreshThumbnailIfDueAsync(d, now, cancellationToken));
            try { await Task.WhenAll(work).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch { /* per-device failures are swallowed below; keep farm scheduler alive */ }
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RefreshThumbnailIfDueAsync(DeviceVideoRegistration device, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var interval = device.IsHovered ? _budget.HoverThumbnailInterval : _budget.ThumbnailInterval;
        if (now - device.LastThumbnailAt < interval) return;
        await _thumbnailConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-check after waiting so a card scrolled off-screen does not consume work.
            if (!device.IsVisible || device.IsSelected) return;
            var frame = await _thumbnails.CaptureAsync(device.Udid, 240, 426, cancellationToken).ConfigureAwait(false);
            device.LatestPreview = frame;
            device.LastThumbnailAt = DateTimeOffset.UtcNow;
            device.RaisePreview(frame);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            // A single WDA screenshot failure must never stop other device previews.
            device.LastThumbnailAt = DateTimeOffset.UtcNow;
        }
        finally { _thumbnailConcurrency.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await _previewLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        foreach (var device in _devices.Values)
        {
            try { await ApplyModeAsync(device, DeviceVideoMode.Off, CancellationToken.None).ConfigureAwait(false); } catch { }
            try { await device.Session.StopThumbnailForwardAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            device.ModeCts?.Dispose();
            device.Gate.Dispose();
        }
        _devices.Clear();
        _thumbnailConcurrency.Dispose();
        _reconcileGate.Dispose();
        _cts.Dispose();
    }
}
