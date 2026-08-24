using System.Collections.Concurrent;

namespace WdaProductionClient;

public sealed class ThumbnailEndpointRegistry
{
    private readonly ConcurrentDictionary<string, (string Host, int Port)> _map = new(StringComparer.OrdinalIgnoreCase);
    public void Set(string udid, string host, int port) => _map[udid] = (host, port);
    public bool Remove(string udid) => _map.TryRemove(udid, out _);
    public (string Host, int Port) Get(string udid) => _map.TryGetValue(udid, out var endpoint) ? endpoint : throw new KeyNotFoundException($"No thumbnail endpoint registered for {udid}.");
}
