namespace WdaProductionClient;

/// <summary>Implement with the existing WDA screenshot endpoint. The implementation should request/downscale aggressively for card previews.</summary>
public interface IWdaScreenshotClient
{
    Task<byte[]> CaptureJpegAsync(string udid, int maxWidth, int maxHeight, CancellationToken cancellationToken = default);
}
