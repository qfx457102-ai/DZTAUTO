#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REF="${WDA_REF:-v16.5.0}"
DEST="${1:-$ROOT/vendor/WebDriverAgent}"
rm -rf "$DEST"
mkdir -p "$(dirname "$DEST")"
git clone --depth 1 --branch "$REF" https://github.com/appium/WebDriverAgent.git "$DEST"
printf 'Fetched WebDriverAgent %s\n' "$REF"
git -C "$DEST" rev-parse HEAD | tee "$ROOT/build-wda-resolved-sha.txt"
