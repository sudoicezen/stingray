#!/usr/bin/env bash
# Builds and tests with the .NET 10 SDK container. Output: artifacts/ImmichSync/
set -euo pipefail
cd "$(dirname "$0")"
docker run --rm -u "$(id -u):$(id -g)" -e HOME=/tmp -e DOTNET_CLI_HOME=/tmp -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -v "$PWD:/work" -e NUGET_PACKAGES=/work/.dev/nuget -w /work \
  mcr.microsoft.com/dotnet/sdk:10.0 bash -c '
    TMPDIR=/work/.dev/qrtmp dotnet test tests/Jellyfin.Plugin.ImmichSync.Tests &&
    dotnet build -c Release src/Jellyfin.Plugin.ImmichSync -o /tmp/out &&
    mkdir -p artifacts/ImmichSync && rm -f artifacts/ImmichSync/meta.json && cp /tmp/out/Jellyfin.Plugin.ImmichSync.dll artifacts/ImmichSync/'
ls -l artifacts/ImmichSync
