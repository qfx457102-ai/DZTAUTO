using System.Diagnostics;
using System.Threading;

namespace WdaProductionClient;

internal sealed class VideoMetrics
{
    private long _bytes;
    private long _receiveOps;
    private long _reconnects;
    private long _socketErrors;
    private long _connectedTicks;
    private long _lastByteTicks;
    private long _lastGapTicks;
    private long _rateWindowBytes;
    private long _rateWindowTimestamp = Stopwatch.GetTimestamp();
    private double _mbps;
    private int _state = (int)VideoConnectionState.Stopped;

    public void SetState(VideoConnectionState state) => Volatile.Write(ref _state, (int)state);
    public void MarkReconnect() => Interlocked.Increment(ref _reconnects);
    public void MarkSocketError() => Interlocked.Increment(ref _socketErrors);

    public void MarkConnected()
    {
        Interlocked.Exchange(ref _connectedTicks, DateTimeOffset.UtcNow.UtcTicks);
        SetState(VideoConnectionState.Connected);
    }

    public void AddBytes(int count)
    {
        if (count <= 0) return;
        Interlocked.Add(ref _bytes, count);
        Interlocked.Increment(ref _receiveOps);
        Interlocked.Add(ref _rateWindowBytes, count);

        var nowUtc = DateTimeOffset.UtcNow.UtcTicks;
        var previous = Interlocked.Exchange(ref _lastByteTicks, nowUtc);
        if (previous != 0) Interlocked.Exchange(ref _lastGapTicks, nowUtc - previous);

        var now = Stopwatch.GetTimestamp();
        var start = Volatile.Read(ref _rateWindowTimestamp);
        var seconds = (double)(now - start) / Stopwatch.Frequency;
        if (seconds >= 1.0)
        {
            var bytes = Interlocked.Exchange(ref _rateWindowBytes, 0);
            Volatile.Write(ref _rateWindowTimestamp, now);
            Volatile.Write(ref _mbps, (bytes * 8.0 / 1_000_000.0) / seconds);
        }
    }

    public VideoMetricsSnapshot Snapshot()
    {
        var connectedTicks = Interlocked.Read(ref _connectedTicks);
        var lastByteTicks = Interlocked.Read(ref _lastByteTicks);
        var gapTicks = Interlocked.Read(ref _lastGapTicks);
        return new VideoMetricsSnapshot(
            (VideoConnectionState)Volatile.Read(ref _state),
            Interlocked.Read(ref _bytes),
            Interlocked.Read(ref _receiveOps),
            Interlocked.Read(ref _reconnects),
            Interlocked.Read(ref _socketErrors),
            connectedTicks == 0 ? null : new DateTimeOffset(connectedTicks, TimeSpan.Zero),
            lastByteTicks == 0 ? null : new DateTimeOffset(lastByteTicks, TimeSpan.Zero),
            Volatile.Read(ref _mbps),
            TimeSpan.FromTicks(gapTicks));
    }
}
