#!/usr/bin/env bash
# Builds TouchCentre.app on a Mac. Usage: build-mac.sh [osx-arm64|osx-x64]
set -euo pipefail
cd "$(dirname "$0")/.."
rid="${1:-osx-arm64}"
app="dist/$rid/TouchCentre.app"

rm -rf "dist/$rid"
mkdir -p "$app/Contents/MacOS"
dotnet publish TouchCentre.App -c Release -r "$rid" --self-contained -o "$app/Contents/MacOS"
cp packaging/Info.plist "$app/Contents/Info.plist"
# Ad-hoc signature: enough to run locally, not notarised.
codesign --force --deep --sign - "$app"
ditto -c -k --keepParent "$app" "dist/TouchCentre-$rid.zip"
echo "Built dist/TouchCentre-$rid.zip"
