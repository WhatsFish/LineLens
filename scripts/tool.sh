#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
case "${1:-test}" in
    test) source=Tests/Checks.swift ;;
    screenshots) source=scripts/Screenshots.swift ;;
    *) echo 'Use test or screenshots'; exit 2 ;;
esac
swiftc -swift-version 5 -D LINELENS_TOOLS -module-cache-path "${TMPDIR:-/tmp}/LineLensSwiftCache" \
    App.swift Engine.swift Service.swift Follow.swift Study.swift Pronunciation.swift Notebook.swift NotebookView.swift MaiMemo.swift Settings.swift "$source" -o "$folder/tool"
"$folder/tool"
