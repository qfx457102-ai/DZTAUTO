namespace WdaProductionClient;

public sealed class WdaThumbnailProvider : IThumbnailProvider
{
    private readonly IWdaScreenshotClient _screenshots;
    public WdaThumbnailProvider(IWdaScreenshotClient screenshots) => _screenshots = screenshots ?? throw new ArgumentNullException(nameof(screenshots));

    public async Task<PreviewFrame> CaptureAsync(string udid, int maxWidth, int maxHeight, CancellationToken cancellationToken = default)
    {
        var jpeg = await _screenshots.CaptureJpegAsync(udid, maxWidth, maxHeight, cancellationToken).ConfigureAwait(false);
        if (jpeg.Length == 0) throw new IOException("WDA returned an empty preview image.");
        return new PreviewFrame(jpeg, maxWidth, maxHeight, DateTimeOffset.UtcNow);
    }
}
