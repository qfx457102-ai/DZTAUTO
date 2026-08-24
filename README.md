# WDA Video Production

Production-oriented iOS automation/video companion project.

## DZTAUTO branding

The installable host app is branded **DZTAUTO** with its own iOS AppIcon asset catalog. The default host bundle id is `com.dztauto.app` and the ReplayKit extension is `com.dztauto.app.broadcast`. See `docs/DZTAUTO_BRANDING.md`.


## What this package does

This project intentionally keeps control and video in separate processes:

1. **Appium-maintained WebDriverAgent v16.5.0** provides the XCTest automation substrate; V6 fast control bypasses the Appium server runtime.
2. **DZTAUTO** embeds a **ReplayKit Broadcast Upload Extension**.
3. The extension encodes video with **VideoToolbox H.264** and publishes a **raw Annex-B TCP stream on port 9200**.
4. GitHub Actions on `macos-26` + Xcode 26.6 builds two unsigned IPA artifacts for later signing.

The current Appium WDA release is pinned in `UPSTREAM.lock`; the workflow does not silently float to a newer WDA.

## Why video is not embedded directly into the XCTest runner

ReplayKit Broadcast Upload Extensions are application extensions embedded by a host application. Coupling them directly to Xcode's generated UI-test runner creates fragile lifecycle and signing behavior. Keeping a tiny VideoHost app gives better version isolation, crash containment, reproducibility, and independent upgrades while WDA remains standard upstream code.

## Artifacts

Running the GitHub workflow produces:

- `DZTAUTO-unsigned.ipa`
- `WebDriverAgentRunner-unsigned.ipa`
- SHA-256 checksum files
- the resolved WDA Git commit hash

Both IPA files are unsigned and must be signed with the correct application/extension entitlements and provisioning profiles before device installation.

## Build on GitHub Actions

1. Create an empty GitHub repository.
2. Upload this project and push it to `main`.
3. Open **Actions -> Build unsigned iOS artifacts -> Run workflow**.
4. Download the artifact `wda-video-unsigned-<run number>`.

No local Mac is required.

## Runtime

- WDA HTTP compatibility port: commonly `8100`; V6 FastControl device port: `9203`.
- Video device port: `9200`.
- Start `DZTAUTO`, then invoke its ReplayKit broadcast picker and select `DZTAUTO Broadcast`.
- Forward device TCP 9200 to the Windows machine using your preferred usbmux/mobile-device transport.
- Decode `127.0.0.1:9200` as raw H.264 Annex-B.

## Performance design

The video hot path is deliberately bounded:

- frames are throttled before encoding;
- at most three frames are in-flight;
- VideoToolbox hardware acceleration is requested;
- frame reordering is disabled for lower latency;
- TCP has a hard pending-byte ceiling;
- a slow client is disconnected rather than allowing latency/memory to grow without bound;
- only one video client is accepted per device;
- encoding is skipped entirely when no TCP consumer is connected;
- reconnect requests an immediate IDR frame for fast decoder recovery;
- video faults remain isolated from WDA control.

See `docs/ARCHITECTURE.md`.

## Important ReplayKit behavior

Apple's normal ReplayKit broadcast flow is system-mediated. The host app exposes `RPSystemBroadcastPickerView`; a broadcast must be started through that UI. In an automation farm, WDA can be used to drive the host app/picker where the OS permits it. Do not assume an unsigned/private background API can start ReplayKit invisibly on every iOS release.

## DeviceKit reference

The architecture was informed by the publicly documented DeviceKit iOS capability set (ReplayKit + H.264 + TCP), but DeviceKit source is **not vendored or copied** here. The implementation in `VideoCore` is independent so this package does not inherit DeviceKit's Functional Source License restrictions.

## Windows native AFC transport (v3)

This revision includes a direct C# P/Invoke transport in `WindowsClient/AfcUsbTransport.cs`. It opens the target app Documents container through House Arrest `VendDocuments`, converts the session to AFC, and streams binary data directly over USBMux. Large media no longer needs Appium/WebDriver Base64 transport.

The implementation includes atomic `.uploading`/rename commits, pooled 1 MiB buffers, short-write continuation without copying, per-device/bundle serialization, transient-session retry, path traversal rejection, streamed downloads, progress and cancellation. `ProductionMediaService` adds stage → host activation → result polling → typed completion handling. See `docs/AFC_WINDOWS.md`.

GitHub Actions now also contains `Validate Windows AFC client`, which compiles the .NET 8 client on `windows-latest`.

## Next production hardening steps

- test real-device orientation changes and parameter-set refresh;
- add a small local health/control socket for telemetry;
- expose encoder bitrate/FPS settings without App Group entitlements;
- add thermal-state adaptive bitrate/FPS;
- write a C# WinUI H.264 receiver with reconnection and timestamp instrumentation;
- real-device soak-test the pinned libimobiledevice Windows runtime and record AFC throughput/reconnect behavior;
- soak-test 8/16/32 simultaneous devices and record CPU, memory, thermal and end-to-end latency.

## Production media/file transfer (v2)

This revision adds a disk-backed media import pipeline intended for large automation assets. It intentionally does **not** rely on a permanent HTTP listener inside the host app because iOS may suspend that app while WDA is controlling another foreground application.

