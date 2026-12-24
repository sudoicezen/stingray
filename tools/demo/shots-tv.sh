#!/bin/bash
# Takes the TV screenshots from a Roku running Stingray, signed in (as Alex) to the demo server, on Home with the
# Estuary layout and the menu highlighted. Needs: the Roku in developer mode, its password in ~/.roku-dev-password,
# Control by mobile apps set to Permissive, and python3 with Pillow.
#   ROKU=192.168.1.50 DEMO=192.168.1.20 tools/demo/shots-tv.sh OUT_DIR
# The steps press remote buttons by count; if Stingray's menu changes, check the counts below. Each step saves a
# screenshot, so a wrong one is easy to spot and re-take.
set -euo pipefail
: "${ROKU:?set ROKU to the Roku's address}"; : "${DEMO:?set DEMO to the demo server's address}"
OUT="${1:-shots}"; mkdir -p "$OUT"
PW="$(cat ~/.roku-dev-password)"
key() { for k in "$@"; do curl -s -m5 -d '' "http://$ROKU:8060/keypress/$k" >/dev/null; sleep 0.4; done; }
wait_s() { sleep "$1"; }
shot() {
  # The Roku's developer screenshot (the dev app only; video isn't captured)
  local path
  path=$(curl -s -m20 --digest -u "rokudev:$PW" -F mysubmit=Screenshot -F passwd= -F archive= "http://$ROKU/plugin_inspect" | grep -oE 'pkgs/dev\.(jpg|png)' | head -1)
  curl -s -m20 --digest -u "rokudev:$PW" -o "$OUT/$1.jpg" "http://$ROKU/$path"
  python3 -c "from PIL import Image; Image.open('$OUT/$1.jpg').convert('RGB').save('$OUT/$1.png')" && rm "$OUT/$1.jpg"
  echo "  $1"
}
frame() {
  # A frame of a made-up channel, to put behind screens over video (needs ffmpeg here)
  command -v ffmpeg >/dev/null || return 1
  timeout 20 ffmpeg -v error -i "http://$DEMO:8098/live/$1.ts" -ss 3 -frames:v 1 -vf scale=1280:720 -y "$2"
}
HERE="$(cd "$(dirname "$0")" && pwd)"

echo "Home"
key Right Right; wait_s 4; shot tv-01-home
key Down Down Down; wait_s 3; shot tv-02-next-up
key Back Back; wait_s 2
echo "Movies and a film"
key Down Down; wait_s 4; shot tv-04-movies
key Right Select; wait_s 6; shot tv-05-film-details
key Back; wait_s 2; key Back; wait_s 1
echo "Shows"
key Down; wait_s 4; shot tv-06-shows
key Up Up Up; wait_s 4; shot tv-07-live-tv
echo "Guide and a channel"
key Select; wait_s 14; shot tv-08-guide
key Down Select; wait_s 2; key Select; wait_s 30
key Select; wait_s 2; shot tv-09-playback-controls
if frame 2 "$OUT/_frame.png"; then python3 "$HERE/composite.py" "$OUT/tv-09-playback-controls.png" "$OUT/_frame.png" "$OUT/tv-09-playback-controls.png" scrim; rm -f "$OUT/_frame.png"; fi
key Back; wait_s 2; key Back; wait_s 2; key Back; wait_s 2
echo "Done. Layouts and themes: switch them in Settings > Stingray and run shot by hand, or add steps here."
