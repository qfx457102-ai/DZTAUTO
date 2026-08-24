using System.Text.Json;

namespace WdaProductionClient;

public sealed class ProductionMediaUploader
{
    public const string HostBundleId = "com.dztauto.app";
    private readonly IMediaDocumentTransport _transport;

    public ProductionMediaUploader(IMediaDocumentTransport transport) => _transport = transport;

    public async Task<string> StageAsync(
        string udid,
        string localPath,
        string kind,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var jobId = $"job-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
        var (manifest, _, _) = await MediaJobBuilder.CreateAsync(localPath, jobId, kind, cancellationToken);

        // Payload first, manifest last. The phone will never see a queued job whose payload
        // is only partially transferred.
        await _transport.UploadFileAsync(
            udid, HostBundleId, localPath, $"MediaInbox/{jobId}.payload", progress, cancellationToken);
        await _transport.UploadTextAsync(
            udid, HostBundleId, manifest, $"MediaInbox/{jobId}.json", cancellationToken);
        return jobId;
    }

    public Task<string> GetResultJsonAsync(string udid, string jobId, CancellationToken cancellationToken = default) =>
        _transport.DownloadTextAsync(udid, HostBundleId, $"MediaResults/{jobId}.json", cancellationToken);

    public Task CancelAsync(string udid, string jobId, CancellationToken cancellationToken = default) =>
        _transport.UploadTextAsync(udid, HostBundleId, "cancel", $"MediaCancelled/{jobId}.cancel", cancellationToken);
}
