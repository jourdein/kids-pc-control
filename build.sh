#!/bin/bash
# Builds the Windows programs into publish/service and publish/cover.
set -euo pipefail
cd "$(dirname "$0")"
command -v dotnet >/dev/null || export PATH="/usr/local/share/dotnet:$PATH"

rm -rf publish/service publish/cover
dotnet publish src/KidsPc.Service/KidsPc.Service.csproj -c Release -r win-x64 --self-contained -o publish/service
dotnet publish src/KidsPc.Cover/KidsPc.Cover.csproj -c Release -r win-x64 --self-contained -o publish/cover

ls -l publish/service/KidsPc.Service.exe publish/cover/KidsPc.Cover.exe
