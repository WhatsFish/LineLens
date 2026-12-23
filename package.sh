#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
out="${LINELENS_OUT:-..}"
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
codesign --verify --strict "$out/LineLens.app"
ditto "$out/LineLens.app" "$folder/LineLens.app"
ln -s /Applications "$folder/Applications"
hdiutil create -ov -volname "LineLens $version" -srcfolder "$folder" -format UDZO "$out/LineLens-$version-arm64.dmg"
