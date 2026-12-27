# Setting up Live TV for Stingray

A path from "I have an IPTV subscription" to a tidy guide: your local stations first, then everything else, each
group taggable so every person in the house sees what they want. With Stingray Server, its plugin page (Live TV >
Set-up checklist) ticks these steps off as you do them. It uses free, open-source tools:

| Tool | What it does here |
|---|---|
| [Dispatcharr](https://github.com/Dispatcharr/Dispatcharr) | Holds your provider's streams and guide, builds channels from them, and serves them to Jellyfin |
| [Lineup Builder](https://cyberkni.github.io/Lineuparr-lineup-builder/) | A web page: type your ZIP code, get your area's local stations as a line-up file |
| [Lineuparr](https://github.com/PiratesIRC/Dispatcharr-Lineuparr-Plugin) (Dispatcharr plugin) | Builds channels from a line-up file and attaches your streams to them, East and West kept apart |
| [Stream-Mapparr](https://github.com/PiratesIRC/Stream-Mapparr) (Dispatcharr plugin) | Puts all of a station's streams on one channel, best first |
| A logo plugin (for example Logo Finder) | Fills in missing channel logos |
| Stingray Events (in this repository, `dispatcharr/`) | Turns pay-per-view and event streams into guide entries Stingray shows in its Pay-per-view row |
| Stingray Server (the Jellyfin plugin) | Tags each tuner's channels, records each episode once, and checks the whole set-up (the Doctor) |

Time: an evening the first time. **Back up Dispatcharr before each plugin run** (Dispatcharr > Settings > Backups);
the plugins create, change and can delete channels.

## 1. Dispatcharr: your provider

1. Install Dispatcharr (its documentation has a Docker compose file) on the same network as Jellyfin.
2. **M3U & EPG Manager > Add M3U**: your provider's playlist address. Let it load; the streams appear under Streams.
3. **Add EPG**: your provider's guide (XMLTV), or Schedules Direct for North American stations.
4. Leave the groups you don't want switched off (M3U account > Groups). Fewer streams make every later step faster
   and the matching more accurate.

## 2. Local stations (regional TV)

1. Open [Lineup Builder](https://cyberkni.github.io/Lineuparr-lineup-builder/) and start from any base line-up
   (or an empty one).
2. **Regions > Add region**: your ZIP code. Your market's stations appear; untick what you don't want, use the
   **No Spanish** preset if it suits, **Dedupe by network** to keep one station per network, and set the channel
   numbers to start where you like (for example 1).
3. Download the line-up file and copy it into Dispatcharr's `/data/plugins/lineuparr/` folder.
4. In Dispatcharr, install **Lineuparr** (Plugins > the plugin hub), enable it, pick your line-up file and your M3U,
   and run **Preview Stream Match**. Read the CSV it writes: each local station and the streams it found.
5. When the preview looks right, run the sync. Turn on **Preserve Existing Streams** if you already have channels
   you want kept: it then adds and never deletes.

## 3. Everything else

1. For cable channels you created by hand (or that Lineuparr didn't cover), **Stream-Mapparr** attaches every
   stream of a station to its channel (by call sign for local stations, by name otherwise). Run its **Dry Run**
   first and read the result; East and West feeds stay separate channels, since their programmes run at different
   times.
2. A logo plugin fills in missing logos. Preview first.
3. Pay-per-view and events: install **Stingray Events** (`dispatcharr/` in this repository has the zip and its own
   README). It gives event streams guide entries marked Pay-per-view, and Stingray shows them in a row of their own.

## 4. Groups: one line-up per group

Dispatcharr's **channel profiles** decide which channels each Jellyfin tuner sees. Make one per group you want to
filter or block, for example **Locals**, **News**, **Sports**, **Entertainment**, **PPV**, **Adult**, and put each
channel in one profile. Each profile has its own address: `http://<dispatcharr>:9191/output/m3u/<Profile>`.

## 5. Jellyfin

1. **Dashboard > Live TV > Tuner Devices > Add**: type **M3U Tuner**, the profile's address. One tuner per profile.
   Set the number of simultaneous streams your provider allows.
2. **TV Guide Data Providers > Add > XMLTV**: Dispatcharr's guide address (`http://<dispatcharr>:9191/output/epg`).
   One guide for all the tuners.
3. **Refresh Guide** (Dashboard > Scheduled Tasks, or the button on the Live TV page).
4. **Recording**: set the recordings folder (Dashboard > Live TV > DVR) and give the accounts that may record the
   right to manage live TV recordings (Dashboard > Users > the account).

## 6. Stingray Server

1. Install Stingray Server from the catalogue (see the README's Quick start).
2. **Live TV tab > Channel tags**: give each tuner its group's name (Locals, Sports, Adult...). Its channels keep
   those tags after every guide refresh.
3. To keep a group from an account entirely (in every app), Jellyfin's **Dashboard > Users > the account >
   Parental Control > Block items with tags**: for example *Adult* for children's accounts.
4. **Live TV tab > Series recordings**: leave **Record each episode once** ticked.
5. Link Dispatcharr (address and API key) on the same tab for shared channels and faster channel changes.

## 7. On the TV

- **Settings > Live TV > Channels > Channel Groups**: each person hides the groups they don't want.
- **Show Adult Channels** is off on every profile until turned on (with the profile's PIN, if it has one).
- **Series Recordings**: what Record Series records; "Episodes I don't have" is the usual choice.
- The guide's **Options > Filter** shows one group at a time.

## 8. Check it

Stingray Server's **Doctor** (Dashboard > Plugins > Stingray Server) checks Live TV too: tuners without a guide,
channels with no guide data or logo, channel names that appear more than once (a station whose streams became
separate channels), tuners without tags, and series recordings that record every airing. Each finding says how to
fix it.
