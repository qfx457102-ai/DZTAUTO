namespace WdaProductionClient;

public sealed record VideoPipelineHealth(
    VideoMetricsSnapshot Transport,
    bool IsReceiving,
    bool IsStalled,
    TimeSpan TimeSinceLastByte);
