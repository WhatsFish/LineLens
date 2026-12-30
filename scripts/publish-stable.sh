#!/bin/bash
# Publish only a locally notarized build, then activate its update feed.
set -euo pipefail
cd "$(dirname "$0")/.."
case "${1:-}" in
    ""|--joint) ;;
    *) echo 'Usage: bash scripts/publish-stable.sh [--joint]' >&2; exit 2 ;;
esac
repo=WhatsFish/LineLens
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
tag="stable-$version"
folder=.build/stable
name="LineLens-$version-arm64.dmg"
test "$(git branch --show-current)" = main
test -z "$(git status --porcelain)"
git fetch origin main
test "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)"
test "$(git rev-parse HEAD)" = "$(cat "$folder/commit")"
xcrun stapler validate "$folder/$name"
(cd "$folder" && shasum -a 256 -c "$name.sha256")
python3 scripts/appcast.py "$folder"
if [[ "${1:-}" == --joint ]]; then
    python3 scripts/joint_release.py --publish
elif ! gh release view "$tag" -R "$repo" >/dev/null 2>&1; then
    gh release create "$tag" -R "$repo" --target "$(git rev-parse HEAD)" --latest=false --title "LineLens $version · macOS" \
        --notes-file "$folder/release.md" "$folder/$name" "$folder/$name.sha256"
fi
url="https://github.com/$repo/releases/download/$tag/$name"
curl --fail --location --retry 3 --silent --show-error "$url" -o "$folder/remote.dmg"
cmp "$folder/$name" "$folder/remote.dmg"
cp "$folder/appcast.xml" docs/appcast.xml
git add docs/appcast.xml
git commit -m "Offer signed LineLens $version to Sparkle clients"
git push origin main
