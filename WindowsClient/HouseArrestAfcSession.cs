using System.Runtime.InteropServices;

namespace WdaProductionClient;

internal sealed class HouseArrestAfcSession : IDisposable
{
    private IntPtr _device;
    private IntPtr _houseArrest;
    private IntPtr _afc;
    private bool _disposed;

    public IntPtr Afc => _afc != IntPtr.Zero ? _afc : throw new ObjectDisposedException(nameof(HouseArrestAfcSession));

    public HouseArrestAfcSession(string udid, string bundleId)
    {
        LibimobiledeviceNative.Initialize();

        try
        {
            Check("idevice_new_with_options",
                LibimobiledeviceNative.idevice_new_with_options(out _device, udid, LibimobiledeviceNative.IDeviceOptions.UsbMux));

            Check("house_arrest_client_start_service",
                LibimobiledeviceNative.house_arrest_client_start_service(_device, out _houseArrest, "WDA-Video-Production"));

            Check("house_arrest_send_command(VendDocuments)",
                LibimobiledeviceNative.house_arrest_send_command(_houseArrest, "VendDocuments", bundleId));

            IntPtr result = IntPtr.Zero;
            try
            {
                Check("house_arrest_get_result",
                    LibimobiledeviceNative.house_arrest_get_result(_houseArrest, out result));
                ValidateVendResult(result, bundleId);
            }
            finally
            {
                if (result != IntPtr.Zero)
                    LibimobiledeviceNative.plist_free(result);
            }

            var afcResult = LibimobiledeviceNative.afc_client_new_from_house_arrest_client(_houseArrest, out _afc);
            CheckAfc("afc_client_new_from_house_arrest_client", afcResult);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static void ValidateVendResult(IntPtr result, string bundleId)
    {
        if (result == IntPtr.Zero)
            throw new AfcTransportException("VendDocuments", -1, "House Arrest returned an empty result.");

        var statusNode = LibimobiledeviceNative.plist_dict_get_item(result, "Status");
        if (statusNode != IntPtr.Zero)
        {
            var ptr = LibimobiledeviceNative.plist_get_string_ptr(statusNode, IntPtr.Zero);
            var status = ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(ptr);
            if (string.Equals(status, "Complete", StringComparison.OrdinalIgnoreCase))
                return;
        }

        var errorNode = LibimobiledeviceNative.plist_dict_get_item(result, "Error");
        var errorPtr = errorNode == IntPtr.Zero ? IntPtr.Zero : LibimobiledeviceNative.plist_get_string_ptr(errorNode, IntPtr.Zero);
        var error = errorPtr == IntPtr.Zero ? "Unknown House Arrest error" : Marshal.PtrToStringUTF8(errorPtr);
        throw new AfcTransportException("VendDocuments", -1, $"Bundle '{bundleId}': {error}");
    }

    internal static void CheckAfc(string operation, LibimobiledeviceNative.AfcError error)
    {
        if (error != LibimobiledeviceNative.AfcError.Success)
            throw new AfcTransportException(operation, (int)error, error.ToString());
    }

    private static void Check(string operation, int code)
    {
        if (code != 0)
            throw new AfcTransportException(operation, code);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // afc must be released before house_arrest because AFC borrows that connection.
        if (_afc != IntPtr.Zero)
        {
            LibimobiledeviceNative.afc_client_free(_afc);
            _afc = IntPtr.Zero;
        }
        if (_houseArrest != IntPtr.Zero)
        {
            LibimobiledeviceNative.house_arrest_client_free(_houseArrest);
            _houseArrest = IntPtr.Zero;
        }
        if (_device != IntPtr.Zero)
        {
            LibimobiledeviceNative.idevice_free(_device);
            _device = IntPtr.Zero;
        }
    }
}
