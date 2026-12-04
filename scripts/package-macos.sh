#!/usr/bin/env bash
# Builds the macOS Apple-silicon disk image.
#
# Usage: package-macos.sh <version> <binary> <output-dir>

set -euo pipefail

if [[ $# -ne 3 ]]; then
    echo "usage: $0 <version> <binary> <output-dir>" >&2
    exit 2
fi

version=$1
binary=$2
output_dir=$3

if [[ "$(uname -s)" != "Darwin" ]]; then
    echo "error: the macOS disk image must be built on macOS" >&2
    exit 1
fi

if [[ "$(uname -m)" != "arm64" ]]; then
    echo "error: the macOS disk image must be built on Apple silicon (host is $(uname -m))" >&2
    exit 1
fi

if [[ ! -f "$binary" ]]; then
    echo "error: binary not found: $binary" >&2
    exit 1
fi

script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
repo_root=$(cd -- "$script_dir/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

stage="$work/SimpleXisoDrive"
mkdir -p "$stage" "$output_dir"
install -m 0755 "$binary" "$stage/SimpleXisoDrive"
install -m 0644 "$repo_root/ReadMe.md" "$stage/ReadMe.md"
install -m 0644 "$repo_root/WhatsNew.md" "$stage/WhatsNew.md"
install -m 0644 "$repo_root/LICENSE.txt" "$stage/LICENSE.txt"

hdiutil create \
    -volname "SimpleXisoDrive $version" \
    -srcfolder "$stage" \
    -ov \
    -format UDZO \
    "$output_dir/release_${version}_osx-arm64.dmg"

echo "Created:"
ls -l "$output_dir/release_${version}_osx-arm64.dmg"
