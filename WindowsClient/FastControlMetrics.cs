using System.Threading;

namespace WdaProductionClient;

public sealed class FastControlMetrics
{
    private long _commandsSent;
    private long _acksReceived;
    private long _failures;
    private long _reconnects;
    private long _bytesSent;
    private long _bytesReceived;
    private long _lastRttTicks;
    private long _lastServerExecutionTicks;
    private long _lastReceiveUtcTicks;

    internal void OnSent(int bytes) { Interlocked.Increment(ref _commandsSent); Interlocked.Add(ref _bytesSent, bytes); }
    internal void OnAck(int bytes, TimeSpan rtt, TimeSpan serverExecution) {
        Interlocked.Increment(ref _acksReceived); Interlocked.Add(ref _bytesReceived, bytes);
        Interlocked.Exchange(ref _lastRttTicks, rtt.Ticks); Interlocked.Exchange(ref _lastServerExecutionTicks, serverExecution.Ticks);
        Interlocked.Exchange(ref _lastReceiveUtcTicks, DateTime.UtcNow.Ticks);
    }
    internal void OnFailure() => Interlocked.Increment(ref _failures);
    internal void OnReconnect() => Interlocked.Increment(ref _reconnects);
    internal void OnReceive(int bytes) { Interlocked.Add(ref _bytesReceived, bytes); Interlocked.Exchange(ref _lastReceiveUtcTicks, DateTime.UtcNow.Ticks); }

    public FastControlMetricsSnapshot Snapshot() => new(
        Interlocked.Read(ref _commandsSent), Interlocked.Read(ref _acksReceived), Interlocked.Read(ref _failures), Interlocked.Read(ref _reconnects),
        Interlocked.Read(ref _bytesSent), Interlocked.Read(ref _bytesReceived),
        TimeSpan.FromTicks(Interlocked.Read(ref _lastRttTicks)), TimeSpan.FromTicks(Interlocked.Read(ref _lastServerExecutionTicks)),
        Interlocked.Read(ref _lastReceiveUtcTicks) is var t && t > 0 ? new DateTime(t, DateTimeKind.Utc) : null);
}

public sealed record FastControlMetricsSnapshot(
    long CommandsSent,
    long AcksReceived,
    long Failures,
    long Reconnects,
    long BytesSent,
    long BytesReceived,
    TimeSpan LastRoundTripTime,
    TimeSpan LastServerExecutionTime,
    DateTime? LastReceiveUtc);
