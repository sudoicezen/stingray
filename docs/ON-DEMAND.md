# On-demand films and series from an IPTV service

Many IPTV services offer films and series on demand (VOD) next to their live channels. This guide puts them in
Jellyfin as ordinary libraries, so they have posters, details, Continue Watching and Next Up in every Jellyfin app,
and in Stingray. It uses free, open-source tools; nothing here stores the films, each one streams from the service
when it's played.

| Tool | What it does here |
|---|---|
| [Dispatcharr](https://github.com/Dispatcharr/Dispatcharr) | Holds your service's catalogue and plays every film through itself, so films and channels share your stream limit |
| [Xtream Library](https://github.com/firestaerter3/Jellyfin-Xtream-Library) (Jellyfin plugin) | Writes a small `.strm` file per film and episode into a folder Jellyfin turns into libraries; keeps it up to date |
| Stingray Server (optional) | Knows which libraries are on demand: keeps them out of new-arrivals rows, checks for a free stream before one plays, and the Doctor checks the libraries |

## 1. The catalogue in Dispatcharr

VOD needs the service added to Dispatcharr as an **Xtream Codes** account (M3U accounts: type XC).

1. **M3U & EPG Manager > the account > edit**: untick **Automatically enable new VOD groups** first, so a large
   catalogue doesn't all switch on at once, then tick **Enable VOD**. Dispatcharr reads the service's categories.
2. **The account > Groups > VOD**: enable the film and series categories you want.
   - Some services list everything under one placeholder category and let you choose categories on their own
     website (the customer panel). Choose there, then refresh the account in Dispatcharr.
3. **Users**: add a user for Jellyfin to read the catalogue with (not an administrator), and give it an **Xtream
   Codes password** (in its custom properties). Jellyfin's plugin signs in to Dispatcharr's Xtream address with it,
   not to your service.

## 2. The Xtream Library plugin in Jellyfin

1. **Dashboard > Plugins > Repositories > +**: `https://firestaerter3.github.io/jellyfin-plugin-repo/manifest.json`.
   Install **Xtream Library** (not the entry marked "old entry") from the Catalog, and restart Jellyfin.
2. **Its settings**: the server is **Dispatcharr's address** (for example `http://dispatcharr:9191` when both run in
   Docker on one network), with the Dispatcharr user from step 1. Pick the categories to sync, folders for films and
   series, and a daily sync.
   - Use a folder Jellyfin can write to that no other tool manages (not Radarr's or Sonarr's), for example inside
     Jellyfin's config folder: `/config/ondemand/movies` and `/config/ondemand/series`.
3. Run the first sync. Leave orphan clean-up on: titles the service drops are removed.

**About the passwords in the files.** The Xtream protocol puts the username and password in every stream address,
so each `.strm` file contains one. With step 1's separate Dispatcharr user, that's a login that can only read from
Dispatcharr, never your service account. Keep the folder private (it's readable only by Jellyfin).

## 3. Two Jellyfin libraries

**Dashboard > Libraries > Add Media Library**: a **Movies** library on the films folder and a **Shows** library on
the series folder (for example *On Demand Movies* and *On Demand Shows*), with TMDb as the metadata source.

Then, in each library's settings, **switch off everything that reads the videos themselves**. Each of these streams
every title from your service in the background, using your streams and possibly getting the account flagged:

- **Trickplay**: untick *Enable trickplay image extraction* and *Extract trickplay images during the library scan*.
- **Chapter images**: untick *Enable chapter image extraction* and *Extract chapter images during the library scan*.
- **Intro Skipper** (if installed): leave these libraries out of the ones it analyses.

Stingray Server's Doctor warns if trickplay or chapter images are left on for an on-demand library.

## 4. What Stingray adds (with Stingray Server)

- **On Demand in New Arrivals** (Settings > Home, off by default): a first sync "adds" thousands of titles at once,
  which would fill Home's new-arrivals rows. Off keeps the on-demand libraries out of them (in every Jellyfin app:
  it's the person's Jellyfin setting); they're still in the menu.
- **A free stream first**: when every stream your service allows is in use, playing an on-demand title says so and
  offers to take one over (as live channels do), instead of failing after a long wait. Films playing through
  Dispatcharr count as streams, and can be taken over too (never an administrator's).
- **Watch Now in Requests**: a title your service has on demand gets **Watch Now (On Demand)** on its Requests
  page, beside Request (for your own copy).
- **One title, not two**: a film you have in your own library and on demand shows once in search (your copy), and
  the on-demand copy's page offers **Play Your Own Copy**. Matched by TMDb id.
- **A check before it plays**: each version is asked for its first bytes; a dead one is skipped for one that answers,
  and a title none of whose versions answer says so at once (and stays out of search for a week). Services often
  list titles they no longer serve, especially titles they list twice.
- **The household first** (plugin page, Live TV > When every stream is in use): streams kept for people at home, and
  someone at home taking an outside viewer's stream when all are in use. Covers films as well as channels.
- **The Doctor** checks the on-demand libraries (above).

Stingray Server finds the on-demand libraries by looking: a library whose films and episodes are mostly `.strm`
files is one. Nothing to set.

## Things to know

- **Stingray plays them through Jellyfin**, which reaches the service's address even when it's a Docker name
  (`http://dispatcharr:9191`) the TVs can't. Other apps may try the address themselves: if a film doesn't start in
  another app, give the plugin an address every client can reach (Dispatcharr's own public or LAN address).

- **Start small.** Services often carry tens of thousands of titles; Jellyfin fetches details and pictures for each.
  A few categories first, more later.
- **Each film uses a stream**, like a channel or a recording, while it plays.
- **Starting takes longer** than a file on your own disk, and some titles are in formats the Roku can't play
  directly, which Jellyfin then converts (with your transcoding settings).
