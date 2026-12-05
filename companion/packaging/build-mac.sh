#!/usr/bin/env bash
# Builds TouchCentre.app on a Mac. Usage: build-mac.sh [osx-arm64|osx-x64]
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-osx-arm64}"
app="dist/$rid/TouchCentre.app"

rm -rf "dist/$rid"
mkdir -p "$app/Contents/MacOS"
dotnet publish TouchCentre.App -c Release -r "$rid" --self-contained -o "$app/Contents/MacOS"
rm -f "$app/Contents/MacOS/"*.pdb
cp packaging/Info.plist "$app/Contents/Info.plist"

# macOS wants its icon as an .icns holding several sizes.
iconset="dist/$rid/icon.iconset"
mkdir -p "$iconset" "$app/Contents/Resources"
for size in 16 32 128 256 512; do
  sips -z $size $size packaging/icon.png --out "$iconset/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) packaging/icon.png --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/icon.icns"
# Ad-hoc signature: enough to run locally, not notarised.
codesign --force --deep --sign - "$app"
ditto -c -k --keepParent "$app" "dist/TouchCentre-$rid.zip"
echo "Built dist/TouchCentre-$rid.zip"
