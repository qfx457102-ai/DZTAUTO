namespace WdaProductionClient;

public sealed class VideoHealthMonitor
{
    private readonly H264TcpReceiver _receiver;
    private readonly TimeSpan _stalledAfter;

    public VideoHealthMonitor(H264TcpReceiver receiver, TimeSpan? stalledAfter = null)
    {
        _receiver = receiver ?? throw new ArgumentNullException(nameof(receiver));
        _stalledAfter = stalledAfter ?? TimeSpan.FromSeconds(2);
    }

    public VideoPipelineHealth Snapshot()
    {
        var metrics = _receiver.Metrics;
        var since = metrics.LastByteAt is { } last ? DateTimeOffset.UtcNow - last : TimeSpan.MaxValue;
        var receiving = metrics.State == VideoConnectionState.Connected && metrics.LastByteAt is not null;
        return new VideoPipelineHealth(metrics, receiving, receiving && since >= _stalledAfter, since);
    }
}
