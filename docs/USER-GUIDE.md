# Stingray user guide

How to use Stingray with a Roku remote. For installing, see [INSTALL.md](INSTALL.md).

## The home screen

The menu is in groups. At the top: **Home** and **Search** (and **Now Playing** while something plays behind the
menus). Then **Live TV** (the guide, Recordings, Networks, and Multiview once you've used it), **Library** (your films,
shows, collections, playlists, My List and Photos) and **On Demand** (your TV service's on-demand films and shows as
one entry, and Requests). At the bottom, **More** opens the extras you use now and then (Apps, What should I watch?,
My Stats, Watch Together, Phone Remote, Invite someone, Switch User), then **Settings**. Entries that hold several
(On Demand, Photos, More) open a short list. Settings > Home > Customise Menu orders and hides entries within their
groups. (The top-bar layouts have the same groups without the headings.)

| Button | What it does |
|---|---|
| Up / Down (or Left / Right, depending on the layout) | Move along the menu. The rows follow the highlighted entry. |
| Right (Estuary), Down (Arctic, Bingie), Up (Aeon Nox), Left (Estuary Right) | From the menu into the rows. |
| The opposite direction, or Back | From the rows back to the menu. |
| OK | Open the highlighted item or menu entry. |
| Back (on the menu) | Asks whether to leave Stingray. |
| Replay (↻) | Bring a video playing behind the menus back to full screen. |

When a video plays behind the menus, **Now Playing** appears at the top of the menu as another way back.

**The spotlight.** The top of the panel beside the menu shows the highlighted film, episode or show over its
backdrop: its logo (or name), year, rating, running time, genres, score, plot, and how much is left if you've
started it. While you're in the rows, its buttons show (Play or Resume, Details or Open, Watch, Options); press
**Up** from the first row to move onto them, Left and Right between them, OK to press one, Down or Back to return
to the rows. Options is a button as well as the \* key, because Roku keeps \* for its own panel while anything plays,
even behind the menus. Under
**Live TV** it shows the highlighted channel instead: a LIVE mark, the programme, its times and how long is left,
what's on next, and how many channels there are, what's recording, sports on now and channels tuned in elsewhere.
Every layout has the spotlight; the Home Layout setting only moves the menu.

Menu entries without rows of their own (Recordings, Requests, Apps, Multiview, Watch Together, What should I watch?,
My Stats, Search, Switch User, Settings and libraries such as Collections) show a **card** instead: what the
entry is for, a few live facts (your next recording and space left, requests waiting and on the way, saved
Multiview line-ups...) and a few tiles to show what's inside. OK opens the entry; or move onto the card (the key
that would take you into rows, Right in most layouts) to reach its **Open** button, and Up to its tiles.

**Home** starts with the rows you're most likely to want:

1. **Tuned In** (with Stingray Server): channels already open on the server, from any Stingray TV in the
   house. Each tile says what's on and how many are watching, or how long until an unwatched one closes.
   Choosing one starts it at once, without using another stream from your TV service.
2. **Continue Watching**: movies and episodes you've started.
3. **On Now**: what's on Live TV right now.
4. **Next Up**: the next episode of shows you're watching.

