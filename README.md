# Stingray

**A free, open-source Jellyfin app for Roku that looks and works more like Kodi, with Live TV done properly.**

![Stingray's home screen: the highlighted title in the spotlight, rows below](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-01-home.jpg)

## Why Stingray exists

The official Jellyfin app for Roku works, but it's cluttered, plain to look at, and missing many of the everyday
comforts that Plex and Kodi have had for years. Live TV gets the least attention of all. Stingray is a fork of that
app (version 3.2.6) that fixes all three: a Kodi-style home screen, the small things that make an evening of TV
pleasant, and Live TV that behaves like a cable box. Why I built it: [About the author](#about-the-author).

## Two parts: the Roku app, and an optional server plugin

| | **Stingray** (the Roku app) | **Stingray Server** (the Jellyfin plugin) |
|---|---|---|
| What it is | The app you install on each Roku. It replaces the official Jellyfin app on that TV (you can keep both). | A plugin you add once to your Jellyfin server, from Jellyfin's own plugin catalogue. |
| Do I need it? | Yes: it's the app. | **No.** Stingray works on its own with any Jellyfin 12.4 server. The plugin adds the features that need the server's help: see [what works without it](#what-works-without-the-plugin). |
| Who installs it | Whoever has the TVs. | Whoever runs the Jellyfin server. |
| Licence | GPL-2.0 (like the Jellyfin Roku app) | GPL-3.0 (like Jellyfin's plugin template) |

## Ten reasons to use it

| | What it does | Why it matters |
|---|---|---|
| 🏠 | **A home screen that shows what's worth watching.** The highlighted title fills a spotlight (backdrop, logo, plot, time left), rows below; six layouts after Kodi skins. | You see what something is before you open it. |
| 📺 | **Live TV like a cable box.** The guide opens over the channel, Left/Right change channel, the banner says what's next, Replay goes back to the last channel. | Channel surfing should feel like channel surfing. |
| 🔁 | **Keep watching while you browse.** Back sends the video behind the menus; it keeps playing. | Look something up without stopping. |
| 🧩 | **Up to four channels at once** (Multiview, with the plugin). | Game day. |
| 👪 | **Profiles that remember people.** "Who's watching?" at start-up, a PIN per profile, each person's theme, and (with the plugin) your settings on every TV. | One TV, several people, no arguments. |
| 🎬 | **The comforts other players have.** Skip Intro, Continue Watching you can clean up, per-show audio and subtitles, Find Subtitles, night mode, lower quality when the Wi-Fi struggles. | The small things are what you notice every evening. |
| 🗓️ | **Never miss it.** Search finds programmes in the guide for the week ahead; reminders, keyword alerts and recordings (alerts with the plugin). | Live TV is only useful if you're there for it. |
| 🍿 | **Ask for what you don't have** (Requests through Seerr, with the plugin), and it tells you when it's ready. | No second app, no second sign-in. |
| 🎨 | **Make it yours.** Thirteen colour themes, community themes, menu size, a menu you can reorder. | It's your living room. |
| 🔓 | **Free, open source, no account.** Nothing is sent anywhere but your own server. | Your media, your server, your business. |

## Is it right for you?

| A good fit if… | Probably not the right app if… |
|---|---|
| You run a Jellyfin server (12.4) and watch on a Roku. | You use Plex or Emby, or watch on something other than a Roku. |
| You're willing to put a Roku in **developer mode** once, to install an app from outside the Roku store (a few button presses, explained in [INSTALL.md](docs/INSTALL.md)). | You need an app from the Roku Channel Store. Stingray isn't there, and a Roku in developer mode can hold only **one** sideloaded app at a time. |
| You'd like Live TV to work well (Jellyfin's tuner, IPTV, or Dispatcharr). | You only want the official app's look, unchanged. |
| You can add a plugin to your server, or ask whoever runs it (optional, but it adds a lot). | |

## Stingray, the Roku app

Everything here works with any Jellyfin 12.4 server, plugin or not.

| Area | In plain words |
|---|---|
| 🏠 **Home** | Six layouts (Estuary, Estuary Right, Embuary, Arctic, Aeon Nox, Bingie). A spotlight for the highlighted title; rows that follow the menu; cards with live facts for entries without rows. Menu Size: small, medium or large. |
| 🎨 **Looks** | Thirteen themes (Estuary, Ocean, Ember, Forest, Midnight, Nord, Twilight, Sakura, Titan Gold, Crimson, High Contrast, Jellyfin Classic, Custom), community themes, a menu editor, artwork strength, a clock, a screensaver, theme music. A Kodi-style List view and Info-style details screen. |
| ▶️ **Watching** | Back keeps the video playing behind the menus. Skip Intro and Credits (when the server has the markers). Next-episode countdown and "Are you still watching?". Remove From Continue Watching. Audio and subtitles remembered per show (on this TV). Find Subtitles. Night mode. Lower quality when buffering. |
| 📺 **Live TV** | The guide over the playing channel, channel banner with what's next, last channel, sleep timer, record from the banner, favourites-only stepping, guide filters (sports, films, news, kids), Game Day, a Pay-per-view row, hide channels (on this TV), channel groups by content and region (filter the guide, hide groups per profile), adult channels hidden until Show Adult Channels is on (with the profile's PIN), Start on Live TV, programmes in Search. |
| ⏺️ **Recordings** | Four tabs: Recorded (by show: play, mark watched, delete, delete everything watched), Coming Up (clashes, other airings), Series (what to record, how many to keep, start early, end late) and History (what won't record and why). Record Series records the episodes you don't have, from every airing. |
| 👪 **People** | Switch User, "Who's watching?" at start-up, a PIN per profile, each profile's own theme, My Stats and Recently Watched. |
| 🤝 **Together** | Watch Together (Jellyfin SyncPlay), in step with other TVs, the web app and phones. |
| 🖼️ **Photos** | Immich albums shared by link: a viewer and slideshow. Add album links on the TV. |
| 🧭 **Other apps** | Apps: open Netflix, YouTube and the rest from Stingray. |
| 🎲 **Fun** | "What should I watch?" picks something you haven't seen. |

The [user guide](docs/USER-GUIDE.md) lists every button.

## Stingray Server, the optional plugin

A Jellyfin plugin that gives Stingray what only the server can do: combine channels, share them between TVs, talk
to Seerr and Dispatcharr, remember things for every TV, and look after the Rokus themselves. Install it from the
Jellyfin catalogue (see [Quick start](#quick-start)); its settings are under Dashboard > Plugins > Stingray Server.

### What works without the plugin

| Works on its own | Needs Stingray Server |
|---|---|
| Home, layouts, themes, the spotlight and cards, Menu Size | **Multiview** (two to four channels at once) and its saved line-ups |
| Watching: behind the menus, Skip Intro, countdown, subtitles, night mode, lower quality when buffering | **Shared channels**: a channel tuned once for every TV, joined at once, kept open for a while; **Tuned In** row; Left/Right through open channels |
| Live TV: guide, banner with what's next, last channel, sleep timer, recording, Game Day, guide search, Start on Live TV | **Start Over**, **Bad picture** (switch to another feed), **faster surfing** (next channel opened ahead), taking over a stream when all are in use |
| DVR: coming up, series, cancel, keep last N; Record Series records the episodes you don't have | DVR: space left, recordings that would need more streams than your TV service has, and the **episode guard** (each episode recorded once even when the guide has no episode ids) |
| Hidden channels, per-show audio and subtitles, Stingray settings: **on this TV** | The same **on every TV** you use |
| | **Reminders and keyword alerts** while you watch anything |
| | **Skip adverts in recordings**, when Comskip has marked them (`.edl` files beside the recordings) |
| | **Requests** (Seerr): browse, request, approve, notices, download progress; My List titles you don't have yet |
| Photos from album links you add on the TV | Immich albums an administrator adds **once, for everyone**; **On This Day** |
| Apps: the common apps that are installed (no icons, no TV inputs) | Apps: every app and TV input on this Roku, with icons; **Stingray as the home screen** (instead of Roku's) |
| | **Phone Remote**: search, play and control a TV from your phone |
| | **Send to another TV** (hand-off) |
| Adult channels hidden on every profile until Show Adult Channels is on (when they carry Jellyfin's "Adult" tag) | **Channel tags by tuner** (content and region, for example *Texas locals*, *Adult*): Stingray filters and hides by them; block or allow tags per account in Jellyfin, in every app |
| A notice when the Jellyfin server can't be reached | Notices when recordings space runs low, the TV service stops answering, or Jellyfin will restart |
| Watch Together, "Who's watching?", PINs, My Stats, What should I watch? | |

**For the server owner, the plugin also:**

- shows what every TV is playing, with a **Doctor** that lists what isn't working and how to fix it;
- **installs and updates Stingray on your Rokus** (finds them on the network, optionally overnight), and says when a
  new version is out;
- keeps **crash reports** from TVs (no personal data) in Jellyfin's log;
- **backs up and restores** its own settings;
- encodes with **Jellyfin's own transcoding settings** (your GPU), never its own.

## Stingray Events, for Dispatcharr (optional)

A third, separate piece for anyone using [Dispatcharr](https://github.com/Dispatcharr/Dispatcharr) with an IPTV
provider's pay-per-view or event channels. It reads each channel's name for the event, date and time, gives it a
proper guide entry (Coming up, the event, Ended), and hides empty placeholders and finished events. It works in
Dispatcharr itself, so every client benefits, not only Stingray. Install `StingrayEvents.zip` from the Releases page
through Dispatcharr's Plugins > Import: [dispatcharr/README.md](dispatcharr/README.md).

## Quick start

1. **The plugin (optional, recommended).** In Jellyfin: Dashboard > Plugins > Repositories > add
   `https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json`, then install **Stingray Server**
   from the Catalog and restart Jellyfin. It updates like any other plugin.
2. **The app.** Put the Roku in developer mode (on its remote: Home 3 times, Up 2, Right, Left, Right, Left, Right;
   choose *Enable installer and restart* and a password), then on a computer on the same network run one line:
   - Mac or Linux: `curl -fsSL https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.sh | bash`
   - Windows (PowerShell): `irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1 | iex`

   It finds your Roku, asks for the developer password (not saved) and installs the newest release. Rather read a
   script before running it? Open [install.sh](tools/install.sh) or [install.ps1](tools/install.ps1) first. Or
   upload `stingray.zip` from the [Releases page](https://github.com/sudoicezen/stingray/releases) with a browser:
   [INSTALL.md](docs/INSTALL.md). With the plugin, its TVs tab installs it on your home Rokus, and each server has a
   **Get Stingray page** to send people elsewhere (below).
3. **Sign in.** Pick your server, then sign in or use Quick Connect.
4. **Live TV (optional).** [LIVE-TV-SETUP.md](docs/LIVE-TV-SETUP.md): from an IPTV subscription to local stations
   first, everything else after, groups each person can hide, and recordings that keep each episode once.
5. **On demand (optional).** [ON-DEMAND.md](docs/ON-DEMAND.md): your IPTV service's films and series as
   Jellyfin libraries.

Building it yourself instead: `tools/build.sh` (Docker) makes `out/stingray.zip`; `ROKU=<ip> tools/deploy.sh`
installs it. The plugin: `server/build.sh`. Details in [DEVGUIDE.md](docs/DEVGUIDE.md).

## Safe by design

- **Nothing leaves your network** except what you set up: your Jellyfin server, and through the plugin, the Immich,
  Seerr and Dispatcharr addresses you give it, plus GitHub for the "new version" check (which can be turned off).
  No tracking, no account.
- **The plugin controls your Rokus only on your own network**, through Roku's local control port, and only the ones
  you tick. Never open that port to the internet.
- **The Roku developer password is never needed** unless you want the plugin to install Stingray for you. If you let
  it remember the password, it's encrypted, kept apart from its key, and left out of backups.
- **Crash reports** carry no addresses, tokens or names of what you were watching.
- More: [SECURITY.md](docs/SECURITY.md). Every file the plugin writes: [FILES.md](docs/FILES.md).

## Compatibility

| | Works with | Tried on |
|---|---|---|
| Jellyfin | 12.4 | 12.4.0, in Docker |
| Rokus | Roku OS with developer mode (players and Roku TVs, HD and 4K) | a TCL Roku TV (720p), a Roku Premiere+ (1080p), Roku OS 16.0.4 |
| Live TV | Jellyfin's own tuners and IPTV; Dispatcharr optional | Dispatcharr 0.35 with an IPTV provider |
| Requests | Seerr / Jellyseerr | Seerr 3.5.2 |
| Photos | Immich share links | current Immich |

## Screenshots

From a real Roku TV on a real Jellyfin server; the plugin's pages are from a demo server with made-up TVs and
people.

![Home: the spotlight shows the highlighted episode](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-01-home.jpg)

![Live TV: the channel, what's on now and next, and the counts](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-07-live-tv.jpg)

![The TV guide](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-08-guide.jpg)

![Multiview: four channels at once, combined on the server](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-10-multiview.jpg)

![Settings: each setting's value in the list, its choices on the right](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/tv-14-settings-layouts.jpg)

![Stingray Server's TVs tab: your Rokus, install, find more, updates](https://raw.githubusercontent.com/sudoicezen/stingray/screenshots/server-01-tvs-tab.jpg)

More: **[every screen, large, in the gallery](https://github.com/sudoicezen/stingray/tree/screenshots#stingray-screenshots)**.

## Coming next

A plan, not a promise.

- **A guide to running Comskip** beside Jellyfin's recordings (Stingray Server already reads its markers, so
  adverts can be skipped; running Comskip itself is up to the server owner).
- **A Roku Channel Store listing** is on hold: the name is taken there, and the store's rules may not allow the apps
  launcher.

Already out: see the [changelog](#recent-changes).

## For the technically inclined

- [DEVGUIDE.md](docs/DEVGUIDE.md): building, the code layout, working on it.
- [TESTING.md](docs/TESTING.md): how it's tested, on which TVs, and what isn't tested yet.
- [FILES.md](docs/FILES.md) and [SECURITY.md](docs/SECURITY.md): what the plugin stores, and what it can and can't
  do.
- [docs/stingray/LESSONS.md](docs/stingray/LESSONS.md): mistakes made and what was learned (Roku's quirks, mostly).
- [docs/stingray/](docs/stingray/): research and design decisions.
- [UPSTREAM.md](docs/UPSTREAM.md): taking in fixes from the official Jellyfin Roku app.
- [themes/README.md](themes/README.md): making a theme for Get More Themes.

## About the author

I absolutely hated the default Jellyfin app on Roku. It was cluttered and ugly, and it lacked many of the features
and quality-of-life touches that other major media players, like Plex and Kodi, have. Live TV got almost no love
from its developers. So I set out to build the app I wanted to use every evening: Kodi's looks, the comforts of
Plex, and Live TV that behaves like a cable box.

Stingray was written by Claude, an AI, while I set the direction and tested it on my own TVs and server. Which ideas
were mine, which were Claude's, and what Claude got wrong: [AI transparency](docs/AI-TRANSPARENCY.md).

## Recent changes

### 0.20.88

- Home scrolling is a little smoother (one fewer full-screen layer behind the spotlight).

### 0.20.87

- The home spotlight fetches far less, and only once the highlight rests.

### 0.20.86

- Faster home screen: Continue Watching appears in about 4 seconds instead of 15, and scrolling freezes less.

### 0.20.85

- The guide's programmes load as in 0.20.83 again (the compact feed measured no faster).

### 0.20.84 / Stingray Server 0.47.0

- The guide loads from a compact feed; Line-up sorts copies more carefully; the user guide is up to date.

### 0.20.83 / Stingray Server 0.46.0

- The night plan and its morning summary; a map of how the pieces fit ([docs/stingray/HOW-IT-FITS.md](docs/stingray/HOW-IT-FITS.md)).

### 0.20.82 / Stingray Server 0.45.1

- The control room leaves out Dispatcharr's built-in "custom" playlist.

### 0.20.81 / Stingray Server 0.45.0

- The control room: every part of the TV system at a glance, in Stingray Web (administrators).

### 0.20.80

- The TV guide opens faster and scrolls smoothly while it loads.

### 0.20.79

- The side menu moves one entry per press again, headings and all.

### 0.20.78 / Stingray Server 0.44.0

- Alerts from Dispatcharr's Guide Watchdog and Stream Guard can show on administrators' TVs.

### 0.20.77

- The menu is grouped (Live TV, Library, On Demand) with the occasional extras under More.

### 0.20.76 / Stingray Server 0.43.1

- Local stations keep the guide chosen for them; regional news never takes another city's guide.

### 0.20.75 / Stingray Server 0.43.0

- Regional news channels for each person's area (My Local Channels), and Stingray Line-up sorts copies by quality.

### 0.20.74 / Stingray Server 0.42.2

- Networks and Wishlists find every match on large guides.

### 0.20.73 / Stingray Server 0.42.1

- Wishlists settings have their own heading on the plugin page's Live TV tab.

### 0.20.72 / Stingray Server 0.42.0

- Wishlists: record anything matching a genre or words automatically (the server's owner turns them on).

### 0.20.71 / Stingray Server 0.41.0

- Networks: every show a channel airs in the next two weeks, or every show of a genre across all channels, with
  one-press series recording.

### 0.20.70

- Stingray Line-up 0.3.0: channels move to Schedules Direct's listings when it has them; hand-picked guides stay.

### 0.20.69

- Stingray Line-up 0.2.2: channels added by Apply get their programmes straight away.

### 0.20.68 / Stingray Server 0.40.1

- Channel logos follow their guides (Stingray Line-up 0.2.1), and reach Jellyfin within minutes.

### 0.20.67 / Stingray Server 0.40.0

- Wrong guide? on the TV, and Guide check in Stingray Web: compare a still with each guide's "on now", pick the right one.

### 0.20.66

- New Dispatcharr plugin, Stingray Line-up: a tidy line-up of US networks, with guides, in one press.

### 0.20.65 / Stingray Server 0.39.1

- Jellyfin's automatic "Kids" channel tag no longer shows as a group or hides channels.

### 0.20.64 / Stingray Server 0.39.0

- Jellyfin's guide follows Dispatcharr's line-up within minutes; optional webhook so Dispatcharr says when it refreshed.

### 0.20.63 / Stingray Server 0.38.0

- Channels can be tagged with their line-up group, so the guide's groups follow your line-up.

### 0.20.62

- Event channels with no time in their name no longer show as on all day; more event times are read.

### 0.20.61 / Stingray Server 0.37.11

- Sending to other people's TVs only from home; Stingray for Android TV 0.2.0.

### 0.20.60 / Stingray Server 0.37.10

- Multiview's menu fits on screen; Multiview can be kept to devices at home; Stingray Web can be turned off.

### 0.20.59 / Stingray Server 0.37.9

- Multiview and picture in picture: switching the sound is instant, without reloading the picture.

### 0.20.58 / Stingray Server 0.37.8

- Stingray Web on phones: the menu slides in from a button at the top left.

### 0.20.57 / Stingray Server 0.37.7

- Stingray for Android phones; Watch in the browser keeps you signed in.

### 0.20.56 / Stingray Server 0.37.6

- Invite someone from the TV with a QR code (Wizarr); Stingray Web installs as a phone app.

### 0.20.55 / Stingray Server 0.37.5

- Wizarr: access-ending warnings, invitations from Stingray Web, a Get Stingray wizard step; defaults for new accounts.

### 0.20.54 / Stingray Server 0.37.4

- Play on my TV also reaches the new Stingray for Android TV; Stingray Web never shows an old copy after updates.

### 0.20.53 / Stingray Server 0.37.3

- Install on my Roku: put Stingray on a Roku from a phone or computer on the same Wi-Fi, no file handling.

### 0.20.52 / Stingray Server 0.37.2

- Get the TV app no longer says there's nothing to hand out just after a server restart.

### 0.20.51 / Stingray Server 0.37.1

- Stingray Web is at `<your server>/Stingray/`, and the Get Stingray page is its Get the TV app tab (behind
  sign-in).

### 0.20.50 / Stingray Server 0.37.0

- Stingray Web: the guide, Game Day, teams, recordings, requests and settings in a browser, with Play on my TV.

### 0.20.49

- Guide filters are on/off toggles you can combine.

### 0.20.48

- Guide filter for adult channels (in or out, with the profile's PIN); the Channels view now hides what the guide
  hides.

### 0.20.47 / Stingray Server 0.36.0

- Optional: add On Demand films and episodes to your own library through Radarr and Sonarr, by hand or for waiting
  requests.

### 0.20.46 / Stingray Server 0.35.0

- Guide changes reach Jellyfin within the hour; unused local stations can be removed; your guide shows your own
  area's local stations.

### 0.20.45

- Picture in picture's menu no longer covers the small picture.

### 0.20.44 / Stingray Server 0.34.2

- New local channels' programmes now appear after the next guide refresh.

### 0.20.43 / Stingray Server 0.34.1

- New local channels get their programmes sooner, and multi-network stations are named properly.

### 0.20.42 / Stingray Server 0.34.0

- My Teams can add your teams' home stations to your channels.

### 0.20.41 / Stingray Server 0.33.3

- New local channels get their guide programmes by themselves.

### 0.20.40 / Stingray Server 0.33.2

- Picture in picture from any live channel; Multiview layouts (corners, one big with others small); a filter
  when picking channels; a guide crash fixed.

### 0.20.39 / Stingray Server 0.33.1

- Local stations get the right guide; installing on a TV from the plugin page works first time.

### 0.20.38 / Stingray Server 0.33.0

- My Local Channels: your local stations from your ZIP code, favourites in one press, a Local guide filter, and
  (optionally) the missing ones added to Dispatcharr for you.

### 0.20.37 / Stingray Server 0.32.1

- Fixes to the stream sign-in check (older key forms) and to My Teams (event guide blocks, shared nicknames).

### 0.20.36 / Stingray Server 0.32.0

- My Teams: your teams' games first in Game Day, a My teams guide filter, a notice before each game, and recording
  every game.

### 0.20.35 / Stingray Server 0.31.1

- Security: Jellyfin's video and audio streams now need a sign-in (they could be reached by guessing a file path).

### 0.20.34

- Watch Together starts reliably the first time (also from Watching Now).

### 0.20.33 / Stingray Server 0.31.0

- Watching Now: see what others in the house are watching and join them, on your own or together.

### 0.20.32 / Stingray Server 0.30.4

- On-demand titles are checked before they play: a dead version is skipped, an unavailable title says so at once.

### 0.20.31

- On-demand films and episodes from a TV service now start (they play through Jellyfin).

### 0.20.30

- Stingray Events (Dispatcharr) shows events from a day before they start, and reads more time styles.

### 0.20.29 / Stingray Server 0.30.3

- New-episode notices for the shows you watch; a minute's warning before the sleep timer stops; Quick Connect on
  the Get Stingray page.

### 0.20.28 / Stingray Server 0.30.2

- The household first: streams kept for people at home, and home viewers can take an outside viewer's stream.

### 0.20.27 / Stingray Server 0.30.1

- On demand: Watch Now from Requests, and one title instead of two when you also have your own copy.

### 0.20.26 / Stingray Server 0.30.0

- On-demand films and series from an IPTV service: a [set-up guide](docs/ON-DEMAND.md), kept out of new-arrivals
  rows, a free-stream check before playing, and Doctor checks.

### 0.20.25

- Stingray updating itself from the server now works (0.20.23 and 0.20.24 never offered the update).

### 0.20.24 / Stingray Server 0.29.3

- One-line installers for Mac, Linux and Windows, and a Get Stingray page each server owner can send people.

### 0.20.23 / Stingray Server 0.29.2

- Stingray updates itself from your Jellyfin server, for TVs anywhere; the plugin page's TVs tab is one tidy section.

### 0.20.22 / Stingray Server 0.29.1

- A Live TV set-up checklist on the plugin page that ticks itself off as you go.

### 0.20.21

- A first-start setup: four quick questions (layout, colours, how full Home is, Live TV); Settings > Look > Set Up
  Again.

### 0.20.20 / Stingray Server 0.29.0

- **Restart when it's safe** on the plugin page: Jellyfin restarts once nothing records or plays, so an update never
  cuts a recording in two. Recordings offers to delete incomplete copies of episodes you have whole.

### 0.20.19

- Simpler: Settings has six plain sections (Look, Home, Libraries, Playback, Live TV, Profile & Notices) with the
  technical ones tucked away; the menu has one **Recordings**; while something plays behind the menus, Play opens
  options wherever \* would.

### 0.20.18 / Stingray Server 0.28.3

- Series recordings know an episode you already have under a different show name.

The newest releases; the full history is in [CHANGELOG.md](CHANGELOG.md).

### 0.20.16

- While watching, the guide over the picture has filters too: press Play in it.

### 0.20.15 / Stingray Server 0.28.1

- A step-by-step [Live TV set-up guide](docs/LIVE-TV-SETUP.md), and the Doctor now checks Live TV.

### 0.20.14 / Stingray Server 0.28.0

- Incomplete recordings are marked in DVR; the guide says when you already have an episode and lists its other
  airings to record instead.

### 0.20.13

- The spotlight's buttons (Play, Details, Options...) and the menu cards' Open button and tiles can be reached and
  pressed with the arrows.

### 0.20.12 / Stingray Server 0.27.1

- **A new DVR screen**: Recorded (by show: play, mark watched, delete), Coming Up (by day, clashes, other airings),
  Series (what to record, how many to keep, start early, end late) and History (what won't record and why).
- The episode guard records an episode Jellyfin skipped because only an incomplete copy is in the library.

### 0.20.11 / Stingray Server 0.27.0

- **Each episode recorded once**: Stingray Server's episode guard keeps one airing of each episode of a series
  recording and skips repeats and episodes you already have, even when the guide has no episode ids.
- Cancelling one airing of a series now really cancels it (Jellyfin 12 would record it anyway).

### 0.20.10

- **Record Series records the episodes you don't have**, from every airing on any channel.
- In the guide, Play/Pause opens the options while a channel plays behind it.

### 0.20.9

- The guide's Filter lists your channel groups ("Group: News"), and choosing one applies it.

### 0.20.8 / Stingray Server 0.26.0

- **Channel groups by content and region**: give each tuner's channels tags in Stingray Server (for example *Texas
  locals*, *Sports*, *Adult*). Filter the guide by group (Options > Filter), hide groups per profile (Settings > Live
  TV > Channel Groups), and allow or block tags per account in Jellyfin.

### 0.20.7 / Stingray Server 0.25.0

- **Adult channels**: Stingray Server tags the channels of the tuners you tick "Adult"; Jellyfin's parental control
  then hides them from the accounts you choose, in every app. Stingray hides them on every profile until Settings >
  Live TV > Show Adult Channels is turned on, which asks for the profile's PIN.

### 0.20.6

- A **Pay-per-view** row on Home and Live TV, from the guide that Stingray Events writes: what's live and what
  starts in the next day. Progress bars on On Now and Game Day tiles work again.

### 0.20.5

- New: **Stingray Events**, a Dispatcharr plugin for pay-per-view and live event channels: a real guide for each
  event, and placeholders, finished events and duplicates hidden. [dispatcharr/README.md](dispatcharr/README.md).

### 0.20.4

- After choosing a new theme, the Settings screen takes its colours straight away.

### 0.20.3

- Fixed **Watch Together**: TVs start together, stay in step, and pause and resume together.
- Fixed: a film started from Search went back to the beginning when it reloaded; after the screensaver the remote
  was stuck on Home; Live TV's playback controls ran off the screen.

### 0.20.2

- **Menu Size** (Settings > Stingray): Small, Medium or Large side menu.
- Highlighted cards are no longer cut off at the edges.

### 0.20.0 / Stingray Server 0.24.0

- **My List keeps titles you don't have yet** (Requests); they move in when they arrive.
- The Doctor says why Skip Intro might not show for a TV library.

## Credits

- The episode guard's ideas (how episodes are matched, how much of a programme a recording must hold to count,
  cancelling an airing only once) follow the open-source JellyDVR Episode History plugin by mackandall
  (GPL-2.0). No code was copied.
- My Local Channels uses public-domain US government data: TV station licences from the FCC's Licensing and
  Management System public database, and ZIP code and place centres from the US Census Bureau's gazetteer files.
  `tools/locals-data.py` rebuilds it.

## Licence

The app is GPL-2.0, like the Jellyfin Roku app it's based on (see `LICENSE`). Stingray Server in `server/` is
GPL-3.0, like Jellyfin's plugin template it started from (see `server/LICENSE`). Stingray isn't made or endorsed by
the Jellyfin project, Kodi, Plex or Roku.
