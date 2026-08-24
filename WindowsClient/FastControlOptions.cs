namespace WdaProductionClient;

public sealed class FastControlOptions
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 9203;
    public string? AuthenticationToken { get; init; }
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(7);
    public TimeSpan InitialReconnectDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    public TimeSpan MaxReconnectDelay { get; init; } = TimeSpan.FromSeconds(3);
    public int MaxPayloadBytes { get; init; } = FastControlProtocol.MaxPayloadBytes;
}
