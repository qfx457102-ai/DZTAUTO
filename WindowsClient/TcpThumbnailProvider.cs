using System.Buffers.Binary;
using System.Net.Sockets;

namespace WdaProductionClient;

/// <summary>Fetches an already-downscaled JPEG from the iPhone thumbnail cache. No full-resolution screenshot crosses USB.</summary>
public sealed class TcpThumbnailProvider : IThumbnailProvider
{
    private readonly ThumbnailEndpointRegistry _endpoints;
    private readonly TimeSpan _timeout;
    private readonly int _maxJpegBytes;

    public TcpThumbnailProvider(ThumbnailEndpointRegistry endpoints, TimeSpan? timeout = null, int maxJpegBytes = 512 * 1024)
    {
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
        _timeout = timeout ?? TimeSpan.FromSeconds(2);
        _maxJpegBytes = maxJpegBytes;
    }

    public async Task<PreviewFrame> CaptureAsync(string udid, int maxWidth, int maxHeight, CancellationToken cancellationToken = default)
    {
        var endpoint = _endpoints.Get(udid);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_timeout);
        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(endpoint.Host, endpoint.Port, cts.Token).ConfigureAwait(false);
        await using var stream = client.GetStream();
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cts.Token).ConfigureAwait(false);
        var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header));
        if (length <= 0) throw new IOException("Thumbnail is not ready yet.");
        if (length > _maxJpegBytes) throw new IOException($"Thumbnail length {length} exceeds configured limit {_maxJpegBytes}.");
        var jpeg = GC.AllocateUninitializedArray<byte>(length);
        await stream.ReadExactlyAsync(jpeg, cts.Token).ConfigureAwait(false);
        return new PreviewFrame(jpeg, maxWidth, maxHeight, DateTimeOffset.UtcNow);
    }
}
