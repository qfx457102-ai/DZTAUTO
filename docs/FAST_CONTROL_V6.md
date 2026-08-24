# V6 FastControl RPC

V6 removes Appium Server and Appium XCUITest Driver from the latency-sensitive runtime control path. WebDriverAgent/XCTest remains the on-device execution substrate because XCTest still owns the reliable cross-application UI automation capability.

## Data path

```text
WinUI
  -> persistent TCP (binary RPC)
  -> USBMux local port forward
  -> WDA FastControl :9203
  -> XCTest / XCEventGenerator / FBKeyboard
  -> iOS application
```

WDA HTTP `:8100` is retained for compatibility and slow/complex operations such as source trees and element queries. It is not required for tap/swipe/drag/text/app activate/terminate in the V6 fast path.

## Port

- device `9203/tcp`: FastControl binary RPC
- keep `9200`: H.264
- keep `9201`: video profile control
- keep `9202`: thumbnail preview

Allocate a unique local USB-forward port for each device, for example 19203, 19213, 19223...

## Protocol

Every integer is network byte order. Request and response headers are exactly 24 bytes.

Request:

```text
uint32 magic       = 0x57444136 ("WDA6")
uint8  version     = 1
uint8  command
uint16 flags
uint32 requestId
uint32 payloadLen
uint64 clientMonotonicNanos
payload[payloadLen]
```

Response:

```text
uint32 magic       = 0x57444136
uint8  version     = 1
uint8  command
uint16 status
uint32 requestId
uint32 payloadLen
uint64 serverExecutionNanos
payload[payloadLen]
```

Maximum payload is 1 MiB. The server has a bounded 32-command admission window; it never accepts an unbounded queue. ACK commands receive `Busy` when saturated. NO_ACK commands may be dropped under overload and therefore must only be used where loss is acceptable.

## Commands

- `0x01 HELLO`: required first command. Payload is optional UTF-8 pre-shared token.
- `0x02 PING`
- `0x03 CAPABILITIES`: returns screen point size, scale, orientation, active bundle id and command list.
- `0x10 TAP`: two float32 BE values: x, y.
- `0x11 DOUBLE_TAP`: x, y.
- `0x12 LONG_PRESS`: x, y, uint32 durationMs.
- `0x13 SWIPE`: x1, y1, x2, y2, durationMs.
- `0x14 DRAG`: same payload as swipe.
- `0x20 TYPE_TEXT`: UTF-8.
- `0x21 HOME`
- `0x22 ACTIVATE_APP`: UTF-8 bundle id.
- `0x23 TERMINATE_APP`: UTF-8 bundle id.

Gesture duration is clamped to 1..10000 ms so a malformed client cannot pin the XCTest command executor indefinitely.

## Authentication

If WDA is launched with environment variable `WDA_FAST_CONTROL_TOKEN`, HELLO must contain that exact UTF-8 token. Comparison is performed without an early-exit byte comparison. When the environment variable is absent, authentication is disabled; this is acceptable only when the device service is exclusively exposed through a trusted USBMux tunnel.

For production deployments, set a random per-installation or per-device token whenever the WDA launch mechanism supports environment injection.

## Reliability rules

- persistent TCP connection; no connect-per-click cost;
- `TCP_NODELAY` on both ends;
- server keepalive and 15 s receive timeout;
- client 2 s heartbeat and automatic socket reconnect;
- ACKs carry both request id and on-device execution duration;
- socket failure does **not** automatically replay a tap/drag because the device may already have executed it;
- loss of connection fails pending commands as *execution state ambiguous*;
- commands are serialized on-device to avoid concurrent XCTest gesture corruption;
- command queue admission is bounded;
- malformed magic/version/length closes or rejects the connection.

## WinUI interaction

`FastControlCoordinateMapper` maps the actual letterboxed video-content rectangle to XCTest logical points returned by `CAPABILITIES`. Do not map against encoded pixel dimensions directly; Retina video pixels and XCTest points are not the same coordinate space.

`FastControlGestureController` coalesces a WinUI pointer gesture locally. Hundreds of pointer-move events are not sent over USB. A short press/release becomes one TAP; a drag becomes one atomic DRAG RPC at release. This prevents mouse-event backlog.

## Appium removal boundary

V6 does not require Appium Server for the fast path. The following remain WDA/XCTest concerns and may continue to use direct WDA HTTP if needed:

- element lookup and accessibility hierarchy;
- `/source` and inspector/debug operations;
- complex WebDriver/W3C action sequences not yet represented by FastControl;
- uncommon WDA settings.

The Windows product should call WDA HTTP directly for those operations rather than proxying them through Appium unless compatibility is required.

## Build integration

`scripts/apply-fast-control-patch.py` copies the V6 server into fetched WDA and imports it from `FBWebServer.m`. This avoids editing `project.pbxproj`, which makes the patch less brittle across upstream WDA Xcode-project changes. The patch is idempotent and the macOS CI verifies its marker before artifact upload.

The current environment used to create this source package does not contain Apple iOS SDK/Xcode, so real arm64 compilation still occurs in the included GitHub Actions macOS job.
