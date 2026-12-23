#!/bin/bash
set -eu
cd "$(dirname "$0")"
staging=$(mktemp -d)
trap 'rm -rf "$staging"' EXIT
app="$staging/LineLens.app"
icons="$staging/LineLens.iconset"
cache="${TMPDIR:-/tmp}/LineLensSwiftCache"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$icons"
swiftc -swift-version 5 -target arm64-apple-macos14.0 -module-cache-path "$cache" Engine.swift App.swift Study.swift Settings.swift Service.swift -o "$app/Contents/MacOS/LineLens"
swift -module-cache-path "$cache" Icon.swift "$staging/base.png"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$staging/base.png" --out "$icons/icon_${size}x${size}.png" >/dev/null
    sips -z "$((size*2))" "$((size*2))" "$staging/base.png" --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/LineLens.icns"
cp Info.plist "$app/Contents/Info.plist"
codesign --force --options runtime --sign "${LINELENS_SIGN_IDENTITY:--}" "$app"
codesign --verify --strict "$app"
ditto "$app" ../LineLens.app
codesign --verify --strict ../LineLens.app
