# FFmpeg D3D11VA zero-copy decoder bridge

This optional native bridge is the production hot-path decoder for the focused device. It uses FFmpeg's H.264 parser/decoder with `AV_HWDEVICE_TYPE_D3D11VA`. Decoded frames remain GPU-backed; the callback receives an `ID3D11Texture2D*` plus D3D11 array-slice index. The bridge calls `AddRef` before handing a texture to managed code and the managed frame lease calls `wda_d3d11_texture_release` when rendering completes.

Build against the same pinned FFmpeg major version you deploy. Do not mix arbitrary FFmpeg headers and DLLs. Configure CMake with `FFMPEG_INCLUDE_DIR` and `FFMPEG_LIBRARY_DIR`.

The bridge intentionally keeps FFmpeg out of the card-preview path. Only Focus/PreFocus streams instantiate hardware decoders; ordinary cards use throttled snapshots.
