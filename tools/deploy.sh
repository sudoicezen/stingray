#!/bin/bash
# Installs out/stingray.zip on a Roku in developer mode (sideloading).
# Usage: ROKU=<roku ip> tools/deploy.sh   (developer password read from ~/.roku-dev-password)
set -euo pipefail
: "${ROKU:?Set ROKU to the IP address of the Roku}"
curl -s -m120 --digest -u "rokudev:$(cat ~/.roku-dev-password)" -F mysubmit=Install \
  -F "archive=@$(dirname "$0")/../out/stingray.zip" "http://$ROKU/plugin_install" | grep -oE "Install Success|Identical to previous version|<font color=\"red\">[^<]*" | tail -1
