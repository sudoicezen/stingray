# Stingray

A free, open-source Roku app for [Jellyfin](https://jellyfin.org) that looks and works more like
[Kodi](https://kodi.tv). Stingray is a fork of the official
[Jellyfin Roku app](https://github.com/jellyfin/jellyfin-roku) (version 3.2.6).

![Stingray's home screen in the Bingie layout](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-11-layout-bingie.jpg)

## What it adds

- **Kodi-style home screen** in six layouts after popular Kodi skins: Estuary (menu down the left),
  Estuary Right, Embuary (slim menu with a spotlight), Arctic (menu bar across the top), Aeon Nox (menu band
  over full-screen fanart) and Bingie (Netflix-style spotlight). The rows follow the highlighted menu entry.
- **Thirteen colour themes**: Estuary, Ocean, Ember, Forest, Midnight (pure black), Nord, Twilight, Sakura,
  Titan Gold, Crimson, High Contrast, Jellyfin Classic, or Custom with your own highlight colour. You can also
  set how strongly artwork shows behind the menus, and turn the clock off.
- **Kodi-style screens**: a List view for libraries, an Info-style details screen, fanart behind shows and seasons.
- **Keep watching while you browse**: Back sends the video behind the menus, where it keeps playing;
  Replay (or "Now Playing" in the menu) brings it back. Pause + Back stops it.
- **Live TV like a cable box**: Up while watching a channel opens the guide over the lower part of the
  screen while the channel keeps playing above it; Left/Right change channel, with a channel banner.
- **Multiview**: two to four live channels at once, side by side, picture in picture or a grid. Rokus can
  only play one video at a time, so the server combines the channels, which needs the Stingray Server plugin.
  With it, pick a channel to watch full screen and come back without re-tuning, pause and rewind, and record.
- **Watch Together**: Jellyfin SyncPlay, in sync with the web app, phones and other TVs.
- **Requests** (with Stingray Server and Seerr): browse trending and upcoming titles, request films or chosen seasons, follow your requests, and approve or decline them if Seerr lets you.
- **Cable-box Live TV extras**: last channel, sleep timer, record from the banner, favourites-only stepping.
- **What should I watch?** random picks, a **screensaver** (artwork or Immich photos), **theme music**,
  **community themes**, a **menu editor**, and **profiles with PINs**.
- **Immich photos and videos**: a Photos section that browses Immich albums shared by link, with a
  full-screen viewer and slideshow. Album links are added once in the server plugin and show up for everyone;
  they can also be added in the app.
- Fixes, including opening photos from a library grid (upstream issue #1164).

All of it is set under **Settings > Stingray**. The [user guide](docs/USER-GUIDE.md) lists every button.

## Screenshots

A real Roku TV on a real Jellyfin server; the plugin's pages are from a demo server with made-up TVs and people.

![Home, in the Estuary layout: Continue Watching and On Now](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-01-home.jpg)

![The TV guide](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-08-guide.jpg)

![Multiview: four channels at once, combined on the server](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-10-multiview.jpg)

![The Aeon Nox layout](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-12-layout-aeon-nox.jpg)

![Stingray Server's TVs tab: your Rokus, Install, scan the whole network, updates](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/server-01-tvs-tab.jpg)

More: **[every screen, large, in the gallery](https://github.com/sudoicezen/stingray/tree/screenshots#stingray-screenshots)**.

## Stingray Server (optional plugin)

`server/` holds a Jellyfin 12.4 plugin, "Stingray Server" (formerly "Immich Sync"). Stingray works without
it; with it, Stingray gets:

- **Immich albums for everyone**: an administrator adds Immich album share links once.
- **Multiview**: the server combines two to four live channels. It keeps every channel open with a rolling
  buffer (30 minutes by default), so you can watch one channel full screen and go back to the grid without
  re-tuning, pause and rewind, and record a channel from the start of its buffer.
- **Shared Live TV**: a channel is tuned once and shared by every Stingray TV; others join it at once,
  without buffering. Channels stay open for a while after you leave them, so going back is instant, and
  Left/Right go through your open channels first. Optionally reads your TV service's stream limits from
  Dispatcharr, so idle channels make way when another TV needs a stream.
- Optionally, a Jellyfin photo library of the Immich albums, for other Jellyfin apps.

Recordings go to Jellyfin's own recording folder (Dashboard > Live TV > DVR). The user Jellyfin runs as must
be able to write to that folder; Stingray Server doesn't change how Jellyfin is set up.

Install it from Jellyfin's plugin catalogue by adding the repository `https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json` (Dashboard > Plugins >
Repositories), or from the Releases page (see [docs/INSTALL.md](docs/INSTALL.md)), or build and test it with
`server/build.sh` (needs Docker).

## Installing

The easiest way: download `stingray.zip` from the
[Releases page](https://github.com/sudoicezen/stingray/releases) and follow
[docs/INSTALL.md](docs/INSTALL.md), which needs only a web browser.

## Building and installing with the scripts

Stingray is installed by sideloading, which needs a Roku in
[developer mode](https://developer.roku.com/docs/developer-program/getting-started/developer-setup.md).

```
tools/build.sh                       # builds out/stingray.zip (Docker, node 22)
echo -n 'roku-dev-password' > ~/.roku-dev-password
ROKU=<roku ip> tools/deploy.sh       # installs it next to the official Jellyfin app
```

## Documentation

- [docs/USER-GUIDE.md](docs/USER-GUIDE.md): the remote controls and every feature.
- [docs/INSTALL.md](docs/INSTALL.md): installing by hand with a web browser.
- [CHANGELOG.md](CHANGELOG.md): what changed in each version.
- [docs/UPSTREAM.md](docs/UPSTREAM.md): pulling in changes from the Jellyfin Roku app.
- [themes/README.md](themes/README.md): making a theme for Get More Themes.
- `docs/stingray/`: the research, design decisions and lessons learned while building Stingray.

## Licence

The app is GPL-2.0, like the Jellyfin Roku app it is based on (see `LICENSE`). The server plugin in
`server/` is GPL-3.0, like Jellyfin's plugin template it started from (see `server/LICENSE`). Stingray is not made or endorsed
by the Jellyfin project or Kodi.
