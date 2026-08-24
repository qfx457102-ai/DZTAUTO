namespace WdaProductionClient;

/// <summary>
/// Consumes the raw Annex-B byte stream. Implementations should return quickly and must not
/// retain the supplied memory after the ValueTask completes.
/// </summary>
public interface IH264ByteStreamSink
{
    ValueTask OnBytesAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
    ValueTask OnStreamResetAsync(CancellationToken cancellationToken);
}
