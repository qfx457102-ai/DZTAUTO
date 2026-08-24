# V6 release notes

## Added

- WDA FastControl binary TCP service on device port 9203.
- Build-time, idempotent WDA patcher with no `project.pbxproj` edits.
- Required HELLO handshake and optional `WDA_FAST_CONTROL_TOKEN` authentication.
- Binary request IDs and on-device execution-time acknowledgements.
- Tap, double tap, long press, swipe, drag, text, Home, activate app and terminate app fast commands.
- Bounded 32-command on-device admission window.
- Windows persistent `FastControlClient` with TCP_NODELAY, heartbeats and reconnect.
- Ambiguous-execution safety: input commands are never automatically replayed after a transport failure.
- `FastControlWdaClient` adapter for existing `IWdaControlClient` consumers.
- `FastControlDeviceSession` for per-UDID USB forwarding lifecycle.
- Device geometry capabilities and letterbox-aware `FastControlCoordinateMapper`.
- `FastControlGestureController` to collapse pointer-move storms into one atomic tap/drag.
- FastControl telemetry for sent commands, ACKs, failures, reconnects, RTT and server execution time.

## Compatibility

- WDA HTTP 8100 remains available.
- Video 9200, video control 9201, thumbnail 9202 and AFC media/file transport are unchanged.
- Appium Server is not required for V6 common runtime control.

## Verification boundary

The source-generation environment has Swift/Linux tooling but not Xcode/iOS SDK or .NET SDK. The package therefore includes macOS Xcode and Windows .NET GitHub Actions as the authoritative compilation gates. No claim is made that the unsigned IPA or Windows DLL was compiled in the source-generation environment.
