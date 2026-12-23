#!/bin/bash
# Run from the project root. Pin both the SDK and the archive digest.
set -euo pipefail
version=2.11.1
sha=d1ab0b72bb04127d1bc3c530a65521a69399149c772d18937e4b5a18a73ade98
sdk="$PWD/.build/sparkle-$version"
if [[ ! -f "$sdk/.verified-$sha" ]]; then
    mkdir -p .build
    tmp=$(mktemp -d .build/sparkle.XXXXXXXX)
    trap 'rm -rf "$tmp"' EXIT
    curl --fail --location --silent --show-error --retry 3 --proto '=https' \
        "https://github.com/sparkle-project/Sparkle/releases/download/$version/Sparkle-$version.tar.xz" -o "$tmp/sdk.tar.xz"
    echo "$sha  $tmp/sdk.tar.xz" | shasum -a 256 -c - >&2
    mkdir "$tmp/sdk"
    tar -xf "$tmp/sdk.tar.xz" -C "$tmp/sdk"
    ditto "$tmp/sdk" "$sdk"
    touch "$sdk/.verified-$sha"
fi
echo "$sdk"
