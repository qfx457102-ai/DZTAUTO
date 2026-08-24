namespace WdaProductionClient;

public sealed class H264DecoderSink : IH264ByteStreamSink
{
    private readonly IH264Decoder _decoder;

    public H264DecoderSink(IH264Decoder decoder) => _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));

    public ValueTask OnBytesAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
        _decoder.PushAnnexBAsync(data, cancellationToken);

    public ValueTask OnStreamResetAsync(CancellationToken cancellationToken) =>
        _decoder.ResetAsync(cancellationToken);
}
