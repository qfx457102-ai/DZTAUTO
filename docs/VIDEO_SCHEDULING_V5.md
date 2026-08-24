# V5 production video scheduling

V5 is optimized for matrix UIs with tens of connected phones. It intentionally separates the hot interactive path from card previews.

## Modes

| Mode | Transport | Typical profile | Purpose |
|---|---|---:|---|
| Off | none | 0 fps | invisible/background cards |
| Thumbnail | optional H.264 | 180x320 @ 2 fps, 180 Kbps | diagnostics only; not default for cards |
| PreFocus | H.264 | 360x640 @ 10 fps, 0.9 Mbps | hovered/warm device |
| Focus | H.264 | up to 1080x1920 @ 30 fps, 5 Mbps | selected interactive device |

The Windows orchestrator uses **WDA JPEG snapshots** for ordinary visible cards. This avoids keeping a hardware H.264 decoder and continuous USB stream alive for every phone.

## UI scheduling policy

1. Selected device: Focus.
2. A small number of hovered visible devices: PreFocus.
3. Visible, non-selected cards: 1 fps JPEG preview (350 ms while hovered if PreFocus budget is exhausted).
4. Invisible/scrolled-out cards: no preview work and no continuous video.
5. Mode transitions are debounced to avoid rapid start/stop churn while the pointer moves across cards.

## Zero-copy hot path

The Focus path must remain:

`Annex-B H264 -> hardware decoder -> ID3D11Texture2D -> SwapChain -> SwapChainPanel`

Do not convert focus frames through `byte[]`, `SoftwareBitmap`, `WriteableBitmap`, or CPU BGRA buffers. A 1080x1920 BGRA frame is ~8.3 MB; at 30 fps that is ~249 MB/s per device before additional copies.

CPU-backed JPEG bytes are permitted only for low-frequency card previews because they are small and deliberately throttled.

## iPhone control plane

- `9200/tcp`: raw H.264 Annex-B only.
- `9201/tcp`: line-delimited JSON profile control.

Examples:

```json
{"mode":"focus"}
{"mode":"prefocus"}
{"mode":"off"}
```

The extension recreates the VideoToolbox compression session on profile changes, forces a new IDR, and preserves the single-in-flight/no-stale-queue behavior from v4.

## Multi-device local ports

Every physical device has the same device-side ports (9200/9201), but the Windows controller must allocate unique localhost pairs, for example:

- Device A: 19200 -> 9200, 19201 -> 9201
- Device B: 19210 -> 9200, 19211 -> 9201
- Device C: 19220 -> 9200, 19221 -> 9201

Use `DeviceVideoPorts` when creating each `IosDeviceSession`, and configure `H264VideoOptions.Port` / `VideoStreamControlClient` with the matching local ports.

## Recommended 50-device budget

- 1 Focus stream.
- 0-2 PreFocus streams.
- 8-12 visible card previews per scheduling pass.
- 1 fps normal card refresh.
- no visual traffic for scrolled-out cards.

This keeps continuous H.264 bandwidth near the focused devices rather than multiplying it by the total connected-device count.

## Native card-preview channel (9202)

V5 adds a one-shot snapshot socket in the ReplayKit extension. The iPhone scales and JPEG-encodes the preview before it crosses USB. Wire format is `uint32_be length + JPEG`. The thumbnail cache is demand-driven: a request enables ~3 seconds of 1-fps generation, then encoding stops automatically if the card is no longer requested.

For production use prefer `TcpThumbnailProvider` over the compatibility `WdaThumbnailProvider` so full-resolution screenshots never cross USB just to paint a small matrix card.

## Focus decoder

`WindowsNative/FfmpegD3D11Decoder` implements the focused hot path with FFmpeg D3D11VA. `av_parser_parse2` accepts arbitrary TCP chunk boundaries; decoded D3D11 textures are AddRef'd and transferred to managed `D3D11VideoFrame` leases. `LatestD3D11FrameDispatcher` retains at most one not-yet-rendered GPU frame and disposes stale textures immediately. No decoded BGRA `byte[]` is created.
