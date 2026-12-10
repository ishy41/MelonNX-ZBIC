#!/usr/bin/env bash
set -euo pipefail

mode=$1
mkdir -p "$(dirname "$2")"
output="$(cd "$(dirname "$2")" && pwd)/$(basename "$2")"
sources=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
temp=$(mktemp -d "$(dirname "$output")/zbic.XXXXXX")
trap 'rm -rf "$temp"' EXIT

# Upstream Zstandard 1.6.0. Verify the archive before extracting or running
# the upstream tool that generates the standalone decompressor.
revision=916e8e70b33317d469a41ee837e47317807815c8
archive_hash=c6fef18ad5398c2d09fdacc58955ba5e8a088494b876aad9d8bb4d7258ead641
curl --proto '=https' --retry 3 -fsSL "https://codeload.github.com/facebook/zstd/tar.gz/$revision" -o "$temp/zstd.tar.gz"
echo "$archive_hash  $temp/zstd.tar.gz" | shasum -a 256 -c -
tar xzf "$temp/zstd.tar.gz" --strip-components=1 -C "$temp"
decoder="$temp/build/single_file_libs"
(cd "$decoder" && ./create_single_file_decoder.sh && patch -sf < "$sources/zstd-zbic.patch")

flags=(-std=c11 -O2 -DNDEBUG -fPIC -fvisibility=hidden -I "$decoder" -I "$sources")
case "$mode" in
    ios-arm64)
        xcrun --sdk iphoneos clang "${flags[@]}" -arch arm64 -miphoneos-version-min=15.0 \
            -c "$sources/zbic.c" -o "$temp/zbic.o"
        xcrun --sdk iphoneos ar rcs "$temp/library" "$temp/zbic.o"
        ;;
    macos)
        "${CC:-cc}" "${flags[@]}" -dynamiclib "$sources/zbic.c" -o "$temp/library"
        ;;
    linux)
        "${CC:-cc}" "${flags[@]}" -shared "$sources/zbic.c" -o "$temp/library"
        ;;
    *)
        echo "Unsupported ZBIC build target: $mode" >&2
        exit 1
        ;;
esac
mv -f "$temp/library" "$output"
