#!/bin/sh
# Builds WinMonitor.exe on Linux (single file, self-contained) into ./publish, then zips it.
# Usage: ./build.sh [zip name]
set -e
cd "$(dirname "$0")"
DOTNET=${DOTNET:-/opt/dotnet/dotnet}
rm -rf publish
"$DOTNET" publish WinMonitor.csproj -c Release -r win-x64 -p:Platform=x64 -o publish -nologo -v:q
NAME=${1:-WinMonitor-portable-x64.zip}
rm -f "$NAME"
(cd publish && zip -q -9 "../$NAME" WinMonitor.exe)
ls -la publish/WinMonitor.exe "$NAME"
