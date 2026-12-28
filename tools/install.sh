#!/usr/bin/env bash
# Installs Stingray on a Roku in developer mode, from a Mac or Linux computer on the same network.
#
#   curl -fsSL https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.sh | bash
#
# It finds the Rokus on your network (or use --roku), asks for the Roku's developer password (it isn't saved
# anywhere), downloads Stingray and installs it, just as the Roku's own developer web page would.
#
# Options (after "bash -s --" when piping):
#   --from URL    get Stingray from a Jellyfin server with Stingray Server (its Get Stingray page), so Stingray
#                 opens on that server the first time. Without it: the newest release on GitHub.
#   --roku IP     the Roku's address (Roku: Settings > Network > About); skips the search
#   --zip FILE    install this stingray.zip instead of downloading one
#   --list        just list the Rokus found on your network
# Unattended: STINGRAY_ROKU_PASSWORD=... in the environment instead of typing the password.
#
# Developer mode: on the Roku remote press Home 3 times, Up 2 times, then Right Left Right Left Right, and choose
# "Enable installer and restart". The password you choose there is the one this script asks for.
set -euo pipefail

RELEASES="https://api.github.com/repos/sudoicezen/stingray/releases?per_page=10"
from="" roku="" zip="" list_only=""
while [ $# -gt 0 ]; do
  case "$1" in
    --from) from="${2:-}"; shift 2 ;;
    --roku) roku="${2:-}"; shift 2 ;;
    --zip) zip="${2:-}"; shift 2 ;;
    --list) list_only=1; shift ;;
    -h|--help) echo "Options: --from URL, --roku IP, --zip FILE, --list (see the top of tools/install.sh)"; exit 0 ;;
    *) echo "Unknown option: $1 (try --help)" >&2; exit 2 ;;
  esac
done

say() { printf '%s\n' "$*"; }
fail() { printf 'Stingray install: %s\n' "$*" >&2; exit 1; }
command -v curl >/dev/null || fail "curl is needed."
# Questions come from the keyboard even when this script arrives through a pipe
tty=/dev/tty
ask_ok() { [ -r "$tty" ] && { : < "$tty"; } 2>/dev/null; }

tag() { sed -n "s:.*<$1>\(.*\)</$1>.*:\1:p" | head -1; }

# This computer's address, to search its network (a /24)
local_ip() {
  local ip=""
  if command -v ip >/dev/null; then
    ip=$(ip -4 route get 1.1.1.1 2>/dev/null | sed -n 's/.* src \([0-9.]*\).*/\1/p' | head -1)
  fi
  if [ -z "$ip" ] && command -v ipconfig >/dev/null; then
    for nic in en0 en1 en2 en3; do ip=$(ipconfig getifaddr "$nic" 2>/dev/null || true); [ -n "$ip" ] && break; done
  fi
  if [ -z "$ip" ] && command -v ifconfig >/dev/null; then
    ip=$(ifconfig 2>/dev/null | sed -n 's/.*inet \(addr:\)\{0,1\}\([0-9.]*\).*/\2/p' | grep -v '^127\.' | head -1)
  fi
  printf '%s' "$ip"
}

find_rokus() {
  local me net
  me=$(local_ip)
  [ -n "$me" ] || return 0
  net=${me%.*}
  say "Looking for Rokus on $net.0/24 (a few seconds)..." >&2
  seq 1 254 | xargs -P 64 -I{} sh -c '
    info=$(curl -s -m 2 "http://'"$net"'.{}:8060/query/device-info" 2>/dev/null) || exit 0
    case "$info" in *"<device-info>"*) ;; *) exit 0 ;; esac
    name=$(printf "%s" "$info" | sed -n "s:.*<user-device-name>\(.*\)</user-device-name>.*:\1:p" | head -1)
    model=$(printf "%s" "$info" | sed -n "s:.*<model-name>\(.*\)</model-name>.*:\1:p" | head -1)
    printf "%s\t%s\n" "'"$net"'.{}" "${name:-$model}"
  ' | sort -t. -k4 -n
}

if [ -n "$list_only" ]; then
  find_rokus | while IFS=$'\t' read -r addr name; do say "  $name  ($addr)"; done
  exit 0
fi

