#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
catalog="$PWD/shared/models.json"
resources="$PWD/shared"
scene="$PWD/design/lesson.json"
icons="$PWD/shared/provider-icons"
export LINELENS_OUT="$PWD/.build/dist"
mkdir -p "$LINELENS_OUT"
python3 scripts/release.py > .build/release.md
python3 scripts/model_catalog.py
bash scripts/tool.sh test
bash build.sh
bash package.sh
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
cd "$LINELENS_OUT"
dmg="LineLens-$version-arm64.dmg"
hdiutil verify "$dmg"
mount=$(mktemp -d)
hdiutil attach -readonly -nobrowse -mountpoint "$mount" "$dmg"
trap 'hdiutil detach "$mount"; rmdir "$mount"' EXIT
codesign --verify --deep --strict "$mount/LineLens.app"
diff -qr "$icons" "$mount/LineLens.app/Contents/Resources/provider-icons"
cmp "$scene" "$mount/LineLens.app/Contents/Resources/lesson.json"
for file in ECDICT.sqlite ECDICT-LICENSE.txt; do
    cmp "$resources/$file" "$mount/LineLens.app/Contents/Resources/$file"
done
cmp "$catalog" "$mount/LineLens.app/Contents/Resources/models.json"
test -x "$mount/LineLens.app/Contents/Frameworks/Sparkle.framework/Sparkle"
test "$(readlink "$mount/Applications")" = /Applications
test "$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$mount/LineLens.app/Contents/Info.plist")" = "$version"
shasum -a 256 "$dmg" > "$dmg.sha256"
shasum -a 256 -c "$dmg.sha256"
