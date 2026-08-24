namespace WdaProductionClient;

public sealed record DeviceVideoProfile(
    DeviceVideoMode Mode,
    int Width,
    int Height,
    int FramesPerSecond,
    int BitrateBitsPerSecond,
    bool UsesContinuousH264)
{
    public static readonly DeviceVideoProfile Off = new(DeviceVideoMode.Off, 0, 0, 0, 0, false);
    public static readonly DeviceVideoProfile Thumbnail = new(DeviceVideoMode.Thumbnail, 180, 320, 1, 0, false);
    public static readonly DeviceVideoProfile PreFocus = new(DeviceVideoMode.PreFocus, 360, 640, 10, 900_000, true);
    public static readonly DeviceVideoProfile Focus = new(DeviceVideoMode.Focus, 1080, 1920, 30, 5_000_000, true);
}
