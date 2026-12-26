#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
app=/Applications/LineLens.app
bundle=studio.linelens.mac
build=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' Info.plist)
version=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' Info.plist)
mkdir -p .build
work=$(mktemp -d .build/local.XXXXXXXX)
trap 'rm -rf "$work"' EXIT
if [[ $# == 0 ]]; then
    LINELENS_OUT="$work" bash build.sh
    sourceApp="$work/LineLens.app"
else
    sourceApp=$1
fi

field() {
    /usr/libexec/PlistBuddy -c "Print :$2" "$1/Contents/Info.plist"
}
verify() {
    codesign --verify --strict --deep "$1"
    [[ $(field "$1" CFBundleIdentifier) == "$bundle" ]]
    [[ $(field "$1" CFBundleVersion) == "$build" ]]
    [[ $(field "$1" CFBundleShortVersionString) == "$version" ]]
}
verify "$sourceApp"
if [[ -L "$app" ]]; then
    echo 'Unexpected application symlink.' >&2
    exit 1
fi
if [[ -e "$app" ]]; then
    [[ $(field "$app" CFBundleIdentifier) == "$bundle" ]]
    previous=$(field "$app" CFBundleVersion)
    if ((previous > build)); then
        echo "Installed build $previous is newer than $build." >&2
        exit 1
    fi
    backup=$(mktemp -d .build/backup.XXXXXXXX)
    ditto -c -k --keepParent "$app" "$backup/LineLens-$previous.zip"
    echo "Previous build archived in $backup"
fi

ditto "$sourceApp" "$work/staged.app"
verify "$work/staged.app"
swift - "$work/staged.app" "$app" "$bundle" <<'SWIFT'
import AppKit
let args = CommandLine.arguments
let target = URL(fileURLWithPath: args[2])
let files = FileManager.default
let staging = try files.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: target, create: true)
defer { try? files.removeItem(at: staging) }
let copy = staging.appendingPathComponent("LineLens.app")
try files.copyItem(at: URL(fileURLWithPath: args[1]), to: copy)
guard NSRunningApplication.runningApplications(withBundleIdentifier: args[3]).isEmpty else {
    print("请先结束跟看并退出 LineLens，再运行安装脚本。")
    exit(1)
}
if files.fileExists(atPath: target.path) {
    _ = try files.replaceItemAt(target, withItemAt: copy, options: .usingNewMetadataOnly)
} else {
    try files.moveItem(at: copy, to: target)
}
SWIFT
verify "$app"
if [[ "${2:-}" == --check-maimemo ]]; then
    open "$app" --stdout "$PWD/$work/access.log" --args --check-maimemo
else
    open "$app" --stdout "$PWD/$work/access.log" --args --check-access
fi
swift - "$app" "$bundle" <<'SWIFT'
import AppKit
let args = CommandLine.arguments
for _ in 0..<50 {
    let apps = NSRunningApplication.runningApplications(withBundleIdentifier: args[2])
    if apps.count == 1, let app = apps.first, app.isFinishedLaunching, app.bundleURL?.path == args[1] {
        print("Running \(args[1]) (PID \(app.processIdentifier))")
        exit(0)
    }
    RunLoop.current.run(until: Date().addingTimeInterval(0.2))
}
print("Could not verify the installed process.")
exit(1)
SWIFT
echo "LineLens $version (Build $build)"
if [[ "${2:-}" == --check-maimemo ]]; then
    for _ in {1..20}; do
        if [[ -s "$work/access.log" ]]; then break; fi
        sleep 1
    done
    sleep 10
fi
if [[ -s "$work/access.log" ]]; then cat "$work/access.log"; fi
