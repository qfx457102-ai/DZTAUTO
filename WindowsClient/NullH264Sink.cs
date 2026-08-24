namespace WdaProductionClient;

/// <summary>Diagnostics sink used to validate transport/reconnect behavior without a decoder.</summary>
public sealed class NullH264Sink : IH264ByteStreamSink
{
    public ValueTask OnBytesAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    public ValueTask OnStreamResetAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