if [ -z "$roku" ]; then
  ask_ok || fail "run it in a terminal (it asks which Roku), or give --roku."
  list=$(find_rokus || true)
  if [ -z "$list" ]; then
    say "No Roku answered. Type its address (Roku: Settings > Network > About), or Ctrl+C to stop."
    printf 'Roku address: ' ; read -r roku < "$tty"
  else
    i=0
    while IFS=$'\t' read -r addr name; do i=$((i+1)); say "  $i) $name  ($addr)"; done <<< "$list"
    printf 'Which Roku? [1-%s, or type an address]: ' "$i"; read -r pick < "$tty"
    if [[ "$pick" =~ ^[0-9]+$ ]] && [ "$pick" -ge 1 ] && [ "$pick" -le "$i" ]; then
      roku=$(printf '%s\n' "$list" | sed -n "${pick}p" | cut -f1)
    else
      roku="$pick"
    fi
  fi
fi
roku=${roku#http://}; roku=${roku%%/*}
[ -n "$roku" ] || fail "no Roku chosen."

info=$(curl -s -m 5 "http://$roku:8060/query/device-info" || true)
[ -n "$info" ] || fail "$roku doesn't answer as a Roku (port 8060). Check the address, and that the Roku is on."
if [ "$(printf '%s' "$info" | tag developer-enabled)" = "false" ]; then
  fail "developer mode is off on $roku. On its remote: Home 3 times, Up 2 times, Right Left Right Left Right, then Enable installer and restart."
fi
say "Roku: $(printf '%s' "$info" | tag user-device-name) $(printf '%s' "$info" | tag model-name) at $roku"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
if [ -n "$zip" ]; then
  [ -f "$zip" ] || fail "no file $zip"
  cp "$zip" "$work/stingray.zip"
else
  if [ -n "$from" ]; then
    url="${from%/}/Stingray/Get/stingray.zip"
    say "Downloading Stingray from $from ..."
  else
    # The newest release with a stingray.zip (releases are marked pre-release, so not GitHub's "latest")
    url=$(curl -fsSL -m 30 -H "Accept: application/vnd.github+json" "$RELEASES" | grep -o '"browser_download_url": *"[^"]*/stingray\.zip"' | head -1 | sed 's/.*"\(https[^"]*\)"/\1/') || true
    [ -n "$url" ] || fail "couldn't find Stingray's newest release on GitHub."
    say "Downloading the newest Stingray from GitHub ($(printf '%s' "$url" | sed 's:.*/download/\([^/]*\)/.*:\1:')) ..."
  fi
  curl -fsSL -m 300 -o "$work/stingray.zip" "$url" || fail "couldn't download $url"
fi
[ "$(head -c 2 "$work/stingray.zip")" = "PK" ] || fail "the download isn't a zip (is the address right, and the server's Get Stingray page switched on?)"

for attempt in 1 2 3; do
  if [ -n "${STINGRAY_ROKU_PASSWORD:-}" ]; then
    password="$STINGRAY_ROKU_PASSWORD"; unset STINGRAY_ROKU_PASSWORD
  else
    ask_ok || fail "run it in a terminal (it asks for the developer password), or set STINGRAY_ROKU_PASSWORD."
    printf 'Developer password for %s (user rokudev; not saved): ' "$roku"
    read -rs password < "$tty"; echo
  fi
  out=$(curl -s -m 300 -w '\n%{http_code}' --digest -u "rokudev:$password" \
    -F "mysubmit=Install" -F "archive=@$work/stingray.zip" "http://$roku/plugin_install" || true)
  unset password
  code=${out##*$'\n'}
  if [ "$code" = "401" ]; then say "That password isn't right."; continue; fi
  case "$out" in
    *"Install Success"*) say "Installed. Stingray is opening on the TV."; exit 0 ;;
    *"Identical to previous version"*) say "That Roku already has this Stingray."; exit 0 ;;
  esac
  reason=$(printf '%s' "$out" | sed -n 's:.*<font color="red">\([^<]*\).*:\1:p' | head -1)
  fail "the Roku didn't install it (HTTP $code${reason:+: $reason})."
done
fail "wrong password three times. It's the one chosen when developer mode was turned on (not your Roku account's)."
