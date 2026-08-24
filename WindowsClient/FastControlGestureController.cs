using System.Diagnostics;
namespace WdaProductionClient;

/// <summary>
/// Converts WinUI pointer press/move/release into one atomic XCTest gesture. Intermediate mouse moves are
/// intentionally not sent over USB; this prevents hundreds of pointer events from becoming a control backlog.
/// </summary>
public sealed class FastControlGestureController
{
    private readonly FastControlClient _client;
    private readonly float _dragThresholdPoints;
    private PointerState? _active;

    public FastControlGestureController(FastControlClient client, float dragThresholdPoints = 6f)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _dragThresholdPoints = Math.Max(1, dragThresholdPoints);
    }

    public void PointerPressed(float deviceX, float deviceY)
    {
        _active = new PointerState(deviceX, deviceY, deviceX, deviceY, Stopwatch.GetTimestamp());
    }

    public void PointerMoved(float deviceX, float deviceY)
    {
        if (_active is { } current) _active = current with { LastX = deviceX, LastY = deviceY };
    }

    public async Task PointerReleasedAsync(float deviceX, float deviceY, CancellationToken cancellationToken = default)
    {
        if (_active is not { } current) return;
        _active = null;
        float dx = deviceX - current.StartX, dy = deviceY - current.StartY;
        float distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < _dragThresholdPoints)
        {
            _ = await _client.TapAsync(deviceX, deviceY, cancellationToken).ConfigureAwait(false);
            return;
        }
        var elapsed = Stopwatch.GetElapsedTime(current.StartTimestamp);
        var duration = TimeSpan.FromMilliseconds(Math.Clamp(elapsed.TotalMilliseconds, 40, 10000));
        _ = await _client.DragAsync(current.StartX, current.StartY, deviceX, deviceY, duration, cancellationToken).ConfigureAwait(false);
    }

    public void Cancel() => _active = null;

    private sealed record PointerState(float StartX, float StartY, float LastX, float LastY, long StartTimestamp);
}
