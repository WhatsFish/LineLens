#!/bin/bash
set -eu
cd "$(dirname "$0")"
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
codesign --verify --strict ../LineLens.app
ditto ../LineLens.app "$folder/LineLens.app"
ln -s /Applications "$folder/Applications"
hdiutil create -volname "LineLens $version" -srcfolder "$folder" -format UDZO "../LineLens-$version-arm64.dmg"
