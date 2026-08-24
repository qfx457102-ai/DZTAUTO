# Windows native House Arrest / AFC transport

`WindowsClient/AfcUsbTransport.cs` is the production binary transport for media/file staging. It talks to the target app's `Documents` container using libimobiledevice's House Arrest service and AFC, directly over USBMux.

## Native call chain

1. `idevice_new_with_options(..., IDEVICE_LOOKUP_USBMUX)` resolves the requested UDID over USB only.
2. `house_arrest_client_start_service` starts `com.apple.mobile.house_arrest`.
3. `house_arrest_send_command(..., "VendDocuments", bundleId)` requests the app's Documents container.
4. `house_arrest_get_result` must return `Status = Complete`.
5. `afc_client_new_from_house_arrest_client` converts the same connection to AFC mode.
6. `afc_file_open/read/write/rename/remove/make_directory` perform binary file I/O.

The AFC client is always released before the House Arrest client because AFC borrows the House Arrest connection.

## Required Windows native libraries

Place a mutually compatible 64-bit libimobiledevice runtime beside your WinUI app or in a dedicated directory and pass that path in `AfcTransportOptions.NativeLibraryDirectory`.

The P/Invoke loader recognizes:

- `libimobiledevice-1.0.dll` (or `libimobiledevice.dll`)
- `libplist-2.0.dll` (or `libplist.dll`)

The libimobiledevice distribution also needs its normal dependent DLLs (for example libusbmuxd and TLS/crypto dependencies) available to the Windows loader. Do not mix x86 and x64 builds.

This project does not redistribute third-party native binaries. Pin and ship one tested libimobiledevice runtime with your product, and include its LGPL notices/obligations in your distribution process.

## Runtime usage

```csharp
var afc = new AfcUsbTransport(new AfcTransportOptions
{
    NativeLibraryDirectory = @"C:\Program Files\MyProduct\ios-native",
    BufferSize = 1024 * 1024,
    MaxAttempts = 3,
});

var uploader = new ProductionMediaUploader(afc);
var jobId = await uploader.StageAsync(udid, @"D:\assets\clip.mp4", "video", progress, ct);
```

For end-to-end import, implement `IMediaHostActivator` using the WDA client already present in the WinUI application. Its job is only to foreground `com.dztauto.app` (or open `dztauto://import?job=<id>`) after staging. `ProductionMediaService` then polls `MediaResults/<job>.json` and returns a typed result.

## Production behavior

- 1 MiB default streaming buffer; no Base64 expansion.
- pooled buffers keep large-file RAM essentially constant.
- AFC short writes are continued from the exact pointer offset without copying the remaining block.
- uploads use `<destination>.uploading` and rename only after a successful close.
- payload/manifest ordering remains payload first, manifest last.
- same UDID + bundle operations are serialized in one transport instance.
- transient mux/service/time-out failures rebuild the entire House Arrest/AFC session and retry.
- remote paths are normalized and reject `.` / `..` traversal.
- downloads use a local `.downloading` file and rename only after completion.
- text downloads are capped at 16 MiB; large data must use `DownloadFileAsync`.
- cancellation is checked between bounded AFC chunks.

## Important cancellation limitation

libimobiledevice's AFC functions are synchronous C calls. A .NET cancellation token cannot interrupt one native `afc_file_write` already in progress; it takes effect before the next bounded chunk. With the default 1 MiB chunk this is appropriate for USB device control while avoiding a separate native worker process.
