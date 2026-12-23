#!/bin/bash
# Keep distribution credentials on the release Mac. Never run this in PR jobs.
set -euo pipefail
cd "$(dirname "$0")/.."
test -z "$(git status --porcelain)" || { echo 'Commit release inputs first.' >&2; exit 1; }
export LINELENS_OUT="$PWD/.build/stable"
profile="${LINELENS_NOTARY_PROFILE:-LineLens}"
case "${LINELENS_SIGN_IDENTITY:-}" in
    'Developer ID Application: '*) ;;
    *) echo 'Set LINELENS_SIGN_IDENTITY to the full Developer ID Application identity.' >&2; exit 1 ;;
esac
security find-identity -v -p codesigning | grep -Fq "\"$LINELENS_SIGN_IDENTITY\"" || { echo 'Missing Developer ID identity.' >&2; exit 1; }
xcrun notarytool history --keychain-profile "$profile" >/dev/null
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
app="$LINELENS_OUT/LineLens.app"
dmg="$LINELENS_OUT/LineLens-$version-arm64.dmg"
notarize() {
    xcrun notarytool submit "$1" --keychain-profile "$profile" --wait --output-format json > "$1.notary.json"
    test "$(plutil -extract status raw "$1.notary.json")" = Accepted
}
mkdir -p "$LINELENS_OUT"
: > "$LINELENS_OUT/commit"
git rev-parse HEAD > "$LINELENS_OUT/build-commit"
python3 scripts/release.py > "$LINELENS_OUT/release.md"
bash scripts/tool.sh test
bash build.sh
ditto -c -k --keepParent "$app" "$app.zip"
notarize "$app.zip"
xcrun stapler staple "$app"
xcrun stapler validate "$app"
spctl --assess --type execute --verbose "$app"
bash package.sh
codesign --timestamp --sign "$LINELENS_SIGN_IDENTITY" "$dmg"
notarize "$dmg"
xcrun stapler staple "$dmg"
xcrun stapler validate "$dmg"
spctl --assess --type open --context context:primary-signature --verbose "$dmg"
hdiutil verify "$dmg"
python3 scripts/appcast.py "$LINELENS_OUT"
cd "$LINELENS_OUT"
shasum -a 256 "${dmg##*/}" > "$dmg.sha256"
shasum -a 256 -c "$dmg.sha256"
mv build-commit commit
