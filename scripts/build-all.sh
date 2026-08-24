#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
"$ROOT/scripts/build-video-unsigned.sh"
"$ROOT/scripts/build-wda-unsigned.sh"
ls -lh "$ROOT/build/export"
