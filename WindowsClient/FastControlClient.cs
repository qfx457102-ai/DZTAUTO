using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace WdaProductionClient;

/// <summary>
/// Persistent binary RPC client for the WDA FastControl v6 channel. Commands are never automatically
/// replayed after an ambiguous socket failure, because replaying a tap/drag could execute twice.
/// Reconnection restores the channel for the next command only.
/// </summary>
public sealed class FastControlClient : IAsyncDisposable
{
    private readonly FastControlOptions _options;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly ConcurrentDictionary<uint, PendingRequest> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private Task? _receiveTask;
    private Task? _heartbeatTask;
    private int _requestId;
    private volatile bool _disposed;

    public FastControlMetrics Metrics { get; } = new();
    public bool IsConnected => _tcp?.Connected == true && _stream is not null;

    public FastControlClient(FastControlOptions? options = null) => _options = options ?? new FastControlOptions();

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(FastControlClient));
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        _heartbeatTask ??= Task.Run(() => HeartbeatLoopAsync(_lifetime.Token));
        var hello = await SendAckAsync(FastControlCommand.Hello, string.IsNullOrEmpty(_options.AuthenticationToken) ? ReadOnlyMemory<byte>.Empty : Utf8(_options.AuthenticationToken), FastControlFlags.HighPriority, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(hello);
    }

    public Task<FastControlResponse> PingAsync(CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Ping, ReadOnlyMemory<byte>.Empty, FastControlFlags.HighPriority, cancellationToken);

    public Task<FastControlResponse> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Capabilities, ReadOnlyMemory<byte>.Empty, FastControlFlags.HighPriority, cancellationToken);

    public async Task<FastControlCapabilities> GetParsedCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        return FastControlCapabilities.Parse(response.Payload);
    }

    public Task<FastControlResponse> TapAsync(float x, float y, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Tap, XY(x, y), FastControlFlags.None, cancellationToken);

    public Task SendTapNoAckAsync(float x, float y, CancellationToken cancellationToken = default) =>
        SendNoAckAsync(FastControlCommand.Tap, XY(x, y), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> DoubleTapAsync(float x, float y, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.DoubleTap, XY(x, y), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> LongPressAsync(float x, float y, TimeSpan duration, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.LongPress, XYDuration(x, y, duration), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> SwipeAsync(float fromX, float fromY, float toX, float toY, TimeSpan duration, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Swipe, XYXYDuration(fromX, fromY, toX, toY, duration), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> DragAsync(float fromX, float fromY, float toX, float toY, TimeSpan duration, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Drag, XYXYDuration(fromX, fromY, toX, toY, duration), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> TypeTextAsync(string text, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.TypeText, Utf8(text), FastControlFlags.None, cancellationToken);

    public Task<FastControlResponse> HomeAsync(CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.Home, ReadOnlyMemory<byte>.Empty, FastControlFlags.HighPriority, cancellationToken);

    public Task<FastControlResponse> ActivateAppAsync(string bundleId, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.ActivateApp, Utf8(bundleId), FastControlFlags.HighPriority, cancellationToken);

    public Task<FastControlResponse> TerminateAppAsync(string bundleId, CancellationToken cancellationToken = default) =>
        SendAckAsync(FastControlCommand.TerminateApp, Utf8(bundleId), FastControlFlags.HighPriority, cancellationToken);

    private async Task<FastControlResponse> SendAckAsync(FastControlCommand command, ReadOnlyMemory<byte> payload, FastControlFlags extraFlags, CancellationToken cancellationToken)
    {
        ValidatePayload(payload);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var expectedStream = _stream;
        uint requestId = unchecked((uint)Interlocked.Increment(ref _requestId));
        var pending = new PendingRequest(Stopwatch.GetTimestamp());
        if (!_pending.TryAdd(requestId, pending)) throw new InvalidOperationException("FastControl request id collision");
        try
        {
            await WriteRequestAsync(command, extraFlags | FastControlFlags.NeedsAck, requestId, payload, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            timeout.CancelAfter(_options.CommandTimeout);
            FastControlResponse response;
            try { response = await pending.Completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
            {
                Metrics.OnFailure();
                var timeoutError = new TimeoutException($"FastControl {command} timed out after {_options.CommandTimeout}.");
                InvalidateConnection(timeoutError, expectedStream: expectedStream);
                throw new FastControlException($"FastControl {command} timed out; execution state is ambiguous and the command was not replayed.", null, timeoutError);
            }
            EnsureSuccess(response);
            return response;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            Metrics.OnFailure();
            InvalidateConnection(ex, expectedStream: expectedStream);
            throw new FastControlException($"FastControl {command} transport failed. Command was not replayed because execution state is ambiguous.", null, ex);
        }
        finally { _pending.TryRemove(requestId, out _); }
    }

    private async Task SendNoAckAsync(FastControlCommand command, ReadOnlyMemory<byte> payload, FastControlFlags extraFlags, CancellationToken cancellationToken)
    {
        ValidatePayload(payload);
        await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
        var expectedStream = _stream;
        uint requestId = unchecked((uint)Interlocked.Increment(ref _requestId));
        try { await WriteRequestAsync(command, extraFlags & ~FastControlFlags.NeedsAck, requestId, payload, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            Metrics.OnFailure(); InvalidateConnection(ex, expectedStream: expectedStream); throw;
        }
    }

    private async Task WriteRequestAsync(FastControlCommand command, FastControlFlags flags, uint requestId, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new IOException("FastControl is not connected");
        byte[] header = new byte[FastControlProtocol.HeaderSize];
        FastControlProtocol.WriteRequestHeader(header, command, flags, requestId, payload.Length, MonotonicNanos());
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            if (!payload.IsEmpty) await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            Metrics.OnSent(header.Length + payload.Length);
        }
        finally { _sendGate.Release(); }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (IsConnected) return;
        await _connectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected) return;
            InvalidateConnection(new IOException("reconnecting"), failPending: true);
            var tcp = new TcpClient { NoDelay = true };
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            connectTimeout.CancelAfter(_options.ConnectTimeout);
            await tcp.ConnectAsync(_options.Host, _options.Port, connectTimeout.Token).ConfigureAwait(false);
            tcp.NoDelay = true;
            tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            _tcp = tcp;
            var stream = tcp.GetStream();
            _stream = stream;
            Metrics.OnReconnect();
            _receiveTask = Task.Run(() => ReceiveLoopAsync(tcp, stream, _lifetime.Token));
        }
        finally { _connectGate.Release(); }
    }

    private async Task ReceiveLoopAsync(TcpClient owner, NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] headerBytes = new byte[FastControlProtocol.HeaderSize];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(headerBytes, cancellationToken).ConfigureAwait(false);
                Metrics.OnReceive(headerBytes.Length);
                var h = FastControlProtocol.ParseResponseHeader(headerBytes);
                byte[] payload = h.PayloadLength == 0 ? Array.Empty<byte>() : new byte[checked((int)h.PayloadLength)];
                if (payload.Length > 0)
                {
                    await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
                    Metrics.OnReceive(payload.Length);
                }
                if (_pending.TryGetValue(h.RequestId, out var pending))
                {
                    var rtt = Stopwatch.GetElapsedTime(pending.StartTimestamp);
                    var exec = TimeSpan.FromTicks(checked((long)(h.ServerExecutionNanos / 100UL))); // ns -> 100ns ticks
                    var response = new FastControlResponse(h.Command, h.Status, h.RequestId, exec, payload, rtt);
                    Metrics.OnAck(0, rtt, exec);
                    pending.Completion.TrySetResult(response);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            if (!cancellationToken.IsCancellationRequested) InvalidateConnection(ex, owner);
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken cancellationToken)
    {
        var reconnectDelay = _options.InitialReconnectDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            try { await Task.Delay(IsConnected ? _options.HeartbeatInterval : reconnectDelay, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            if (!IsConnected)
            {
                try
                {
                    await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
                    reconnectDelay = _options.InitialReconnectDelay;
                }
                catch
                {
                    reconnectDelay = TimeSpan.FromMilliseconds(Math.Min(_options.MaxReconnectDelay.TotalMilliseconds, Math.Max(1, reconnectDelay.TotalMilliseconds * 1.7)));
                    continue;
                }
            }

            if (_pending.Count > 0) continue; // never let a heartbeat interfere with a user gesture
            var lastReceive = Metrics.Snapshot().LastReceiveUtc;
            if (lastReceive is { } last && DateTime.UtcNow - last > _options.StallTimeout)
            {
                InvalidateConnection(new TimeoutException("FastControl receive watchdog expired"));
                continue;
            }
            try { await PingAsync(cancellationToken).ConfigureAwait(false); }
            catch { /* reconnect is attempted on the next heartbeat or user command */ }
        }
    }

    private void InvalidateConnection(Exception reason, TcpClient? expectedOwner = null, NetworkStream? expectedStream = null, bool failPending = true)
    {
        var current = _tcp;
        if (expectedOwner is not null && !ReferenceEquals(current, expectedOwner)) return;
        if (expectedStream is not null && !ReferenceEquals(_stream, expectedStream)) return;
        _tcp = null;
        _stream = null;
        try { current?.Dispose(); } catch { }
        if (failPending)
        {
            foreach (var item in _pending)
                item.Value.Completion.TrySetException(new FastControlException("FastControl connection was lost; command execution state may be ambiguous.", null, reason));
        }
    }

    private static void EnsureSuccess(FastControlResponse response)
    {
        if (response.Status == FastControlStatus.Ok) return;
        string detail = response.Payload.IsEmpty ? string.Empty : Encoding.UTF8.GetString(response.Payload.Span);
        throw new FastControlException($"FastControl {response.Command} failed with {response.Status}. {detail}", response.Status);
    }

    private void ValidatePayload(ReadOnlyMemory<byte> payload)
    {
        if (payload.Length > _options.MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(payload), $"Payload exceeds {_options.MaxPayloadBytes} bytes");
    }

    private static ReadOnlyMemory<byte> XY(float x, float y)
    {
        byte[] b = new byte[8]; WriteFloat(b.AsSpan(0, 4), x); WriteFloat(b.AsSpan(4, 4), y); return b;
    }

    private static ReadOnlyMemory<byte> XYDuration(float x, float y, TimeSpan duration)
    {
        byte[] b = new byte[12]; WriteFloat(b.AsSpan(0, 4), x); WriteFloat(b.AsSpan(4, 4), y);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8, 4), DurationMs(duration)); return b;
    }

    private static ReadOnlyMemory<byte> XYXYDuration(float x1, float y1, float x2, float y2, TimeSpan duration)
    {
        byte[] b = new byte[20]; WriteFloat(b.AsSpan(0, 4), x1); WriteFloat(b.AsSpan(4, 4), y1); WriteFloat(b.AsSpan(8, 4), x2); WriteFloat(b.AsSpan(12, 4), y2);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16, 4), DurationMs(duration)); return b;
    }

    private static ReadOnlyMemory<byte> Utf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text); return Encoding.UTF8.GetBytes(text);
    }
    private static uint DurationMs(TimeSpan duration) => checked((uint)Math.Clamp(duration.TotalMilliseconds, 1, 10_000));
    private static void WriteFloat(Span<byte> destination, float value) => BinaryPrimitives.WriteInt32BigEndian(destination, BitConverter.SingleToInt32Bits(value));
    private static ulong MonotonicNanos() => checked((ulong)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency)));

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        InvalidateConnection(new ObjectDisposedException(nameof(FastControlClient)));
        if (_heartbeatTask is not null) { try { await _heartbeatTask.ConfigureAwait(false); } catch { } }
        if (_receiveTask is not null) { try { await _receiveTask.ConfigureAwait(false); } catch { } }
        _sendGate.Dispose(); _connectGate.Dispose(); _lifetime.Dispose();
    }

    private sealed record PendingRequest(long StartTimestamp)
    {
        public TaskCompletionSource<FastControlResponse> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
