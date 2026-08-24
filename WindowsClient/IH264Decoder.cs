namespace WdaProductionClient;

/// <summary>
/// In-process decoder contract. A production implementation should use Media Foundation/D3D11 or
/// FFmpeg hardware acceleration and must avoid copying decoded frames back through managed byte arrays.
/// </summary>
public interface IH264Decoder : IAsyncDisposable
{
    ValueTask PushAnnexBAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
    ValueTask ResetAsync(CancellationToken cancellationToken);
}
