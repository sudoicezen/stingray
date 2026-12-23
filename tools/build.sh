#!/bin/bash
# Builds the Stingray Roku app into out/stingray.zip (node 22 in a Docker container).
set -euo pipefail
cd "$(dirname "$0")/.."
docker run --rm -u "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD":/w -w /w node:22 sh -c \
  '[ -d node_modules ] || npm ci --ignore-scripts --no-audit --no-fund >/dev/null; npm run build 2>&1 | grep -E "error|Creating package at .* finished" || true'
cp "$(ls out/*.zip | grep -v -e stingray.zip -e ImmichSync.zip | head -1)" out/stingray.zip && ls -la out/stingray.zip
