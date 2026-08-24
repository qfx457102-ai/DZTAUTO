namespace WdaProductionClient;

/// <summary>
/// Adapter implemented by the existing WDA control layer. Production code should activate
/// WDAVideoHost after staging so the foreground host processes the MediaInbox job.
/// </summary>
public interface IMediaHostActivator
{
    Task ActivateAsync(string udid, string bundleId, string jobId, CancellationToken cancellationToken = default);
}
