# WinUI rendering integration

This folder is intentionally separate from the transport library so the core client can be unit-tested on `net8.0` without a WinUI runtime.

Production render path:

`H264TcpReceiver -> Media Foundation/D3D11 decoder -> ID3D11Texture2D -> SwapChainPanel`

Do not convert decoded frames to `SoftwareBitmap`, PNG/JPEG, or managed BGRA arrays per frame; those paths add copies, GC pressure, and latency.

The decoder should keep NV12 surfaces on the GPU, and the renderer should use a small texture/swap-chain pool (normally 2-3 surfaces) with drop-latest behavior at the presentation boundary. The transport layer itself intentionally has no frame queue.
