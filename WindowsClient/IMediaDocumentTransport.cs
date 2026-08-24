namespace WdaProductionClient;

/// <summary>
/// Binary transport abstraction for an iOS app's Documents container.
/// Production WinUI should implement this with House Arrest/AFC so large files
/// are streamed directly over USB without WebDriver/base64 expansion.
/// </summary>
public interface IMediaDocumentTransport
{
    Task UploadFileAsync(string udid, string bundleId, string localPath, string documentsRelativePath,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    Task UploadTextAsync(string udid, string bundleId, string content, string documentsRelativePath,
        CancellationToken cancellationToken = default);

    Task<string> DownloadTextAsync(string udid, string bundleId, string documentsRelativePath,
        CancellationToken cancellationToken = default);

    Task DownloadFileAsync(string udid, string bundleId, string documentsRelativePath, string localPath,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default);

    Task DeleteAsync(string udid, string bundleId, string documentsRelativePath,
        CancellationToken cancellationToken = default);
}
