# Installing Stingray

**Quickest:** turn on developer mode (step 1 below), then on a computer on the same network as the Roku run one line:

- Mac or Linux: `curl -fsSL https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.sh | bash`
- Windows (PowerShell): `irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1 | iex`

The script looks for Rokus on the computer's network (a /24) and lets you pick one, asks for the developer password
(it isn't saved), downloads the newest Stingray release from GitHub and installs it. If your Roku is on another
network or VLAN, give its address: `... | bash -s -- --roku 192.168.1.50`, or in PowerShell
`& ([scriptblock]::Create((irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1))) -Roku 192.168.1.50`.
`--from https://your-jellyfin` (`-From` in PowerShell) gets Stingray from a server with Stingray Server instead, and
Stingray then opens on that server. Read the scripts first if you like: [install.sh](../tools/install.sh),
[install.ps1](../tools/install.ps1). (The PowerShell one is tested in PowerShell 7; reports from Windows PowerShell
5.1 are welcome.)

**From a server's Get Stingray page:** with Stingray Server, a server owner can send one link,
`https://their-jellyfin/Stingray/Get`. After signing in with your Jellyfin account, Stingray Web's **Get the TV
app** tab explains the steps, and its download opens on that server, so there's nothing to type on the TV but your
Jellyfin sign-in. (Plugin page, TVs tab > Get Stingray page: on by default; set the
address people elsewhere use, such as a proxy's, there.)

## By hand, with a web browser

You can install Stingray without the scripts, with only a web browser. You need:

- a Roku on the same network as your computer;
- a Jellyfin server the Roku can reach;
- `stingray.zip` from the [Releases page](https://github.com/sudoicezen/stingray/releases)
  (or build it yourself, see the README).

## 1. Turn on developer mode on the Roku

Roku only installs apps from outside its store in developer mode. You do this once per Roku.

1. With the Roku remote, press **Home** three times, **Up** twice, then **Right, Left, Right, Left, Right**.
2. The Developer Settings screen opens. Note the address it shows (for example `http://192.168.1.50`).
3. Choose **Enable installer and restart**, accept the developer agreement, and set a password.
   The user name is always `rokudev`.
4. The Roku restarts.

If you have lost the address: **Settings > Network > About** shows the Roku's IP address.

## 2. Upload the app

1. On a computer on the same network, open the Roku's address in a web browser, for example
   `http://192.168.1.50`.
2. Sign in with user name `rokudev` and the password you set.
3. On the **Development Application Installer** page, click **Upload**, pick `stingray.zip`,
   then click **Install with zip**.
4. When the page says the install worked, Stingray opens on the TV.

Stingray now appears in the Roku's app list with its blue stingray logo, next to the official
Jellyfin app (which it does not replace).

## 3. Sign in

1. Stingray asks for your server. Pick it from the list, or type its address, for example
   `192.168.1.10:8096` or `https://jellyfin.example.com`.
2. Sign in with your user name and password, or choose **Quick Connect** and approve the code
   from Jellyfin in a browser (your profile picture > Quick Connect).

## Updating and removing

- **Update:** upload the newer `stingray.zip` the same way; the button now reads **Replace with zip**.
  Your sign-in and settings are kept.
- **Remove:** on the installer page click **Delete**, or remove it from the Roku's app list.
- A Roku holds **one** developer app at a time: installing another one replaces Stingray.
- Developer apps don't update themselves. Turning developer mode off removes Stingray.
- **With Stingray Server**, the plugin's **TVs** tab does this for you: it shows each Roku's Stingray version,
  and **Install on ticked Rokus** uploads the newest app (see below).

## Photos (Immich)

The easy way is the server plugin (below): a Jellyfin administrator pastes Immich album share links into
**Dashboard > Plugins > Immich Sync** once, and they show up in Stingray's Photos for everyone.

Without the plugin, each person can add a link in the app:
1. In Immich, open an album, choose **Share**, then **Create link**, and copy the link.
2. In Stingray, open **Photos** in the menu, choose **+ Add album link** and enter the link. On the Roku's
   keyboard screen you can scan the QR code to type it on your phone instead.
3. To remove an album you added, highlight it and press **\***.

## Optional: the Stingray Server plugin

The "Stingray Server" plugin for your Jellyfin server (Jellyfin 12.4) gives Stingray Multiview, Immich albums
for everyone and Multiview recording. The rest of Stingray works without it.

**The easy way: Jellyfin's plugin catalogue.** Jellyfin then installs it and keeps it up to date like any other
plugin.

1. In Jellyfin: **Dashboard > Plugins > Repositories** (the gear or **Manage repositories**), add a repository
   named `Stingray` with the address `https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json`.
2. **Dashboard > Plugins > Catalog**: choose **Stingray Server** and install it, then restart Jellyfin when it
   asks.
3. If you installed it by hand before, stop Jellyfin and delete that folder (`plugins/StingrayServer` or
   `plugins/ImmichSync`) first, so it isn't there twice. Your settings are kept: they're in
   `plugins/configurations/Jellyfin.Plugin.ImmichSync.xml`, which isn't in either folder.

**By hand:**

1. Download `StingrayServer.zip` from the Releases page and unzip it.
2. Put `Jellyfin.Plugin.ImmichSync.dll` in a folder `plugins/StingrayServer` inside Jellyfin's config folder
   (for Docker, the folder you mounted as `/config`). If you had the older "Immich Sync" plugin, replace the
   file in its folder (`plugins/ImmichSync`) instead: it's the same plugin, renamed, and keeps its settings.
3. Restart Jellyfin.
4. In Jellyfin go to **Dashboard > Plugins > Stingray Server**: paste Immich album share links, and adjust the
   Multiview buffer if you like.

The settings page has tabs: **TVs** (updates, Rokus, home screen, phone remote, notices, hand-off, audio and
subtitles per show), **Live TV** (channels, Multiview, Dispatcharr), **Photos**, **Requests** (Seerr) and **Web**.

### The status page and its doctor check

**Dashboard > Plugins > Stingray** (or the link at the top of the settings) shows what every TV is playing, the
channels open on the server and requests waiting. At the top, **Doctor** lists what isn't working and how to fix
it: Rokus the server can't reach or control, developer mode off, TVs behind on Stingray, Dispatcharr not
answering, a GPU encoder that fell back to the CPU, channels repaired over and over, crashes TVs reported, TV
libraries whose episodes have no intro markers (so Skip Intro can't show), and a
plugin installed by hand instead of from the catalogue.

**Crash reports:** when Stingray starts after a crash, it sends the Roku's short report of the crash to Stingray
Server (addresses, tokens and long ids are taken out first). Each appears in Jellyfin's log as "Stingray crashed
on ..." and in the doctor check for a week.

**Backup** (TVs tab): **Download a backup** saves the plugin's settings and what people keep on the server
(Stingray settings, hidden channels, audio and subtitle choices, Multiview presets, reminders) as one file;
**Restore from a backup** puts them back, for example on a new server (restart Jellyfin afterwards). The Roku
developer password isn't in it; the Seerr and Dispatcharr keys are.

### TVs and updates (TVs tab)

**TVs and Stingray updates** reads top to bottom:

1. **What's out**: the newest Stingray (from GitHub, or a `stingray.zip` you dropped in the folder shown), the
   plugin's version and whether a newer one is out (Dashboard > Scheduled Tasks > Update Plugins), and how many TVs
   at home need the new app. **Check GitHub now** asks at once.
2. **TVs at home**: every Roku Stingray Server knows (those that have used Stingray, and those you added), with the
   Stingray each has; those behind are ticked. **Update ticked TVs** uploads the newest app to each, as the Roku's
   developer page would. Each must be in developer mode. Type the developer password (the one chosen when
   developer mode was turned on; not your Roku account password), or tick **Save the password on this server**: it's
   stored encrypted (AES-GCM) in its own file, with the key in another, both readable only by Jellyfin's user, and
   only after an install with it worked. **Forget the saved password** deletes both. **Update these TVs by
   themselves, at night** (off by default) does it in a three-hour window from the hour you choose (server time),
   only on TVs that already have Stingray and aren't playing or paused, each at most once a night.
3. **Get Stingray page**: one link to send people (`/Stingray/Get` on your server's address). They sign in to
   Stingray Web and land on its **Get the TV app** tab: what Stingray is, how to put it on a Roku (developer mode,
   then upload, or one command), and a download that opens on your server. Set **the address people elsewhere reach
   this server at** (your proxy's, for example) so the tab and download use it. Only the download itself is open
   without signing in (the one-command installer fetches it); one tick turns it all off.
4. **TVs elsewhere**: TVs the server can't reach (family and friends on other networks) update themselves. When
   the server has a newer Stingray, Stingray offers it when it starts (once per version); **Settings > Profile &
   Notices > Update Stingray** does it any time. The TV downloads the app from Jellyfin and hands it to its own
   developer installer, with its developer password, asked once and kept on that TV only. On by default; one tick
   turns it off.
5. **Where new versions come from**: GitHub once a day (can be turned off), or the drop folder
   (`plugins/configurations/Stingray/app`); the newest zip there is used when it's at least as new as GitHub's.
6. **Add a TV**: **Find TVs** looks through the networks of the Rokus already known, then the **LAN networks** set in
   **Dashboard > Networking** (each up to a /16), in the background, and each new Roku gets an **Add** button.
   **More ways** scans a range (such as `192.168.50.0/24` or `192.168.50.10-200`, up to 1024 addresses) or adds one
   address. The server asks each address whether it's a Roku (port 8060), so this works across networks and VLANs
   it can reach. Each Roku's **Control by mobile apps** must be **Permissive** (Settings > System > Advanced system
   settings).

### Encoding

What Stingray Server encodes itself (Multiview pictures, and a channel that can't be copied as it is) follows
Jellyfin's own transcoding settings (**Dashboard > Playback > Transcoding**): NVIDIA (NVENC), Intel QSV, VA-API,
AMD AMF or VideoToolbox when hardware encoding is on, with the encoder preset set there; the CPU otherwise. If the
hardware encoder won't start, it falls back to the CPU and says so in Jellyfin's log.

To update the plugin, stop Jellyfin, replace the file, then start Jellyfin. (Replacing it while Jellyfin runs
works too, but then Stingray Server can't tidy up when Jellyfin stops; it does so on the next start instead.)
Jellyfin remembers the version number it first saw in `meta.json`, in the plugin's folder, so the dashboard
may keep showing the old number. While Jellyfin is stopped, change `"version"` in that file to the new one.

### Live TV and Dispatcharr

Stingray Server shares live channels between Stingray TVs: a channel is tuned once and everyone else joins
it, and a channel stays open for a while after its last viewer leaves (**Minutes a channel stays open**,
default 5). **Most channels kept open while nobody watches them** (default 4) caps how many idle channels
hold on to your TV service's streams.

**Repair channels that stall or lose frames** (on by default) watches each open channel. If its copy stops,
writes nothing for 20 seconds, or starts losing frames (three segments in a row under 60% of the channel's usual
frame rate), Stingray Server restarts the copy in place: viewers see a blip of a second or two and carry on, and
pause and rewind still work. This happens most often when Dispatcharr fails over to a backup feed mid-stream.
Each repair is logged ("Live channel CNN: copy restarted (...)").

**Open the next channel ahead of time, for faster surfing** (on by default, needs Dispatcharr): when someone tunes
a channel, the next one by number starts quietly for a minute and a half, so Channel Up is instant. It only does
so when at least two streams are free, so it never takes the last one.

Every TV service allows only so many streams at once. If your channels come through
[Dispatcharr](https://github.com/Dispatcharr/Dispatcharr), let Stingray Server read its limits:

1. In Dispatcharr, open **Users**, pick an administrator (or make one for Stingray), and on its
   **API & XC** tab create an API key.
2. In **Dashboard > Plugins > Stingray Server > Dispatcharr**, enter Dispatcharr's address as Jellyfin's
   server reaches it and the key. If both run in Docker on the same network, the container's name is enough
   (`dispatcharr` means `http://dispatcharr:9191`); otherwise for example `http://192.168.1.10:9191`. Save,
   then press **Test the Dispatcharr link**: it shows how many streams are in use out of how many. Saving
   also writes that result to Jellyfin's log (Dashboard > Logs).

Stingray Server only reads from Dispatcharr (`/api/m3u/accounts/` for each provider profile's Max Streams,
`/proxy/stats/` for the channels playing now). With it, Stingray doesn't try a channel when no stream is
free, and closes channels nobody watches when the service runs out, so another TV (any app) can tune.
Without it, Stingray tries the channel and, if it doesn't start, closes an idle channel and tries once more.
Leave Jellyfin's own tuner limit as it is: Dispatcharr already enforces your provider's.

**When every stream is in use**, a Stingray TV can offer to take one over. Four settings, all on by default:
let viewers take over a stream; never take over a stream an administrator is watching; also offer other
apps' streams (stopped through Dispatcharr, which needs an administrator's key; never a stream an
administrator is watching in Jellyfin, whatever the setting above); ask before taking over. Recordings and
Multiviews are never taken over. Stingray Server logs every takeover ("CNN was taken over by ...").
On-demand films playing through Dispatcharr count as streams and are offered too.

**The household first**, for a server shared with people elsewhere: **streams kept for the household** (people
outside the home network can't start a channel or on-demand film that would use them), and **someone at home takes
an outside viewer's stream at once** when every stream is in use (off by default; the outside viewer is told; never
an administrator's). "At home" is Jellyfin's LAN networks (Dashboard > Networking); behind a reverse proxy, add the
proxy to Jellyfin's Known proxies so Jellyfin sees where people really are.


#### Local channels (US)

**Dashboard > Plugins > Stingray Server > Local channels**: tick **Add missing local stations to Dispatcharr when
someone enters their ZIP code**, and each person's local stations (Settings > Live TV > Channels > My Local
Channels on the TV) are added to a Locals line-up in Dispatcharr, with a Jellyfin tuner for it created the first
time. Each gets its guide entry by call sign from any active guide source in Dispatcharr, and Jellyfin's guide is
refreshed a few minutes later.

Stations stay while someone needs them: their ZIP code or teams' home area covers them, they're someone's
favourite, or something is set to record on them. **Stations nobody needs** lists the rest, with **Remove them
now**; tick **Remove stations nobody needs by themselves, once a day** to have it done for you. Each person's guide
on the TVs leaves out other areas' local stations unless they choose to see them.

Under **Dispatcharr (optional)**, **Refresh Jellyfin's guide when Dispatcharr's guide changes** (on by default)
refreshes Jellyfin's guide within the hour when any Dispatcharr guide source changes, so event names and new
channels don't wait for Jellyfin's daily refresh. **Refresh guide now** refreshes it at once. Unlike Jellyfin's own
Refresh Guide task, it first clears the guide copy Jellyfin keeps for an hour.

For guide data, a guide source that covers the whole country helps: Schedules Direct allows only four line-ups per
account. EPGShare01's free **US Locals** file covered almost every full-power and Class A station in our tests. In
Dispatcharr: **EPG > Add source**, type XMLTV, URL
`https://epgshare01.online/epgshare01/epg_ripper_US_LOCALS1.xml.gz`, refresh every 24 hours. It's a third-party
service; check its terms and availability yourself.

### Recording

Multiview records into **Jellyfin's own recording folder** (Dashboard > Live TV > DVR > Recording path).
Two things must be true, as for Jellyfin's own recordings:

- A recording folder is set in Jellyfin.
- The user Jellyfin runs as can write to it. With Docker, that is the user the container runs as (for
  example the `PUID`/`user:` setting, often 1000). If the folder on the host belongs to root, give it to that
  user, for example `sudo chown 1000:1000 /path/to/dvr`.

If either isn't true, Stingray shows the reason when you choose Record, and nothing is recorded. The folder
also needs to be in a Jellyfin library for recordings to show up.

### On This Day (Immich)

With share links saved, Stingray's Home gets an **On This Day** row of photos taken on today's date in earlier
years. In the plugin's settings, under the share links: turn it on or off, widen it to a few days either side of
the date (0 to 7), and limit how many photos it shows (60).

### Reminders, keyword alerts and Start Over

Settings under Live TV: reminders and keyword alerts on or off, how many minutes before a programme starts the TV
says so (2), and the most keywords per person (20). Each person's reminders and keywords are kept in
`plugins/configurations/Stingray/reminders.json`. **Start Over** plays from the segments kept for each open channel;
how far back it reaches is the Multiview buffer setting (30 minutes; each extra minute of an HD channel takes very
roughly 30-60 MB in Jellyfin's temp folder while the channel is open).

### Advert markers (Comskip)

Stingray Server turns Comskip's `.edl` files into Jellyfin advert ("Commercial") segments. It doesn't run Comskip:
run it yourself, preferably in its own container on the recordings folder, so each recording gets `name.edl` beside
`name.ts`. Jellyfin reads the markers when it scans media segments (Dashboard > Scheduled Tasks). Players then skip
adverts or offer to (Settings > Playback > Media Segment Actions > Commercial Segments in Stingray). Turn the
markers off under Live TV > Advert markers.

### Web app look

Under **Web app look**: tick the box, choose a theme (the same as the TVs, or a custom colour) and save, then reload
the web page. Stingray Server adds one marked line at the top of Jellyfin's Custom CSS (Dashboard > Branding),
`@import url("/Stingray/Web/theme.css?v=...")`, and removes it when turned off. Anything else in your Custom CSS
stays as it is.

### Stingray Web

The plugin serves companion web pages at `<your server>/Stingray/` for everyone on the server. Each person
signs in with their own Jellyfin account (or Quick Connect), and sees only what their account may see. There is
nothing to set up; the plugin settings page shows the link. Its **Get the TV app** tab is the Get Stingray page.
If people reach Jellyfin through a proxy, the same path works there.

### The Stingray dashboard page

Stingray Server adds **Stingray** to Jellyfin's dashboard menu: every app signed in during the last 10 minutes
and what it is playing, the live channels open on the server (who is watching, recordings, when idle ones close),
the TV service's streams in use (with Dispatcharr), and requests waiting in Seerr. It refreshes every 10 seconds.

### Stingray as the home screen

Under **Stingray as the home screen**: tick the box, then tick each Roku (the list shows Rokus Stingray has been
used on lately; open Stingray on a TV and reload the page if one is missing), and save. Stingray Server then opens
Stingray whenever a ticked Roku shows its own home screen, and leaves it alone for 10 minutes after Home is pressed
in Stingray. It talks to the Rokus with Roku's network control (port 8060), so on each Roku set Settings > System >
Advanced system settings > Control by mobile apps to **Permissive** (or Enabled), and the Jellyfin server must be
able to reach the Rokus (it works across VLANs if your router allows it). "Stingray's app id" stays `dev` for a
sideloaded Stingray. The same network control lists each TV's apps for Stingray's **Apps** screen.

### Phone remote

TVs get a **Phone Remote** menu entry: a QR code that pairs a phone with that TV. The phone's page is served by
this plugin at `/Stingray/Remote/Page`; it needs no Jellyfin sign-in (the pairing's secret is in the address) and
can only search what that TV's user may see and send things to that TV. Its **Remote** tab is a full remote
(arrows, OK, Back, Home, Options, playback, and volume and channel on Roku TVs), sent by the server to the Roku
over its network control, with what's playing on that TV. Settings: turn it off, how many hours
a phone stays paired (12), and the address phones use to reach Jellyfin. Leave that empty to use the address the
TV uses. Set it (for example `https://jellyfin.example.com`, your proxy) when phones are on a different network
or VLAN from the TVs, or the page won't load on the phone. A name without `http://` or `https://` gets `https://`.
Pairings end when Jellyfin restarts.

### Audio and subtitles per show

**Remember each person's audio and subtitle languages for each show** (on by default): when someone picks, say,
Japanese audio with English subtitles in an episode, the show's other episodes start that way on every TV.
Without the plugin, each Roku remembers them by itself.

**Find Subtitles** in a TV's subtitle menu uses Jellyfin's subtitle providers (install a subtitle plugin such as
OpenSubtitles under **Dashboard > Plugins > Catalog**). It appears for administrators and for users with **Allow
subtitle management** (Dashboard > Users > the user > Profile). A subtitle found this way is saved beside the
video on the server, for everyone.

### Seerr (requests)

Stingray Server can link [Seerr](https://github.com/seerr-team/seerr) (also Overseerr and Jellyseerr), which
gives Stingray its **Requests** entry.

1. In Seerr: **Settings > General**, copy the **API Key**. Make sure everyone is imported from Jellyfin
   (**Users > Import Jellyfin Users**); Stingray finds each person in Seerr by their Jellyfin account.
2. In Jellyfin: **Dashboard > Plugins > Stingray Server**, section **Seerr**:
   - **Seerr address**, as Jellyfin reaches it. If both run in Docker on the same network, the container's
     name is enough (`jellyseerr` means http://jellyseerr:5055); otherwise for example `http://192.168.1.10:5055`;
   - **Seerr API key**.
3. Press **Test the Seerr link** (it saves the address and key first). It should say "Seerr X at ...: linked,
   N users with Jellyfin accounts."

**Notices on the TV:** tell people when something they asked for arrives or is declined, tell approvers about new
requests (both on by default), and how often TVs check (120 seconds; at least 30). What the server has already
told people is kept in `plugins/configurations/Stingray/seerr-seen.json`.

The key stays on the server; TVs never see it. Seerr's permissions and request limits apply to each person as
usual.

### Wizarr (optional) and new accounts

With [Wizarr](https://github.com/wizarrrr/wizarr) handling invitations, add its address and an API key (Wizarr:
Settings > API Keys) in the plugin's **Wizarr** section and press **Test the Wizarr link**. Then:

- **Warn people before their access ends** (off until ticked): on their TVs, once a day, and in Stingray Web, a few
  days (you choose) before the end Wizarr has for their account.
- **Invite someone** in Stingray Web's Settings (administrators): link lifetime, how long the account lasts, how many
  people, Live TV; it shows the link to send. Set **Address guests open Wizarr at** if they reach Wizarr through a proxy.
- **The "Get Stingray" step**: the plugin page shows a ready-made Markdown step with your address. Paste it into
  Wizarr (Settings > Wizard > Jellyfin, after the invitation) and invited people land on Stingray Web's Get the TV
  app tab once their account is made.

**New accounts** (off until ticked): accounts made from then on, by Wizarr or by hand, get adult channels blocked
(Jellyfin's Adult tag), Live TV allowed, and Watching Now sharing as you choose. Applied when the account is made and
once more a minute later, since Wizarr sets its own permissions just after.

### On Demand to your library (optional, Radarr/Sonarr)

**Dashboard > Plugins > Stingray Server > Requests > On Demand to your library**, off by default. With it on, an
**Add to library** button on On Demand films and episodes downloads the file and has Radarr or Sonarr import it;
**Fill Seerr requests from On Demand** does the same for approved requests still waiting after a set time (24 hours by
default): matched in your On Demand libraries by TMDB id, and for films in Dispatcharr's on-demand catalogue by exact
title and year.

- **Radarr and Sonarr** are found through Seerr (its default non-4K servers, quality profile and root folder). Without
  Seerr, fill in their addresses and keys.
- **A drop folder** that Jellyfin can write to and Radarr and Sonarr can see. With Docker, map one host folder into
  all three containers: for example add `- /data/entertainment/stingray:/stingray` to Jellyfin's volumes, where
  Radarr and Sonarr already see `/data/entertainment` as `/mnt/entertainment`; then the boxes are `/stingray` and
  `/mnt/entertainment/stingray`. **Test** writes a file there and checks Radarr and Sonarr see it.
- One download at a time, started only while your TV service has at least two connections free (one stays for people
  watching), paused when none are left, resumed later.
- Files are named with their quality (from the picture height) so Radarr and Sonarr accept them; they can replace
  them later with a better copy.
- Check your TV service's terms: some don't allow downloading.

## Watch Together

Watch Together (Jellyfin SyncPlay) needs Stingray signed in to the server's plain **http** address, such as
`http://192.168.1.10:8096`: Roku can't open the secure WebSocket that an https address would need. The user
also needs SyncPlay access (Jellyfin: Dashboard > Users > the user > SyncPlay access).