- Stage binary payloads in `Documents/MediaInbox/<job-id>.payload` over USB/House Arrest/AFC.
- Stage a matching JSON manifest in `Documents/MediaInbox/<job-id>.json`.
- Activate the host with WDA or open `dztauto://import?job=<job-id>`.
- Photos/videos are imported with PhotoKit `.addOnly` permission.
- Generic files are atomically retained under `Documents/Files`.
- Results are written to `Documents/MediaResults/<job-id>.json`.
- Optional SHA-256 is verified in 1 MiB streaming chunks; the whole media file is never loaded into RAM.
- Job/file-name sanitization prevents path traversal.
- One importer job runs at a time; default payload cap is 8 GiB and 512 MiB free-space reserve is enforced.
- Cancellation marker: `Documents/MediaCancelled/<job-id>.cancel`.

See `docs/MEDIA_TRANSFER.md`.

### Windows transport

For immediate compatibility, Appium XCUITest `mobile: pushFile` / `pullFile` can address a real device application's `documents` container when file sharing is enabled. For high-volume production transfers, use a direct House Arrest/AFC transport in the WinUI device layer so binary media is not base64-expanded through WebDriver. The project includes a transport-independent C# job/manifest builder under `WindowsClient/`.

### Low-latency video backpressure

The H.264 socket backlog guard has been reduced from 2 MiB to **512 KiB**. The policy remains fail-fast: if the consumer falls behind, disconnect and force a fresh IDR on reconnect instead of delivering stale historical frames.

## v4 production video receiver

The Windows side now includes a long-running H.264 transport/session layer instead of relying on `ffplay` as the product architecture:

- `H264TcpReceiver` — raw Annex-B TCP receiver with `TCP_NODELAY`
- receive-stall watchdog and reconnect backoff
- direct socket-to-decoder backpressure (no hidden managed frame queue)
- `VideoMetricsSnapshot` / `VideoHealthMonitor`
- `IH264Decoder` / `H264DecoderSink`
- zero-copy `D3D11VideoFrame` / `IVideoFrameRenderer` contracts
- `IUsbPortForwarder` abstraction
- `IosDeviceSession` to own one device's video forwarding lifecycle

The iOS sender was also hardened: only one `NWConnection.send` may be in flight. If the consumer falls behind enough that a predictive H.264 frame would have to be replaced, the sender drops the stale prediction chain, requests a fresh IDR, and resumes from SPS/PPS + IDR. This avoids both unbounded latency and long-lived corruption caused by arbitrarily dropping dependent P frames.

See `docs/VIDEO_PRODUCTION.md`.

## V5: matrix-aware adaptive video

V5 adds a farm-level `VideoStreamOrchestrator` designed for the matrix UI: selected devices receive Focus H.264; a bounded number of hovered devices may receive PreFocus H.264; ordinary visible cards receive low-frequency WDA JPEG previews; cards outside the viewport receive no visual traffic. The iOS Broadcast Extension now exposes a separate TCP 9201 profile-control plane and can reconfigure bitrate/FPS/output dimensions at runtime.

See `docs/VIDEO_SCHEDULING_V5.md` for budgets, mode semantics, local-port allocation, and the zero-copy focus-path requirement.

### V5 ports

- `9200`: raw H.264 Annex-B (Focus/PreFocus only)
- `9201`: line-delimited JSON video profile control
- `9202`: demand-driven low-resolution JPEG card preview (`uint32_be length + JPEG`)

For the selected right-side projection, use `FfmpegD3D11Decoder` + a WinUI `IVideoFrameRenderer` implementation so decoded frames remain `ID3D11Texture2D` resources. For ordinary device cards use `TcpThumbnailProvider`; the iPhone performs the downscale before USB transfer and automatically stops thumbnail encoding when demand disappears.

## V6: Appium-free low-latency FastControl

V6 removes Appium Server/XCUITest Driver from the latency-sensitive control path. The pinned WDA build is patched with a persistent binary TCP RPC service on **9203**, while WDA HTTP `8100` remains available as a compatibility/slow-path API.

FastControl provides HELLO/authentication, PING, CAPABILITIES, tap, double-tap, long-press, swipe, drag, UTF-8 text, Home, app activation and app termination. The Windows client uses `TCP_NODELAY`, request IDs, execution-time ACKs, heartbeats, reconnect, bounded payloads and an explicitly non-replaying failure policy for ambiguous input commands. The on-device executor has a bounded 32-command admission window so a bad client cannot create an unbounded gesture backlog.

The main path is now:

```text
WinUI -> persistent binary TCP -> USBMux -> WDA :9203 -> XCTest -> iOS
```

Appium is no longer required for these runtime controls. Direct WDA HTTP can still be used for element/source/settings operations where binary RPC would not improve the dominant XCTest cost.

For mouse interaction use `FastControlCoordinateMapper` plus `FastControlGestureController`: clicks are mapped from the letterboxed projection to XCTest **points** (not Retina pixels), and pointer-move storms are coalesced locally into a single atomic drag instead of flooding USB.

See `docs/FAST_CONTROL_V6.md`.
