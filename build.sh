#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
out="${LINELENS_OUT:-..}"
mkdir -p "$out"
staging=$(mktemp -d)
trap 'rm -rf "$staging"' EXIT
app="$staging/LineLens.app"
icons="$staging/LineLens.iconset"
cache="${TMPDIR:-/tmp}/LineLensSwiftCache"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$icons"
sdk=$(bash scripts/sparkle.sh)
identity="${LINELENS_SIGN_IDENTITY:--}"
framework="$app/Contents/Frameworks/Sparkle.framework"
mkdir -p "$app/Contents/Frameworks"
ditto "$sdk/Sparkle.framework" "$framework"
cp "$sdk/LICENSE" "$app/Contents/Resources/Sparkle-LICENSE.txt"
swiftc -F "$sdk" -Xlinker -rpath -Xlinker '@executable_path/../Frameworks' -swift-version 5 -target arm64-apple-macos14.0 -module-cache-path "$cache" Engine.swift Follow.swift App.swift Study.swift Settings.swift Service.swift -o "$app/Contents/MacOS/LineLens"
swift -module-cache-path "$cache" Icon.swift "$staging/base.png"
for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$staging/base.png" --out "$icons/icon_${size}x${size}.png" >/dev/null
    sips -z "$((size*2))" "$((size*2))" "$staging/base.png" --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/LineLens.icns"
cp Info.plist "$app/Contents/Info.plist"
sign=(codesign --force --options runtime --sign "$identity")
if [[ "$identity" == "Developer ID Application:"* ]]; then
    sign+=(--timestamp)
fi
nested="$framework/Versions/B"
for component in "$nested"/XPCServices/*.xpc "$nested/Autoupdate" "$nested/Updater.app" "$framework" "$app"; do
    "${sign[@]}" "$component"
done
codesign --verify --deep --strict "$app"
ditto "$app" "$out/LineLens.app"
codesign --verify --deep --strict "$out/LineLens.app"
