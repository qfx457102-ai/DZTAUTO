#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
BUILD="$ROOT/build/video"
EXPORT="$ROOT/build/export"
rm -rf "$BUILD"
mkdir -p "$BUILD" "$EXPORT"

if ! command -v xcodegen >/dev/null 2>&1; then
  echo "xcodegen is required (brew install xcodegen)" >&2
  exit 2
fi

cd "$ROOT"
xcodegen generate

xcodebuild \
  -project DZTAUTO.xcodeproj \
  -scheme DZTAUTO \
  -configuration Release \
  -sdk iphoneos \
  -derivedDataPath "$BUILD/DerivedData" \
  CODE_SIGNING_ALLOWED=NO \
  CODE_SIGNING_REQUIRED=NO \
  CODE_SIGN_IDENTITY="" \
  build

APP="$BUILD/DerivedData/Build/Products/Release-iphoneos/DZTAUTO.app"
test -d "$APP"
rm -rf "$BUILD/Payload"
mkdir -p "$BUILD/Payload"
cp -R "$APP" "$BUILD/Payload/"
(
  cd "$BUILD"
  /usr/bin/zip -qry "$EXPORT/DZTAUTO-unsigned.ipa" Payload
)
/usr/bin/shasum -a 256 "$EXPORT/DZTAUTO-unsigned.ipa" | tee "$EXPORT/DZTAUTO-unsigned.ipa.sha256"
