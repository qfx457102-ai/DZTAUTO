namespace WdaProductionClient;

public interface IThumbnailProvider
{
    Task<PreviewFrame> CaptureAsync(string udid, int maxWidth, int maxHeight, CancellationToken cancellationToken = default);
}
