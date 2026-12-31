#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
folder=$(mktemp -d)
trap 'rm -rf "$folder"' EXIT
flags=(-D LINELENS_TOOLS)
case "${1:-test}" in
    test) source=Tests/Checks.swift ;;
    mask) source=scripts/MaskCheck.swift ;;
    model) source=scripts/ModelCheck.swift ;;
    screenshots) source=scripts/Screenshots.swift; flags+=(-D LINELENS_SCREENSHOTS) ;;
    *) echo 'Use test, mask, model or screenshots'; exit 2 ;;
esac
swiftc "${flags[@]}" -swift-version 5 -module-cache-path "${TMPDIR:-/tmp}/LineLensSwiftCache" \
    App.swift FirstRun.swift LocalStudy.swift Engine.swift Service.swift Follow.swift SubtitleMask.swift Study.swift Pronunciation.swift Notebook.swift NotebookView.swift MaiMemo.swift Settings.swift "$source" -o "$folder/tool"
if [[ $# -gt 0 ]]; then shift; fi
"$folder/tool" "$@"
