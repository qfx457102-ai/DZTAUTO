# Production architecture

## Components

- **WebDriverAgentRunner** — device automation/control only (HTTP/WDA).
- **DZTAUTO** — minimal host application used to expose Apple's system broadcast picker.
- **BroadcastUploadExtension** — ReplayKit video capture process.
- **VideoCore** — independent low-latency VideoToolbox H.264 encoder and raw TCP server.
- **Windows client** — forwards device port 9200 over USB, decodes Annex-B H.264 and renders it.

## Data path

ReplayKit `CMSampleBuffer` -> bounded frame gate -> hardware VideoToolbox encoder -> Annex-B H.264 -> single-client TCP 9200 -> USB forwarding -> Windows decoder.

## Failure isolation

The video extension is a separate process from WDA. A video encoder/network fault cannot terminate the WDA control channel. A WDA restart does not require rebuilding the video pipeline.

## Backpressure policy

ReplayKit extensions have a tight process memory budget. The server intentionally does not queue an unlimited number of encoded frames. When the pending network payload reaches the configured cap, the slow client is disconnected so it can reconnect and resume from a fresh keyframe instead of increasing latency indefinitely.

## Production defaults

- 30 fps maximum input rate
- 4 Mbps H.264 target bitrate
- 2 second keyframe interval
- 3 in-flight encode frames maximum
- 2 MiB pending TCP payload maximum
- one TCP video client per device
- encoder sleeps when no video client is connected
- a fresh client connection requests an immediate keyframe for fast decoder lock-on

These are starting defaults, not universal optimums. Device temperature, resolution, USB forwarding implementation, decoder latency, and the number of simultaneously connected phones should be measured before increasing them.

## V6 control plane

The production runtime no longer requires Appium as an intermediary. `WebDriverAgentRunner` is patched at build time with `FBFastControlServer` on TCP 9203. Common latency-sensitive commands travel as a persistent binary stream directly from the Windows device session through USBMux. WDA HTTP remains an independent compatibility/inspection plane. FastControl and video failures are isolated from one another.
