# Windows video protocol

TCP port: `9200`

Payload: raw H.264 Annex-B byte stream. No custom framing is added. SPS/PPS are emitted before IDR access units, allowing standard low-latency H.264 decoders to reconnect without a proprietary parser.

Example decoder after USB port forwarding:

```bash
ffplay -fflags nobuffer -flags low_delay -probesize 32 -analyzeduration 0 -framedrop -f h264 tcp://127.0.0.1:9200
```

For WinUI production use, prefer an in-process decoder (FFmpeg libraries or Media Foundation) rather than spawning `ffplay` per device.
