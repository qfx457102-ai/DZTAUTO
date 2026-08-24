namespace WdaProductionClient;

/// <summary>
/// Owns the long-lived lifecycle of one iPhone inside the Windows controller. Video reconnects are
/// independent from WDA and AFC. The raw H.264 data plane and tiny profile-control plane are forwarded
/// separately so video remains standard Annex-B while mode changes stay reliable and idempotent.
/// </summary>
public sealed class IosDeviceSession : IAsyncDisposable
{
    private readonly string _udid;
    private readonly IUsbPortForwarder _forwarder;
    private readonly H264TcpReceiver _video;
    private readonly DeviceVideoPorts _ports;
    private IAsyncDisposable? _videoForward;
    private IAsyncDisposable? _videoControlForward;
    private IAsyncDisposable? _thumbnailForward;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IosDeviceSession(string udid, IUsbPortForwarder forwarder, H264TcpReceiver video, DeviceVideoPorts? ports = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(udid);
        _udid = udid;
        _forwarder = forwarder ?? throw new ArgumentNullException(nameof(forwarder));
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _ports = ports ?? DeviceVideoPorts.Default;
    }

    public async Task StartVideoAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _videoForward ??= await _forwarder.ForwardAsync(_udid, _ports.DeviceVideoPort, _ports.LocalVideoPort, cancellationToken).ConfigureAwait(false);
            _videoControlForward ??= await _forwarder.ForwardAsync(_udid, _ports.DeviceControlPort, _ports.LocalControlPort, cancellationToken).ConfigureAwait(false);
            await _video.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DisposeForwardsAsync().ConfigureAwait(false);
            throw;
        }
        finally { _gate.Release(); }
    }

    public async Task EnsureThumbnailForwardAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _thumbnailForward ??= await _forwarder.ForwardAsync(_udid, _ports.DeviceThumbnailPort, _ports.LocalThumbnailPort, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task StopThumbnailForwardAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_thumbnailForward is not null)
            {
                await _thumbnailForward.DisposeAsync().ConfigureAwait(false);
                _thumbnailForward = null;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task StopVideoAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _video.StopAsync(cancellationToken).ConfigureAwait(false);
            await DisposeForwardsAsync().ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task DisposeForwardsAsync()
    {
        if (_videoControlForward is not null)
        {
            await _videoControlForward.DisposeAsync().ConfigureAwait(false);
            _videoControlForward = null;
        }
        if (_videoForward is not null)
        {
            await _videoForward.DisposeAsync().ConfigureAwait(false);
            _videoForward = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _video.DisposeAsync().ConfigureAwait(false);
            if (_thumbnailForward is not null) { await _thumbnailForward.DisposeAsync().ConfigureAwait(false); _thumbnailForward = null; }
            await DisposeForwardsAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
