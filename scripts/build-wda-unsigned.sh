#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WDA="$ROOT/vendor/WebDriverAgent"
BUILD="$ROOT/build/wda"
EXPORT="$ROOT/build/export"

if [ ! -d "$WDA/WebDriverAgent.xcodeproj" ]; then
  "$ROOT/scripts/fetch-wda.sh" "$WDA"
fi
rm -rf "$BUILD"
mkdir -p "$BUILD" "$EXPORT"

"$ROOT/scripts/apply-fast-control-patch.py" "$WDA"

xcodebuild \
  -project "$WDA/WebDriverAgent.xcodeproj" \
  -scheme WebDriverAgentRunner \
  -configuration Release \
  -sdk iphoneos \
  -derivedDataPath "$BUILD/DerivedData" \
  CODE_SIGNING_ALLOWED=NO \
  CODE_SIGNING_REQUIRED=NO \
  CODE_SIGN_IDENTITY="" \
  build-for-testing

RUNNER_APP="$(find "$BUILD/DerivedData/Build/Products" -type d -name 'WebDriverAgentRunner-Runner.app' -print -quit)"
if [ -z "$RUNNER_APP" ]; then
  echo "WebDriverAgentRunner-Runner.app not found" >&2
  find "$BUILD/DerivedData/Build/Products" -maxdepth 4 -type d -name '*.app' -print || true
  exit 3
fi

rm -rf "$BUILD/Payload"
mkdir -p "$BUILD/Payload"
cp -R "$RUNNER_APP" "$BUILD/Payload/"
(
  cd "$BUILD"
  /usr/bin/zip -qry "$EXPORT/WebDriverAgentRunner-unsigned.ipa" Payload
)
/usr/bin/shasum -a 256 "$EXPORT/WebDriverAgentRunner-unsigned.ipa" | tee "$EXPORT/WebDriverAgentRunner-unsigned.ipa.sha256"
