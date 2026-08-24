namespace WdaProductionClient;

public sealed record DeviceVideoPorts(
    ushort DeviceVideoPort,
    ushort LocalVideoPort,
    ushort DeviceControlPort,
    ushort LocalControlPort,
    ushort DeviceThumbnailPort,
    ushort LocalThumbnailPort)
{
    public static DeviceVideoPorts Default { get; } = new(9200, 9200, 9201, 9201, 9202, 9202);
}
