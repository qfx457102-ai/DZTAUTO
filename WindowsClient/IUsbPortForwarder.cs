namespace WdaProductionClient;

/// <summary>
/// Creates and maintains a localhost TCP forward to a device-side port for the specified UDID.
/// The concrete implementation may use usbmuxd/libimobiledevice, pymobiledevice3, or another
/// deployment-specific forwarding service.
/// </summary>
public interface IUsbPortForwarder
{
    Task<IAsyncDisposable> ForwardAsync(string udid, ushort devicePort, ushort localPort,
        CancellationToken cancellationToken = default);
}
