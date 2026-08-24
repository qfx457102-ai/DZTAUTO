namespace WdaProductionClient;

public static class AfcUsageExample
{
    public static async Task<string> StageVideoAsync(
        string udid,
        string videoPath,
        string nativeDllDirectory,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var transport = new AfcUsbTransport(new AfcTransportOptions
        {
            NativeLibraryDirectory = nativeDllDirectory,
            BufferSize = 1024 * 1024,
            MaxAttempts = 3
        });

        var uploader = new ProductionMediaUploader(transport);
        return await uploader.StageAsync(udid, videoPath, "video", progress, cancellationToken);
    }
}
