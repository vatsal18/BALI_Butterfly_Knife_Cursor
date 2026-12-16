#!/usr/bin/env bash
# BALI macOS preview: native Apple Silicon or Intel app, or universal binary.
# Requires macOS 12 or newer and a working Apple Swift compiler/Xcode tools.
set -euo pipefail
ROOT="$(cd -- "$(dirname -- "$0")" && pwd)"
VERSION="1.2.2"
if [[ "$(uname -s)" != "Darwin" ]]; then
  echo "Build on macOS using Xcode or Apple's Command Line Tools." >&2
  exit 1
fi
if ! xcrun --find swiftc >/dev/null 2>&1; then
  echo "Install Xcode or Apple's Command Line Tools (xcode-select --install), then retry." >&2
  exit 1
fi
OUT="$ROOT/dist"
APP="$OUT/BALI.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
SDK="$(xcrun --sdk macosx --show-sdk-path)"
SOURCES=("$ROOT/Sources/Motion.swift" "$ROOT/Sources/Renderer.swift" "$ROOT/Sources/SelfTest.swift" "$ROOT/Sources/main.swift")
compile() {
  local arch="$1"
  local target="$2"
  xcrun swiftc -swift-version 5 -O -sdk "$SDK" -target "${arch}-apple-macosx12.0" \
    -framework AppKit -framework SwiftUI -framework Metal -framework MetalKit -framework QuartzCore -framework CoreGraphics \
    "${SOURCES[@]}" -o "$target"
}
if [[ "${1:-}" == "--universal" ]]; then
  compile arm64 "$OUT/BALI-arm64"
  compile x86_64 "$OUT/BALI-x86_64"
  xcrun lipo -create "$OUT/BALI-arm64" "$OUT/BALI-x86_64" -output "$APP/Contents/MacOS/BALI"
else
  compile "$(uname -m)" "$APP/Contents/MacOS/BALI"
fi
cp "$ROOT/Resources/Info.plist" "$APP/Contents/Info.plist"
cp "$ROOT/Resources/motion.json" "$ROOT/Resources/BALI.metal" "$ROOT/Resources/BALI.icns" "$APP/Contents/Resources/"
chmod 755 "$APP/Contents/MacOS/BALI"
# Ad-hoc signing is for local development, not Developer ID distribution or notarization.
codesign --force --sign - "$APP"
"$APP/Contents/MacOS/BALI" --self-test
ditto -c -k --keepParent "$APP" "$OUT/BALI-macOS-$VERSION.zip"
echo "Built: $APP"
echo "Archive: $OUT/BALI-macOS-$VERSION.zip"
echo "This is a development build, not a notarized public installer."
