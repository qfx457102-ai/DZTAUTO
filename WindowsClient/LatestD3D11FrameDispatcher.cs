namespace WdaProductionClient;

/// <summary>
/// Capacity-one GPU frame handoff. Publishing a newer texture disposes any not-yet-rendered older
/// texture immediately. This bounds GPU memory and favors freshness over completeness.
/// </summary>
public sealed class LatestD3D11FrameDispatcher : IAsyncDisposable
{
    private readonly IVideoFrameRenderer _renderer;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly CancellationTokenSource _cts = new();
    private D3D11VideoFrame? _latest;
    private readonly Task _loop;

    public LatestD3D11FrameDispatcher(IVideoFrameRenderer renderer)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _loop = RenderLoopAsync(_cts.Token);
    }

    public void Publish(D3D11VideoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        D3D11VideoFrame? stale;
        lock (_sync)
        {
            stale = _latest;
            _latest = frame;
            if (_signal.CurrentCount == 0) _signal.Release();
        }
        stale?.Dispose();
    }

    private async Task RenderLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            D3D11VideoFrame? frame;
            lock (_sync) { frame = _latest; _latest = null; }
            if (frame is null) continue;
            try
            {
                await _renderer.RenderAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await frame.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        D3D11VideoFrame? frame;
        lock (_sync) { frame = _latest; _latest = null; }
        frame?.Dispose();
        await _renderer.ResetAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        D3D11VideoFrame? frame;
        lock (_sync) { frame = _latest; _latest = null; }
        frame?.Dispose();
        _signal.Dispose();
        _cts.Dispose();
    }
}
