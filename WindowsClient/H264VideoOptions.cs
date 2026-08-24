namespace WdaProductionClient;

public sealed class H264VideoOptions
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; } = 9200;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan MaxReconnectDelay { get; init; } = TimeSpan.FromSeconds(5);
    public int ReceiveBufferSize { get; init; } = 256 * 1024;
    public TimeSpan ReceiveStallTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public bool NoDelay { get; init; } = true;
}
