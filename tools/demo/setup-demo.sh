#!/bin/bash
# Sets up the Stingray demo server on this machine with Podman (no root needed): a throwaway Jellyfin with free
# Blender films, made-up shows and made-up live TV, and Stingray Server from the catalogue.
#   tools/demo/setup-demo.sh PUBLIC_IP          (PUBLIC_IP: this machine's address, reachable by the Roku)
# Ports: 8097 (Jellyfin), 8098 (made-up TV). Data in ~/stingray-demo. Remove with: podman rm -f stingray-demo stingray-demo-tv
set -euo pipefail
IP="${1:?usage: setup-demo.sh THIS_MACHINE_IP}"
HERE="$(cd "$(dirname "$0")" && pwd)"
D=~/stingray-demo
mkdir -p $D/{config,cache,media/movies,media/shows,tv/logos,work}

echo "== Free Blender films (about 1.4 GB)"
get() { [ -s "$2" ] || { mkdir -p "$(dirname "$2")"; curl -sL -o "$2.part" "$1" && mv "$2.part" "$2"; }; }
unzip_one() { python3 -c "import zipfile,sys;z=zipfile.ZipFile(sys.argv[1]);n=[x for x in z.namelist() if x.endswith(sys.argv[2])][0];open(sys.argv[3],'wb').write(z.read(n))" "$@"; }
M=$D/media/movies
[ -s "$M/Big Buck Bunny (2008)/Big Buck Bunny (2008).mov" ] || { get https://download.blender.org/peach/bigbuckbunny_movies/big_buck_bunny_480p_h264.mov.zip /tmp/bbb.zip; mkdir -p "$M/Big Buck Bunny (2008)"; unzip_one /tmp/bbb.zip .mov "$M/Big Buck Bunny (2008)/Big Buck Bunny (2008).mov"; rm -f /tmp/bbb.zip; }
[ -s "$M/Sintel (2010)/Sintel (2010).mkv" ] || { get https://download.blender.org/durian/movies/Sintel.2010.720p.mkv.zip /tmp/sintel.zip; mkdir -p "$M/Sintel (2010)"; unzip_one /tmp/sintel.zip .mkv "$M/Sintel (2010)/Sintel (2010).mkv"; rm -f /tmp/sintel.zip; }
get https://download.blender.org/demo/movies/ToS/tears_of_steel_720p.mov "$M/Tears of Steel (2012)/Tears of Steel (2012).mov"
get https://download.blender.org/ED/elephantsdream-720-h264-st-aac.mov "$M/Elephants Dream (2006)/Elephants Dream (2006).mov"

echo "== Made-up shows, artwork and channel logos"
cd $D/work && python3 "$HERE/art.py" && python3 "$HERE/shows.py" && cp "$HERE/make_episodes.sh" .
podman run --rm --entrypoint /bin/sh -v $D/work:/work:Z docker.io/jellyfin/jellyfin:latest /work/make_episodes.sh
cp -r $D/work/shows/* $D/media/shows/ && cp $D/work/logos/*.png $D/tv/logos/

echo "== Made-up live TV (port 8098) and Jellyfin (port 8097)"
cp "$HERE/tv/Containerfile" "$HERE/tv/server.py" $D/tv/
podman build -q -t stingray-demo-tv $D/tv >/dev/null
podman rm -f stingray-demo-tv stingray-demo >/dev/null 2>&1 || true
podman run -d --name stingray-demo-tv -e PUBLIC="$IP:8098" -p 8098:8098 -v $D/tv/logos:/logos:Z,ro -v $D/media:/media:Z,ro localhost/stingray-demo-tv >/dev/null
podman run -d --name stingray-demo -p 8097:8096 -v $D/config:/config:Z -v $D/cache:/cache:Z -v $D/media:/media:Z,ro docker.io/jellyfin/jellyfin:latest >/dev/null
for i in $(seq 1 40); do sleep 3; curl -s -m3 http://localhost:8097/health | grep -q Healthy && break; done

echo "== First-run setup, libraries, live TV, users, Stingray Server"
python3 "$HERE/configure.py" "http://localhost:8097" "$IP"
podman restart -t 20 stingray-demo >/dev/null
for i in $(seq 1 40); do sleep 3; curl -s -m3 http://localhost:8097/health | grep -q Healthy && break; done
python3 "$HERE/configure.py" "http://localhost:8097" "$IP" --after-restart
echo "Done: http://$IP:8097 (admin 'demo', password in $D/admin-password). Sign a Roku in as Alex (no password)."
