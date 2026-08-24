using System.Reflection;
using System.Runtime.InteropServices;

namespace WdaProductionClient;

internal static class LibimobiledeviceNative
{
    internal const string MobileDeviceLibrary = "libimobiledevice-native";
    internal const string PlistLibrary = "libplist-native";

    private static readonly object Gate = new();
    private static bool _resolverInstalled;
    private static string? _nativeDirectory;

    public static void Initialize(string? nativeDirectory = null)
    {
        lock (Gate)
        {
            if (!string.IsNullOrWhiteSpace(nativeDirectory))
                _nativeDirectory = Path.GetFullPath(nativeDirectory);

            if (_resolverInstalled)
                return;

            NativeLibrary.SetDllImportResolver(typeof(LibimobiledeviceNative).Assembly, Resolve);
            _resolverInstalled = true;
        }
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        string[] candidates = libraryName switch
        {
            MobileDeviceLibrary => OperatingSystem.IsWindows()
                ? ["libimobiledevice-1.0.dll", "libimobiledevice.dll"]
                : OperatingSystem.IsMacOS()
                    ? ["libimobiledevice-1.0.dylib", "libimobiledevice.dylib"]
                    : ["libimobiledevice-1.0.so.6", "libimobiledevice-1.0.so", "libimobiledevice.so"],
            PlistLibrary => OperatingSystem.IsWindows()
                ? ["libplist-2.0.dll", "libplist.dll"]
                : OperatingSystem.IsMacOS()
                    ? ["libplist-2.0.dylib", "libplist.dylib"]
                    : ["libplist-2.0.so.4", "libplist-2.0.so", "libplist.so"],
            _ => []
        };

        foreach (var candidate in candidates)
        {
            if (_nativeDirectory is not null)
            {
                var fullPath = Path.Combine(_nativeDirectory, candidate);
                if (File.Exists(fullPath) && NativeLibrary.TryLoad(fullPath, out var handle))
                    return handle;
            }

            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var defaultHandle))
                return defaultHandle;
        }

        return IntPtr.Zero;
    }

    [Flags]
    internal enum IDeviceOptions
    {
        UsbMux = 1 << 1,
        Network = 1 << 2,
        PreferNetwork = 1 << 3
    }

    internal enum AfcError
    {
        Success = 0,
        UnknownError = 1,
        OpHeaderInvalid = 2,
        NoResources = 3,
        ReadError = 4,
        WriteError = 5,
        UnknownPacketType = 6,
        InvalidArg = 7,
        ObjectNotFound = 8,
        ObjectIsDir = 9,
        PermDenied = 10,
        ServiceNotConnected = 11,
        OpTimeout = 12,
        TooMuchData = 13,
        EndOfData = 14,
        OpNotSupported = 15,
        ObjectExists = 16,
        ObjectBusy = 17,
        NoSpaceLeft = 18,
        OpWouldBlock = 19,
        IoError = 20,
        OpInterrupted = 21,
        OpInProgress = 22,
        InternalError = 23,
        MuxError = 30,
        NoMem = 31,
        NotEnoughData = 32,
        DirNotEmpty = 33,
        SslError = 34
    }

    internal enum AfcFileMode : uint
    {
        ReadOnly = 0x1,
        ReadWriteCreate = 0x2,
        WriteOnlyCreateTruncate = 0x3,
        ReadWriteCreateTruncate = 0x4,
        Append = 0x5,
        ReadAppend = 0x6
    }

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int idevice_new_with_options(out IntPtr device, string udid, IDeviceOptions options);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int idevice_free(IntPtr device);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int house_arrest_client_start_service(IntPtr device, out IntPtr client, string? label);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int house_arrest_client_free(IntPtr client);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int house_arrest_send_command(IntPtr client, string command, string appid);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int house_arrest_get_result(IntPtr client, out IntPtr plist);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern AfcError afc_client_new_from_house_arrest_client(IntPtr houseArrestClient, out IntPtr afcClient);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern AfcError afc_client_free(IntPtr client);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern AfcError afc_make_directory(IntPtr client, string path);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern AfcError afc_remove_path(IntPtr client, string path);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern AfcError afc_rename_path(IntPtr client, string from, string to);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern AfcError afc_file_open(IntPtr client, string filename, AfcFileMode mode, out ulong handle);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern AfcError afc_file_close(IntPtr client, ulong handle);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern AfcError afc_file_write(IntPtr client, ulong handle, IntPtr data, uint length, out uint bytesWritten);

    [DllImport(MobileDeviceLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern AfcError afc_file_read(IntPtr client, ulong handle, IntPtr data, uint length, out uint bytesRead);

    [DllImport(PlistLibrary, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern IntPtr plist_dict_get_item(IntPtr node, string key);

    [DllImport(PlistLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr plist_get_string_ptr(IntPtr node, IntPtr length);

    [DllImport(PlistLibrary, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void plist_free(IntPtr plist);
}
