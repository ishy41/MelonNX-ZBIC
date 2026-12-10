#!/usr/bin/env bash
set -euo pipefail

app=$1
output=$2
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
name=MeloNX-ZBIC
dylib=Ryujinx.Headless.SDL2.dylib
published="$root/src/Ryujinx.Headless.SDL2/bin/Release/net8.0/ios-arm64/publish/$dylib"
embedded="$app/Frameworks/$dylib"

if ! cmp -s "$published" "$embedded"; then
    echo "The embedded Ryujinx dylib does not match the Native AOT publish output" >&2
    exit 1
fi

test "$(plutil -extract CFBundleIdentifier raw "$app/Info.plist")" = 'com.ishy41.MeloNX-ZBIC'
test "$(plutil -extract CFBundleDisplayName raw "$app/Info.plist")" = 'MeloNX ZBIC'
test ! -e "$app/embedded.mobileprovision"
if ! test -s "$app/Assets.car"; then
    echo "The iOS asset catalog was not built" >&2
    exit 1
fi
xcrun lipo "$app/MeloNX" -verify_arch arm64
xcrun lipo "$embedded" -verify_arch arm64
xcrun vtool -show-build "$embedded" | grep -E 'platform[[:space:]]+IOS$'
xcrun otool -L "$app/MeloNX" | grep -F "@rpath/$dylib"
shasum -a 256 "$embedded"

mkdir -p "$output"
staging=$(mktemp -d "$output/payload.XXXXXX")
trap 'rm -rf "$staging"' EXIT
bundle="$staging/Payload/MeloNX.app"
mkdir -p "$staging/Payload"
ditto "$app" "$bundle"

cp "$root/LICENSE.txt" "$bundle/MeloNX-LICENSE.txt"
cp "$root/distribution/native/zbic/README.md" "$bundle/ZBIC-NOTICES.md"
cp "$root/distribution/native/zbic/"LICENSE.* "$bundle/"
if revision=$(git -C "$root" rev-parse HEAD); then
    printf 'https://github.com/ishy41/MelonNX-ZBIC/tree/%s\n' "$revision" > "$bundle/MeloNX-Source.txt"
fi

ditto "$root/src/MeloNX/MeloNX/MeloNX.entitlements" "$output/$name-signing-entitlements.plist"
/usr/libexec/PlistBuddy -c 'Print :com.apple.developer.kernel.increased-memory-limit' "$output/$name-signing-entitlements.plist"
/usr/libexec/PlistBuddy -c 'Print :com.apple.developer.wifi-aware' "$output/$name-signing-entitlements.plist"
(cd "$staging" && zip -qry "$name-unsigned.ipa" Payload)
mv -f "$staging/$name-unsigned.ipa" "$output/$name-unsigned.ipa"
unzip -tq "$output/$name-unsigned.ipa"
du -sh "$output/$name-unsigned.ipa"
