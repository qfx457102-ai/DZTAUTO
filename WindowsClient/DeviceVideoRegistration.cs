namespace WdaProductionClient;

public sealed class DeviceVideoRegistration
{
    internal readonly SemaphoreSlim Gate = new(1, 1);
    internal CancellationTokenSource? ModeCts;
    internal DeviceVideoMode AppliedMode = DeviceVideoMode.Off;
    internal DateTimeOffset LastThumbnailAt = DateTimeOffset.MinValue;

    public required string Udid { get; init; }
    public required IosDeviceSession Session { get; init; }
    public required VideoStreamControlClient ControlClient { get; init; }
    public bool IsVisible { get; set; }
    public bool IsHovered { get; set; }
    public bool IsSelected { get; set; }
    public PreviewFrame? LatestPreview { get; internal set; }
    public event Action<DeviceVideoRegistration, PreviewFrame>? PreviewUpdated;

    internal void RaisePreview(PreviewFrame frame) => PreviewUpdated?.Invoke(this, frame);
}
