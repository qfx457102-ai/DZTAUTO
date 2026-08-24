namespace WdaProductionClient;

public interface IWdaControlClient
{
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken = default);
    Task StartAppAsync(string bundleId, CancellationToken cancellationToken = default);
    Task StopAppAsync(string bundleId, CancellationToken cancellationToken = default);
}
