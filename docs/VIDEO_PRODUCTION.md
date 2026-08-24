# Production video pipeline

## Sender invariants

The ReplayKit extension encodes H.264 with VideoToolbox and writes standard Annex-B to TCP port 9200.

The TCP server permits only one in-flight `NWConnection.send`. It does not build a historical frame queue. If the consumer falls behind far enough that an unsent access unit would need to be replaced, the sender enters resync mode, discards non-keyframes, requests a new IDR, and resumes from the fresh IDR/SPS/PPS chain.

This is deliberate: interactive device control should prefer a brief dropped frame over rendering stale history.

## Receiver invariants

`H264TcpReceiver` performs direct socket-to-decoder delivery. There is no managed video queue between TCP and the decoder. Backpressure therefore reaches the sender instead of becoming hidden latency on Windows.

The receiver provides:

- TCP_NODELAY
- bounded socket receive buffer
- connect timeout
- receive-stall watchdog
- exponential reconnect backoff
- stream-reset notification to the decoder after every reconnect
- counters for bytes, receive calls, socket faults and reconnects
- instantaneous receive bitrate and last-byte gap

## Hardware decode / rendering

Production WinUI should implement `IH264Decoder` using Media Foundation + D3D11 (preferred on Windows) or an FFmpeg hardware decoder. Decoded NV12 surfaces should stay on the GPU and be handed to `IVideoFrameRenderer` as D3D11 textures.

Avoid `SoftwareBitmap`, JPEG, PNG, CPU BGRA conversion, or a per-frame managed `byte[]` in the hot path.

## USB forwarding

`IUsbPortForwarder` deliberately isolates the forwarding implementation from the session. A deployment can use a pinned libimobiledevice/usbmux implementation without changing video or automation code. `IosDeviceSession` owns the lifetime of the forward and the reconnecting TCP receiver independently from WDA and AFC.
