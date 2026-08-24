using System.Buffers;
using System.Net.Sockets;

namespace WdaProductionClient;

/// <summary>
/// Production raw H.264/Annex-B receiver. It deliberately has no application-level video queue:
/// socket backpressure propagates to the iPhone sender, which then requests a fresh IDR instead of
/// allowing stale frames to accumulate.
/// </summary>
public sealed class H264TcpReceiver : IAsyncDisposable
{
    private readonly H264VideoOptions _options;
    private readonly IH264ByteStreamSink _sink;
    private readonly VideoMetrics _metrics = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _runTask;

    public event Action<VideoConnectionState>? StateChanged;

    public H264TcpReceiver(IH264ByteStreamSink sink, H264VideoOptions? options = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _options = options ?? new H264VideoOptions();
        if (_options.Port is <= 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(options), "Port must be 1..65535.");
        if (_options.ReceiveBufferSize is < 16 * 1024 or > 4 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(options), "ReceiveBufferSize must be between 16 KiB and 4 MiB.");
    }

    public VideoMetricsSnapshot Metrics => _metrics.Snapshot();

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_runTask is { IsCompleted: false }) return;
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _runTask = RunAsync(_cts.Token);
        }
        finally { _lifecycle.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task? run;
        try
        {
            _cts?.Cancel();
            run = _runTask;
        }
        finally { _lifecycle.Release(); }

        if (run is not null)
        {
            try { await run.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (_cts?.IsCancellationRequested == true) { }
        }
        SetState(VideoConnectionState.Stopped);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var delay = _options.ReconnectDelay;
        var first = true;

        while (!cancellationToken.IsCancellationRequested)
        {
            SetState(first ? VideoConnectionState.Connecting : VideoConnectionState.Reconnecting);
            if (!first) _metrics.MarkReconnect();
            first = false;

            try
            {
                using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = _options.NoDelay,
                    ReceiveBufferSize = _options.ReceiveBufferSize
                };

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                connectCts.CancelAfter(_options.ConnectTimeout);
                await socket.ConnectAsync(_options.Host, _options.Port, connectCts.Token).ConfigureAwait(false);
                _metrics.MarkConnected();
                StateChanged?.Invoke(VideoConnectionState.Connected);
                delay = _options.ReconnectDelay;
                await _sink.OnStreamResetAsync(cancellationToken).ConfigureAwait(false);

                var buffer = ArrayPool<byte>.Shared.Rent(_options.ReceiveBufferSize);
                using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                try
                {
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        receiveCts.CancelAfter(_options.ReceiveStallTimeout);
                        var read = await socket.ReceiveAsync(buffer.AsMemory(0, buffer.Length), SocketFlags.None, receiveCts.Token)
                            .ConfigureAwait(false);
                        receiveCts.CancelAfter(Timeout.InfiniteTimeSpan);
                        if (read == 0) throw new IOException("Video peer closed the TCP connection.");
                        _metrics.AddBytes(read);
                        await _sink.OnBytesAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                _metrics.MarkSocketError();
                SetState(VideoConnectionState.Reconnecting);
                try { await _sink.OnStreamResetAsync(cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                var nextMs = Math.Min(_options.MaxReconnectDelay.TotalMilliseconds, Math.Max(100, delay.TotalMilliseconds * 1.7));
                delay = TimeSpan.FromMilliseconds(nextMs);
            }
        }
    }

    private void SetState(VideoConnectionState state)
    {
        _metrics.SetState(state);
        StateChanged?.Invoke(state);
    }

    public async ValueTask DisposeAsync()
    {
        try { await StopAsync().ConfigureAwait(false); }
        finally
        {
            _cts?.Dispose();
            _lifecycle.Dispose();
        }
    }
}
