#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../.."
if ! dotnet=$(command -v dotnet || bash distribution/ios/get_dotnet.sh); then
    echo "error: .NET 8 SDK not found. See Compile.md for the build requirements." >&2
    exit 1
fi

"$dotnet" publish src/Ryujinx.Headless.SDL2 -c Release -r ios-arm64 --self-contained true \
    -p:ExtraDefineConstants=DISABLE_UPDATER -p:BuildZbicHost=false
