namespace WdaProductionClient;

/// <summary>Adapter that removes Appium from common runtime control while preserving IWdaControlClient consumers.</summary>
public sealed class FastControlWdaClient : IWdaControlClient
{
    private readonly FastControlClient _client;
    public FastControlWdaClient(FastControlClient client) => _client = client ?? throw new ArgumentNullException(nameof(client));

    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default)
    {
        try { return (await _client.PingAsync(cancellationToken).ConfigureAwait(false)).IsSuccess; }
        catch { return false; }
    }

    public async Task StartAppAsync(string bundleId, CancellationToken cancellationToken = default) =>
        _ = await _client.ActivateAppAsync(bundleId, cancellationToken).ConfigureAwait(false);

    public async Task StopAppAsync(string bundleId, CancellationToken cancellationToken = default) =>
        _ = await _client.TerminateAppAsync(bundleId, cancellationToken).ConfigureAwait(false);
}
