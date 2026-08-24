namespace WdaProductionClient;

public sealed record VideoMetricsSnapshot(
    VideoConnectionState State,
    long BytesReceived,
    long ReceiveOperations,
    long ReconnectCount,
    long SocketErrors,
    DateTimeOffset? ConnectedSince,
    DateTimeOffset? LastByteAt,
    double MegabitsPerSecond,
    TimeSpan LastReceiveGap);