Then come the rest of your Jellyfin home rows, and two **Because you watched…** rows: films like the last film
you finished (ones you haven't seen), and shows like the last show you watched. The film row also appears under
**Movies** and the show row under **Shows** (Settings > Home > Because You Watched). The **Live TV** menu entry
shows Tuned In above On Now.

**Options (\*)** on a tile lists what you can do with it: My List, Favorites, Playlist, Played, Go To Series and so
on. On a **Continue Watching** tile it starts with **Remove From Continue Watching**, which forgets where you
stopped so the tile leaves the row (whether it's marked played is unchanged).

## Watching a movie or episode

| Button | What it does |
|---|---|
| Play/Pause | Pause, or resume. |
| OK, Up or Down | Show the playback controls (subtitles, audio, chapters and more). |
| Left / Right, Rewind / Fast Forward | Skip back or forward. |
| Replay (↻) | Back 10 seconds. |
| Back | Send the video **behind the menus**; it keeps playing while you browse. |
| Pause, then Back, then Back | Stop. Your place is saved. |

An episode that finishes behind the menus continues with the next one, still behind the menus.

**Audio and subtitles per show:** pick a language in an episode's audio or subtitle menu (or subtitles **None**)
and the rest of that show starts that way, on this Roku, or on every TV with Stingray Server. Other shows keep
your usual Jellyfin language settings.

**Subtitles only for the parts in another language:** many films come with a *forced* subtitle track (shown as
"Forced" in the list) that only covers the lines not in the film's main language, such as an alien language or a
scene in Spanish. Choose that track and the show remembers it as such (an episode with no forced track then plays
without subtitles). To have Jellyfin pick forced tracks for everything, set **Subtitle mode** to **Only forced**
(or **Smart**) in your Jellyfin profile's Subtitles settings on the web. **Find Subtitles** marks results that
are "foreign parts only".

**Find Subtitles** (in the subtitle menu, if your account may manage subtitles): searches your server's subtitle
providers in your subtitle language, most downloaded first. Choose one and it's added to the video; the video
reloads from where you were, and the new subtitles are in the list.

**Night mode** (the moon in the playback controls, or Settings > Playback > Night Mode): stereo sound with loud
and quiet parts evened out. The video reloads from where you were. The server converts surround soundtracks with
its **Stereo Downmix Algorithm**; for softer explosions and clearer speech, the server owner sets it to
**Nightmode Dialogue** (Jellyfin Dashboard > Playback > Transcoding). Only the sound is converted. A soundtrack that
is already stereo plays as it is.

**Lower quality when buffering** (Settings > Playback, on unless you turn it off): if a film or episode stops to
buffer twice within three minutes, Stingray carries on from the same spot at a lower quality: 8, then 4, 2 and
1 Mbps. Only for that video; the next one starts at full quality. Not for Live TV.

## Live TV

Setting it up on the server (local stations, groups, recording): [LIVE-TV-SETUP.md](LIVE-TV-SETUP.md).

| Button | What it does |
|---|---|
| Left / Right, or Channel Up / Down | Change channel. Press quickly to surf: the banner moves along and only the channel you stop on is tuned. |
| Up | The TV guide over the lower part of the picture; the channel keeps playing above it. OK in the guide switches channel. |
| Play/Pause | Pause. A paused channel picks up where you left off (time-shifted). |
| Rewind / Fast Forward | Go back, or catch up after pausing (up to live). |
| OK or Down | The playback controls, with these buttons in the top row (the highlighted one is named below the row; **X** closes the controls): |
| | **Guide** - the guide over the picture |
| | **Last channel** - back to the channel you watched before |
| | **Multiview** - pick a channel in the guide to watch together with this one |
| | **Record** - record the programme on now (needs DVR set up in Jellyfin) |
| | **Sleep timer** - each press: 30, 60, 90, 120 minutes, then off. A minute before it runs out it says so (press it again for 30 more); then playback stops |
| Back | Send the channel behind the menus. |

A banner shows the channel number, name, programme and when it ends whenever the channel changes.

**Guide filters:** in the TV guide or the channel list, press **Options (\*)** > **Filter**. The filters are
on/off toggles: tick any mix, and a channel shows if it matches **any** ticked one (for example Favorites + Sports
+ Group: NFL is your favourites plus every channel with sports on plus the NFL channels). **All** clears the ticks.
Besides Favorites and Local there are **Sports**, **Films**, **News** and **Kids**: channels showing that kind of
programme now or in the next 3 hours, going by the guide's own tags. Below those come your server's **channel
groups** (for example *Texas locals* or *Spanish*). The ticks are remembered for next time. The channel list (View >
Channels) follows the same filters and leaves out the same hidden channels as the guide.

In the guide over the picture (**Up** while watching a channel), **Play** opens a small menu: watch the highlighted
channel too (Multiview), or tick the same filters on and off (✓ marks the ones on; each takes effect at once; Done
closes the menu).

While a channel keeps playing behind the guide (you watched one and pressed Back), Roku keeps **\*** for its own
Options panel, and no app can have it then. Press **Play/Pause** instead: the guide's options open, and the hint at
the top of the guide says so.

**Channel groups:** groups of channels the server has tagged by content or region (Stingray Server gives each
tuner's channels tags; an administrator can also tag channels in Jellyfin). **Settings > Live TV >
Channels > Channel Groups** lists them; OK hides a group from your guide, channel surfing and every row, or shows it again. For
this profile, on every TV you use.

**Hide channels you never watch:** in the guide, choose a programme and press **Hide Channel**. It's gone from your
guide, channel surfing, On Now and Game Day. **Settings > Live TV > Channels > My Channels** lists every channel;
OK hides or shows one. Only for you; with Stingray Server, on every TV you use.

**Adult channels:** channels your server tags **Adult** (Stingray Server tags a whole tuner's channels, or an
administrator adds the tag in Jellyfin) are hidden on every profile: from the guide, channel surfing, My Channels and
every row. **Settings > Live TV > Channels > Show Adult Channels** shows them; if the profile has a PIN, turning it on
asks for it. Accounts the server blocks from the tag (Jellyfin's Parental Control) never see them, whatever the
setting says.

The guide's filters (Options > Filter, or Play in the guide over the picture) have **Adult channels**, for
accounts allowed to see them: adds the adult channels (tick it alone to see only them) without changing the
setting. If the profile has a PIN, it's asked for first (once per visit to the guide). With Show Adult Channels on,
**No adult channels** leaves them out for a while. Neither is remembered: the guide opens without them next time.

**What's on next:** the channel banner shows the programme after this one and when it starts.

**Start on Live TV:** Settings > Live TV > Watching > Start on Live TV opens Stingray straight onto the channel you
watched last, like a cable box.

**Find a programme:** Search also looks through the guide for the next 7 days. Programmes show in **On TV: now and
coming up** with when and where; OK offers **Watch now** (on now), **Remind me when it starts** (with Stingray
Server), **Record it** (if Jellyfin lets you record) or **Go to the channel**.

### Shared channels (with Stingray Server)

With the Stingray Server plugin, live channels are shared between every Stingray TV in the house:

- **A channel already open starts at once.** If someone on another Stingray TV is watching Fox, tuning Fox on
  yours joins it straight away, with no buffering, and uses no extra stream from your TV service. Each TV can
  pause and rewind on its own.
- **Channels you leave stay open for a while** (5 minutes by default), so going back to one is instant.
- **Left and Right go through your channels still open first** (most recent first), then on through the
  guide. Left goes back the same way. Only the channels watched on this TV are in that list. Channel Up/Down
  and the guide work as usual.
- **Each open channel uses one of your TV service's streams.** When the service has none left, Stingray
  Server closes channels nobody is watching (with Dispatcharr linked it does so as soon as another TV, in any
  app, needs a stream). If no stream can be freed, the TV says so instead of trying for minutes.

Other Jellyfin apps tune channels as usual. Without the plugin, Live TV plays the usual Jellyfin way.

#### When every stream is in use

If a channel can't start because every stream your TV service allows is being watched, Stingray lists the
streams in use and offers the ones you may take over, for example **CNN - Guest Room (Sam)**. Pick one,
confirm, and your channel starts in its place a few seconds later. The TV that was watching it stops and
says who took it over. What may be taken over is set by the server's administrator: by default anyone may,
but never a stream an administrator is watching, a recording or a Multiview. With Dispatcharr linked, other
apps' streams (Plex, Jellyfin's own apps) can be offered too; their viewers just see the stream end.
The Sleep timer button is also in the playback controls of movies and episodes.

### Recordings

**Recordings** in the menu (if Jellyfin lets you record; it replaces Jellyfin's plain Recordings folder there) has four tabs; **Left** and **Right** change tab, **OK** opens a
row's choices. With Stingray Server, the top shows the space left and your TV service's stream limit.

- **Recorded**: your recordings by show, newest first, with how many you haven't watched and what's recording now.
  OK on a show lists its recordings: **Play**, **Play from the start**, **Mark as watched**, **Delete this
  recording**. With Stingray Server, a recording holding under 80% of what the show's airings run is marked
  **INCOMPLETE** ("8 of 62 min"). "Delete every watched recording" (or a show's "Delete the watched ones") frees space in one go. With Stingray
  Server, **Delete incomplete copies** appears when an incomplete recording's episode also has a complete copy (a
  whole recording, or the episode in another library) and clears those in one go, after asking.
  Deleting needs the account to be allowed to delete in Jellyfin (Dashboard > Users > the account).
- **Coming Up**: what will record, by day. **CLASH** means more recordings at once than your TV service has streams.
  OK: **Don't record this airing**, or **Other airings…** to record a different airing of the same episode.
- **Series**: each series recording, what it records, how many it keeps, and when it records next. OK: **What to
  record…**, **How many to keep…**, **Start early…** (guides are often a little off), **End late…** (sport that runs
  over), **Stop recording this series**.
- **History** (Stingray Server): airings of series recordings that won't record and why (another airing of the
  episode is recorded, it's already in your library), and ones brought back. OK on one: **Record this airing
  anyway**.

**Record Series** (on a programme in the guide) records, unless you choose otherwise, **episodes you don't have**:
every airing at any time on any channel, skipping episodes already in your library (Jellyfin matches them by season
and episode number). Jellyfin records an episode shown twice only once when the guide gives both airings the same
episode id; many guides (an XMLTV from Dispatcharr, for one) don't, and a marathon then records every airing. With
Stingray Server, its **episode guard** keeps the first airing of each episode and skips the repeats, and airings of
episodes already in any library (a recording counts once it holds 80% of the programme). If the airing it kept
fails, the next one records. Jellyfin also skips an episode when the library has any copy of it, even a few minutes
left by a recording that failed; the guard then schedules its next airing (once). A recording you schedule by hand,
or put back by hand, is never skipped. Settings > Live TV > Recording and Alerts > **Series Recordings**
changes this for new series (episodes you don't have on this channel only, or new episodes only); Recordings > a series >
What to record… changes one you already record. Without season and episode numbers or episode titles in the guide,
nothing can tell which episodes you have, and every airing records.

In the guide, with Stingray Server, a programme's details say **You have this episode** (or that only an incomplete
copy is in your library), and **Other Airings** lists the episode's other showings from now on, on any channel; pick
one to record it instead of this one.

Cancelling one airing of a series (OK on it in Recordings > Coming Up, or Cancel Recording in the guide) really cancels it: Jellyfin 12
marks it cancelled but would record it anyway unless the server restarts, so Stingray saves it once more, which stops
that.

### Game Day and Multiview presets

- **Game Day** (Home and the Live TV entry): sports on now or starting soon, from the guide. OK on a game tunes it.
  When two or more are on at once, the first tile, **Watch N at once**, opens up to four in Multiview (with Stingray
  Server). Settings > Live TV > Channels > Game Day turns it off or changes how far ahead it looks.
- **Pay-per-view** (Home and the Live TV entry): pay-per-view and event channels on now (LIVE) or starting in the
  next day (with the time). It needs a guide that marks events "Pay-per-view", such as the one
  [Stingray Events](../dispatcharr/README.md) writes for Dispatcharr. While it's on, Game Day leaves those events
  to it. Settings > Live TV > Channels > Pay-per-view turns it off.
- **Multiview presets:** in Multiview, OK, then **Save**, and give the line-up a name. It appears on the Live TV
  entry under **Multiview Presets**, on every TV you use; OK starts it. Delete presets in Settings > Live TV >
  Multiview > Multiview Presets.

### My Local Channels (with Stingray Server)

**Settings > Live TV > Channels > My Local Channels**: enter your US ZIP code. The list shows the stations an
antenna would get there (from the FCC's public licence list): ✓ with the channel number for those your channels
carry, ✗ for those they don't. Then:

- **Add my local channels to my favourites** puts them in your favourites (Jellyfin's own: they come first, and
  every Jellyfin app sees them). **Take them out of my favourites** undoes it.
- The guide's filter (Play, or \* when nothing plays behind) has **Local**.

If your server's administrator allows it (plugin page > Local channels, needs Dispatcharr), stations your TV service
streams but your channels don't have yet are added for you: "Adding..." shows on the screen, and they appear in the
guide a few minutes later.

Everyone's added stations share one line-up, so your guide leaves out other areas' local stations: you see your own
area's, your teams' home stations and any you've made favourites. **Show Other Areas' Local Channels** (just below
My Local Channels) shows them all.

### My Teams (with Stingray Server)

**Settings > Live TV > Channels > My Teams**: OK adds a team, from those playing on your channels in the next few
days, from the NFL, NBA, NHL and MLB lists, or **Type a team** for any other (Arsenal, Real Madrid...); OK on one of
yours removes it. Then:

- **Game Day** shows your teams' games first, marked ★ My team.
- The guide's filter (Play, or \* when nothing plays behind) has **My teams**: channels with their games now or in
  the next 24 hours.
- A notice comes **10 minutes before** each game, whatever you're watching.
- **Record every game of my teams** (on the same screen) schedules every game in the next day and a half, whichever
  channel it's on; a game on two feeds is recorded once.

**Add my teams' home stations** (on the same screen, when the server adds local stations) puts the main stations of
each of your teams' home cities in your channels (CBS, FOX, NBC and ABC there), plus any station there whose guide
shows one of the team's games in the next few days. They join the Locals channels with their guide, and the team's
games then show in Game Day and the My teams filter. Checked twice a day.

Built-in teams match by full name or nickname ("Dallas Cowboys", "Cowboys"); a typed team matches as typed, as a
whole word. For this profile, on every TV.

### Reminders, alerts and Start Over (with Stingray Server)

- **Remind Me:** in the guide, highlight a programme still to come, press OK for its details, then **Remind Me**.
  When it starts, a box appears over whatever you're watching: **Watch now** or **Dismiss**.
- **Keyword alerts:** Settings > Live TV > Recording and Alerts > Reminders and Alerts > Add a keyword alert. When a programme
  with that word or phrase in its name starts on any channel, the same box appears. The screen also lists your
  reminders; OK on one cancels it.
- **Start Over:** while watching a channel, open the playback controls and choose **Start Over** (the curved arrow)
  to watch the programme from its beginning. The server keeps the last 30 minutes of each open channel (its
  administrator can keep more), so a programme that began longer ago starts as far back as it can. Choose it again
  to go back to live.
- **Bad picture?** If a channel stutters or freezes, open the playback controls and choose the broken-TV button.
  With Dispatcharr, the server switches the channel to its next feed (if the channel has more than one), then
  restarts its copy; everyone watching that channel carries on with the new feed. Without a backup feed, it just
  restarts the channel.

### Networks (with Stingray Server)

**Networks** in the menu (Live TV group) shows what each channel airs. Pick a channel to see every show it airs in
the next two weeks, as posters, with genres, the next airing, **NEW** for first runs and **REC** for what's being
recorded; or pick a genre (Anime, Comedy, Documentary...) to see it across all your channels. OK on a show: **Watch
now** (if it's on), **Record new episodes**, **Record episodes I don't have** (any channel), **Record the next one**
or **Remind me**. Stingray Web has the same page, with a search box for any channel.

### Wishlists (when your server's owner turns them on)

A Wishlist records anything matching a genre or some words, on one channel or all of them: for example *new Anime*,
or anything with *Dragon Ball* in it. On the TV, open a genre in Networks and press Options (\*). In Stingray Web,
pick a genre or search in Networks and choose **Record these automatically**; your Wishlists are listed (and
removed) under Recordings. The server checks the guide every half hour and records each episode once.

### Multiview (two to four channels)

Start it with the **Multiview** button in the playback controls of a live channel (or Play in the guide).
The **Picture in picture** button next to it starts it with the channel you're watching full screen and the one
you pick small in a corner, sound from the big one.

When you pick a channel (Multiview, Picture in picture, Change, Add a channel), the guide says what OK does and
**Play opens the filters**: Favourites, Local, Sports, My teams, Films, News, Kids and your channel groups, as
toggles to combine. The ones you tick are remembered for the next pick.
Needs the Stingray Server plugin on the server; without it, Stingray explains and lets you watch the chosen
channels one at a time.

**Arrow keys** pick a channel: a frame with its name shows which. **OK** opens that channel's menu:

| Option | What it does |
|---|---|
| Watch full screen | Play just this channel. The server keeps the others going: **Back** returns to the grid at the same point, without re-tuning. In full screen, Play pauses, Left/Right skip 10 seconds, Rewind/Fast Forward 30, and OK has Back to Multiview, Record and Exit. (With the older Immich Sync plugin, the others stop and the channel's playback controls have **Back to Multiview**.) |
| Record / Stop recording | Record this channel from the start of its buffer, into Jellyfin's recording folder (see [INSTALL.md](INSTALL.md#recording)). |
| Change channel | Pick a different channel for this spot in the guide. The new channel gets the sound. |
| Swap | Picture in picture: the small channel becomes the big one (the sound follows the big picture). |
| Move picture | Picture in picture: move the small picture to the next corner. |
| Make big | One big, others small: this channel becomes the big one. |
| Sound from this | Take the sound from this channel. |
| Remove | Remove this channel (with three or four). |
| Add a channel | Pick another channel in the guide (up to four). The new channel gets the sound. |
| Layout | Two channels: side by side or picture in picture. Three or four: a grid, or one big with the others small in a column. |
| Exit | Back to the menus. |

In the grid, **Play** pauses and resumes too: the server keeps a buffer (30 minutes by default), so you can
pause and rewind. Back closes the menu; Back again leaves Multiview. **Multiview** in the home menu starts your last setup
again.

Some TV sources take a minute or two to start a channel, and many allow only a few channels at once (counting
other TVs in the house watching Live TV). A channel that hasn't started after about two and a half minutes is
left out, the others keep playing, and the TV says which one. If that keeps happening with four channels, the
source probably allows fewer.

With **Settings > Live TV > Multiview > Multiview Controls: Remote shortcuts**, the arrows still pick a channel,
and then: OK watches it full screen, Play takes its sound, Replay changes it, Fast Forward adds a channel,
Rewind removes it.

### Live TV settings

**Settings > Live TV** has five groups:

| Group | Settings |
|---|---|
| Watching | **Live TV Controls** (on-screen buttons, or buttons plus remote shortcuts: Replay = last channel, Rewind = sleep timer, Fast Forward = record); **Left/Right on a Channel** (change channel, or skip back and forward); **Channel Left/Right** (all channels or favourites only); **Start on Live TV**; **Keep Channels Open** (the server's setting, or 1–60 minutes); **Shared Channels** (on by default; needs Stingray Server). |
| Channels | **My Channels**, **Channel Groups**, **Show Adult Channels**, **Pay-per-view**, **Game Day** and how many hours ahead it looks. |
| Guide | How channels are named and shown in the guide. |
| Recording and Alerts | **Series Recordings** (what Record Series records) and **Reminders and Alerts**. |
| Multiview | **Multiview Controls** (on-screen menu or remote shortcuts) and **Multiview Presets**. |

How long the playback controls stay up is under **Settings > Playback > Playback Controls Stay Up**.

## Photos (Immich)

| Button | What it does |
|---|---|
| Up / Down | Choose an album. |
| Right or OK | Into the album's photos and videos. |
| OK | Open a photo or video full screen. |
| Left / Right (full screen) | Previous / next. |
| Play (full screen) | Slideshow (photos), or play/pause (videos). |
| \* (on an album) | Remove an album you added yourself. |
| Back | Out of the photo, then back to the albums. |

Albums come from the Stingray Server plugin on the server (an administrator adds them once, for everyone), or
from **+ Add album link** at the bottom of the album list.

## Watching episodes

- **Skip Intro / Skip Credits** buttons appear when the server knows where they are (for example with the Intro
  Skipper plugin). Settings > Playback > Media Segment Actions chooses ask, skip automatically or nothing, for
  intros, credits, recaps, previews and adverts.
- **Next Episode Countdown.** When the credits start and another episode follows, the credits shrink to the top
  corner and "Next Up in 15" counts down; at 0 the next episode plays. OK plays it now; Back keeps watching the
  credits full size. Settings > Playback > Next Episode Countdown.
- **Are you still watching?** After 90 minutes without a key press, playback stops between episodes and asks.
  Settings > Playback > Are You Still Watching Popup (0 turns it off).

## On This Day (photos)

With Immich albums shared through Stingray Server, Home has an **On This Day** row: photos and videos taken on
today's date in earlier years, marked "1 year ago", "3 years ago" and so on. OK starts a slideshow of the whole
row, with random songs from your music libraries; Left/Right move, Play pauses the slideshow, Back leaves.
Settings > Home > On This Day and Slideshow Music turn them off.

## Send to another TV (with Stingray Server)

While something plays, open the playback controls and choose **Send to another TV** (two screens and an arrow). Pick
a TV from the list (other TVs with Stingray open): it carries on there from the same point, or on the same channel,
and stops here. On a TV shared by several people, **Settings > Profile & Notices > Ask Who's Watching** shows the profiles at
every start.

## My Stats and Recently Watched

**My Stats** in the menu shows how much you watched in the last week and month, your most watched shows this month
and what you watched lately. Home has a **Recently Watched** row (Settings > Home > Recently Watched).

## Watching Now (with Stingray Server)

A **Watching Now** row at the top of Home shows what other people in the house are watching, and how far in. OK on
one:

- **Join at … min (on my own)** starts the same film or episode at the same point on your TV. Each of you watches on
  your own: pausing on one TV doesn't pause the other, and nothing changes for the other person. A live channel is
  joined like any channel open on the server, at once.
- **Ask … to watch together**: their TV asks them. Only if they accept does it open a Watch Together group at the
  point they're at, and your TV joins it; from then on pause and seek stay in step on both TVs. Offered when they're
  on a Stingray TV.

You only see titles your own account may see. **Settings > Profile & Notices > Let Others See What I'm Watching**
(on by default) hides you from everyone else's row.

## Server notices

A card in the corner says when the Jellyfin server can't be reached (and when it's back). With Stingray Server it
also says when the recordings folder is nearly full, the TV service isn't answering, or Jellyfin is about to restart
for an update. Settings > Profile & Notices > Server Notices turns them off.

**New episodes** (with Stingray Server): when an episode of a show you've been watching arrives (downloaded,
recorded or on demand), a notice says so, once, on the first of your TVs to hear: "New episode of Friends: S10E9 The
Last One", or "3 new episodes of ...". The administrator can turn these off on the plugin page.

**For administrators** (when turned on on the plugin page): alerts from Dispatcharr's Guide Watchdog and Stream Guard
(a guide source gone stale, a channel quietly playing different content), and with the night plan an **Overnight**
summary each morning (copies checked, channels re-sorted, guide refreshed).

## Apps

**Apps** in the menu shows the other apps on this Roku (Netflix, YouTube and so on) and, on a Roku TV, its
inputs. OK opens one; Stingray closes while it's open. With Stingray as the home screen (below), leaving the app
brings you back to Stingray instead of the Roku home screen.

## Stingray as the home screen (with Stingray Server)

When it's turned on for a TV (in Stingray Server's settings), Stingray replaces the Roku home screen: whenever the
Roku lands on its home screen (after being turned on, or after leaving another app), Stingray opens within a few
seconds. To reach Roku's own settings, press **Home** from Stingray: the Roku home screen then stays for 10 minutes.
On a Roku TV, set Settings > System > Power > Power on to **Home** so Stingray opens when the TV is turned on.

## Phone Remote (with Stingray Server)

**Phone Remote** in the menu shows a QR code. Scan it with your phone's camera (or open the address shown and
type the 6-digit code): the page that opens searches your libraries, and **Play** or **Open** sends a film,
episode, channel or album to this TV. The page opens on **Remote**: arrows, OK, Back, Home, Options, rewind,
play/pause, fast forward, Replay, and channel and volume (on Roku TVs), with what's playing on the TV and how far
in. **Search** switches to searching. The phone stays connected for 12 hours (the server's setting) or until you
choose **Disconnect phones**; **New code** makes a fresh one. The phone needs to reach the Jellyfin server at the
address shown. If your phone is on a different network from the TV (another Wi-Fi or VLAN), the server's admin
can set the address phones use, such as your proxy's https address, and the code will use that.

## Requests (with Seerr)

If your server links [Seerr](https://github.com/seerr-team/seerr) through Stingray Server, the menu has a
**Requests** entry. You don't sign in: Stingray asks Seerr as you, so what you may request (and how many) is
whatever Seerr allows your account.

- **Rows:** Waiting for Approval (only if Seerr lets you manage requests), My Requests, Trending, Popular
  Movies, Popular Shows, Coming Soon: Movies and Coming Soon: Shows. Each poster carries its state: Pending
  approval, Approved, Processing, Partly available, Available, Declined.
- **OK on a poster** opens its page:
  - a film: **Request**;
  - a show: **Request All Seasons**, or **Choose Seasons...** to tick seasons with OK (`[x]`), then
    **Request Ticked Seasons**. Seasons already here or already asked for show `[--]` and can't be ticked;
  - from Waiting for Approval: **Approve** or **Decline**;
  - once it has arrived: **Open in Library**;
  - not here yet: **Add to My List**. It shows at the end of your **My List** row as "Not here yet" (with its
    request state), and moves into My List properly when it arrives. OK on it opens this page again.
- **Search** also shows a row "Not in your library: request with Seerr"; OK opens the same page.

**Notices.** A card appears in the top corner for 10 seconds, over whatever you're watching, when something you
asked for arrives ("Ready to watch"), partly arrives, or is declined; and, if you approve requests, when someone
asks for something. Turn them off on a TV in Settings > Profile & Notices > Request Notices.

**Download progress.** While something you asked for downloads, its poster says "Downloading 43%", and the line
above the rows says how long is left.

If Requests says you're not in Seerr, ask whoever runs the server to import you (Seerr: Users > Import
Jellyfin Users).

### Add On Demand titles to the library (when your server allows it)

On an On Demand film or episode, **Add to library** downloads it from your TV service into your server's own
library (through Radarr or Sonarr, as if it had been requested). The button then shows how it's going: adding,
downloading, going into the library. Once it's there, the film shows in your Movies or Shows like anything else.
It's offered to administrators and to people Seerr lets request films (for films) or series (for episodes), and not
when your library already has its own copy. Downloads take turns and wait while people need the TV service's
connections, so it can take a while.

## What should I watch?

OK on **Pick something** picks again. OK on a filter changes it: movies, shows or both; genre; length;
watched or not. **Open it** (or Right, or Play) opens the pick's page, where Play starts it.

## Watch Together

Watch in sync with other Jellyfin apps (web, phones, other TVs).

1. Open **Watch Together** in the menu, then **Create a group**, or **Join** one that another app made.
2. Go back and play anything. Everyone in the group gets it, and it starts on every screen at the same time.
3. While watching, **Play/Pause** and **Left / Right** (skip 10 seconds) or **Rewind / Fast Forward**
   (30 seconds) go to the whole group.
4. **Leave the group** in Watch Together, or close Stingray.

Watch Together needs Stingray connected to the server's plain `http://` address.

## Stingray Web (with Stingray Server)

On a computer, tablet or phone, open your server's address followed by **/Stingray/** (for example
`https://jellyfin.example.com/Stingray/`) and sign in with your Jellyfin account, or with Quick Connect.

- **Home**: what others are watching (join it on your TV, or ask to Watch Together), your teams' games today, what's
  coming up to record and your reminders.
- **Guide**: the same toggle filters as on the TV (Favourites, Local, Sports, My teams, Films, News, Kids and your
  channel groups, combined), a channel search, and earlier/later. Click a programme to **Play on my TV**, watch in the
  browser, record it or the series, or have your TV remind you. Click a channel to favourite or hide it.
- **Game Day**: your teams' games for the next three days.
- **Teams & locals**: choose your teams, turn on recording them or adding their home stations, and set your ZIP code.
- **Recordings**: what's scheduled, series being recorded, and what's been recorded, with space left.
- **Requests**: search and request films and shows (when your server has Seerr).
- **Settings**: Watching Now sharing, other areas' local channels, channel groups and hidden channels. They follow
  you to your TVs.
- **On an Android phone**, there's also **Stingray for Android** (github.com/sudoicezen/stingray-android): Stingray
  Web as an app, with Jellyfin's own player, Chromecast and downloads when you watch.
- **As an app on your phone**: in Chrome on Android, open the menu and choose **Install app** (or Add to Home
  screen); on an iPhone, Safari's Share button > **Add to Home Screen**. Stingray then opens full screen with its own
  icon. (Over plain http inside the house, Chrome only offers a shortcut; through an https address it installs.)
- If the server's owner uses Wizarr and has the warning on, Home tells you a few days before your access ends (your
  TV says so too, once a day). Administrators get **Invite someone** in Settings.
- **Get the TV app**: how to put Stingray on a Roku (when your server's owner offers it). After turning on developer
  mode, the easy way is **Install on my Roku**: on a phone or computer on the same Wi-Fi as the Roku, type the
  address the Roku shows and press it; the Roku asks for its developer login (`rokudev` and the password chosen) in
  a new tab and installs. The browser may warn that the Roku's page isn't secure (Rokus only speak plain http):
  continue. The download-and-upload steps and the one-command installers are still there. Send people
  `<your server>/Stingray/Get`: they sign in and land here.

- **Networks**: every show a channel airs, or a genre or search across every channel (see Networks above).
- **Control room** (administrators): every part of the TV system on one page, each green, amber or red: Jellyfin
  and the recordings folder, Stingray Server's parts, Dispatcharr with each provider playlist (and when its
  subscription ends) and guide source, the Dispatcharr plugins, Seerr and Wizarr. **Needs you** at the top lists what
  wants attention, and the tiles have actions (refresh the guide, sort copies, check Stream Guard now...). With the
  night plan on, the **Night plan** tile has the morning summary. *How it all fits* links to a map of the pieces.
- **Guide check** (administrators): channels viewers reported with **Wrong guide?**; compare a still from the stream
  with what each guide says is on, and pick the right one. **Dismiss** clears a report.

**Play on my TV** sends to a TV signed in as you that has had Stingray open in the last ten minutes. Watching in the
browser opens Jellyfin's own web player. Adult channels show only if you've turned them on on your TV, where the PIN
is asked.

### Invite someone from the TV (administrators, with Wizarr)

When Stingray Server has Wizarr linked, administrators get **Invite someone** in the menu (Roku) or in Settings
(Android TV). Pick the kind (one person for good, a month or a week, or up to 5 people); the TV shows the link as a
QR code. Scan it with your phone's camera and text the link to the new person: it makes their account, and works for
a week.

## Your settings on every TV

With Stingray Server, your Stingray settings (layout, theme, clock, menu, Live TV and the rest)
are kept on the server. Change them on one TV and every TV you sign in to uses them; a TV picks them up when you
sign in. Without the plugin, each Roku keeps its own.

## Settings

**The first start:** the first time a profile opens Stingray on a TV, it asks four quick questions: the Home layout,
the colours, how full Home should be (everything, or just Continue Watching, Next Up and new arrivals), and, when the
server has Live TV, whether you watch it (No hides Live TV and Recordings from the menu). Each starts on the current
choice, marked (now), so OK keeps it; Back on the first question skips the rest. **Settings > Look > Set Up Again**
asks them again.

Six sections, each a short list; the rarely needed ones are kept inside them (**Look > Colours (advanced)**,
**Playback > Advanced**).

| Section | What's in it |
|---|---|
| Look | **Theme** (thirteen built in, Custom, and any you download), **Custom Theme Colour**, **Get More Themes** (community themes with a preview), **Home Layout** (Estuary, Estuary Right, Embuary, Arctic, Aeon Nox or Bingie; every layout has the spotlight), **Menu Size**, **Background Artwork**, the clock, **Screensaver** and its delay, **Theme Music**, **Slideshow Music**, and Colours (advanced). |
| Home | **Customise Menu** (OK shows or hides an entry; Play picks it up, Up / Down moves it, Play or OK puts it down), **Recently Watched**, **Because You Watched**, **On This Day**, **On Demand in New Arrivals** (with Stingray Server: films and series from your TV service in the new-arrivals rows, off by default; see [ON-DEMAND.md](ON-DEMAND.md)), Home Rows, the Favorites row and Next Up. |
| Libraries | Poster shape, titles and columns in library grids, filters, TV show lists, and what details pages show. |
| Playback | **Next Episode Countdown**, Are You Still Watching, **Playback Controls Stay Up**, **Media Segment Actions** (skip intros and the like), Cinema Mode, **Night Mode**, **Lower Quality When Buffering**, subtitles, and **Advanced** (direct play, transcoding, bitrate, resolution, codecs: leave these unless a video won't play). |
| Live TV | See [Live TV settings](#live-tv-settings). |
| Profile & Notices | **Update Stingray** (from your Jellyfin server, with Stingray Server: the TV's developer password is asked once and kept on this TV; Stingray also offers a new version when it starts), **Profile PIN** (a 4-digit PIN asked when switching to your profile; kept on this Roku only), **Ask Who's Watching**, Remember Me, Confirm Exit, **Request Notices**, **Server Notices** and the What's New pop-up. |

**Switch User** in the menu goes back to the user list. A profile with a PIN asks for it.

The version number at the bottom of Settings opens **What's New**.
