# Demo server and screenshots

Tools to re-take Stingray's screenshots (the `screenshots` branch and the README) without anyone's own library.

## 1. The demo server

A throwaway Jellyfin with free Blender films, made-up shows, made-up live TV channels with a guide, two made-up
users (Alex, with some viewing history, and Sam) and Stingray Server from the catalogue. Runs with Podman, no root.

```sh
sudo apt install podman python3-pil      # once
tools/demo/setup-demo.sh 192.168.1.20    # this machine's address, which the Roku must be able to reach
```

It uses ports 8097 (Jellyfin) and 8098 (the made-up TV), and keeps everything in `~/stingray-demo` (about 2 GB).
The admin is `demo`, with the password in `~/stingray-demo/admin-password`. Remove it all with
`podman rm -f stingray-demo stingray-demo-tv && rm -rf ~/stingray-demo`.

## 2. TV screenshots

Sign a Roku's Stingray in to `http://DEMO:8097` as **Alex** (no password), leave it on Home with the menu
highlighted, then:

```sh
ROKU=192.168.1.50 DEMO=192.168.1.20 tools/demo/shots-tv.sh shots
```

A Roku's screenshots don't include video; for the playback controls the script puts a frame of the channel
behind them (needs `ffmpeg`). The steps press buttons by count: check the pictures, and adjust the counts if
Stingray's menu changed. Layouts and themes: switch them in Settings > Stingray and take more.

## 3. Settings page, status page and phone remote

```sh
docker run --rm --network host -e J=http://192.168.1.20:8097 -e DP="$(cat ~/stingray-demo/admin-password)" \
  -v "$PWD/tools/demo/browser:/w" -w /w mcr.microsoft.com/playwright:v1.49.1-noble \
  sh -c "npm i -s playwright@1.49.1 >/dev/null 2>&1; node shots.js"
cp tools/demo/browser/out/*.png shots/
```

The TVs, people and channels on the plugin's pages come from `browser/sample.js` (made up).

## 4. Publish

```sh
tools/demo/publish-gallery.sh shots
```

Turns the PNGs into JPEGs and replaces the `screenshots` branch, with `gallery.md` as its page.

Before publishing screenshots of a real server, look at each one for names, addresses, photos and anything else
personal.
