# Changelog

## 0.20.109 / Stingray Server 0.58.1

- **Get page: a GitHub route for Android TV.** On some networks Downloader on a Google TV never reaches a server at
  home (it sits on "Connecting…"), even when the TV itself can. The Get page now says so and gives the GitHub
  address to type instead: the same app, and it still updates itself from your server afterwards.
- **Install links answer size checks.** The server's install links (`/tv`, the Android app and the Roku app) refused
  the quick "how big is it?" request some download apps make before fetching. They answer it now.
- The Roku app itself is unchanged in this release.

## 0.20.108 / Stingray Server 0.58.0

- **Stations are real Live TV channels.** Stingray Server adds your stations to Jellyfin's Live TV as a tuner of their
  own ("<server> Stations") with a full programme guide (titles, episode numbers, summaries, pictures, ratings), so
  they appear in the guide in every Jellyfin app, Jellyfin's web page included, numbered where you put them. Tuning one
  joins the programme on now at the right point and runs on into the next, like a TV channel: each programme is
  encoded to the same shape with the server's own encoder (from its transcoding settings), and it uses no tuner.
  Turning stations off takes them out of Live TV again.
- **Kept apart from TV:** stations stay out of search and out of the recommended-programme lists (On Now, Tonight),
  and can't be recorded (everything on them is already in the library). Enforced on the server, for every app.
- **Guide filters:** **Stations** shows only the server's stations; **No stations** shows live TV without them.
- The **On Your Stations** row on Home is gone: stations live in the guide now.
- A **rating cut-off** on the Stations tab keeps stations that can play anything above it off the guide (Live TV
  channels are shown to everyone allowed Live TV, so per-person limits can't apply).
- On the TV, a station's programmes don't offer **Record**.
- Fixed: **changing channels quickly could trip the TV service's "too many streams" card.** Stingray Scanner
  (0.3.1) now steps aside while anyone is changing channels: no background stream test starts until channels have
  been left alone for two minutes, and a test already running stops the moment someone tunes or the TV service's
  streams fill up (it only counts as "couldn't tell"). Stingray Server leaves a three-second gap between closing a
  channel and opening the next (the TV service counts a closed connection for a moment), and opens the next channel
  ahead of time only with two streams still spare.
- Fixed: choosing **Adult channels** in the guide's filters went straight back to all channels. It now stays on for
  the visit (it still isn't remembered, so the PIN is asked for again next time).
- Requires **Stingray Server 0.58.0**.

## 0.20.107 / Stingray Server 0.57.1

- **Station suggestions that don't copy your live channels.** Suggestions now start with what only your own library
  can do: **Haven't Seen It** (films and shows nobody on the server has played yet), **Just Added**, **The Best of**
  your server (the top tenth by rating), **Franchise Night** (one film series after another, each in order),
  **Binge Day** (one show back to back all day, a different one each day) and **Spotlight** (one director's or
  actor's films after another). Then a few genre stations, films and episodes together (TV's "Sci-Fi & Fantasy" and
  films' "Science Fiction" are one station). A network your live line-up already carries gets no station of its
  own, and suggestions stop at ten, seasonal ones aside.
- **Station numbers clear of your live channels.** The Stations tab shows which numbers your live TV uses, whether
  your stations' range is clear, and a free range with **Use this range**, which moves your stations there in one
  press. Suggested stations skip any number a live channel or a saved station has.
- **Outage cards (Stingray Scanner 0.3.0).** Some sources play the provider's "channel temporarily unavailable" card
  instead of the channel: smooth video with silent audio, so nothing that watches for stalls noticed it. The scanner
  now looks at the last seconds of every channel being watched, straight from Dispatcharr's buffer (no tuner), every
  20 seconds: silent audio over a picture that doesn't change, twice in a row, is a card. It switches the channel to
  its next source (passing over sources that showed a card lately), and the card source is re-checked on a free
  tuner and moved behind the channel's other sources once confirmed. If every source shows the card, the provider has
  the channel down and it stops trying. Switching away works even in Dry run; reordering follows Dry run.
- Fixed: when a channel's source stalled, **Stingray Server switched to the next source on top of Dispatcharr's own
  switch**, skipping a good backup. It now checks which source Dispatcharr is playing and leaves the switching to it
  when it has already moved (or is about to).
- Harry Potter in November and December reaches other stations only as evening slip-ins (never at random during the
  day), and can slip onto the same station again after four days.
- The guide's **Local** filter is now called **My local TV**.
- Saved stations replan once from the programme on now, since stations gained new rules.
- Requires **Stingray Server 0.57.1** for the new suggestions.

## 0.20.106 / Stingray Server 0.56.0

- New: **Stations, TV channels made from your own films and shows.** Off until the server's owner turns them on
  (Stingray Server, Stations tab). The server suggests stations your library can fill, named after your server
  ("Thor Laughs", "Thor Fright Night", "Thor Rewind '80s"), and plans each one a few days ahead like a network:
  family-rated titles in the morning, reruns in the day, short episodes in pairs in the early evening, the station's
  best-rated titles in prime time, comedy and films late, repeats overnight. Shows play in order; films don't repeat
  on a station within 14 days. Only files on the server play, never on-demand links that would use a tuner.
- **Time of year:** regular stations mix in seasonal titles as a small share that builds towards the day (horror and
  Halloween films in October; Christmas films from the day after Thanksgiving to December 26, Die Hard included; a
  little for Thanksgiving and Valentine's), and seasonal stations come on in their season. A station's rules always
  win: a kids station never gets horror.
- **Harry Potter, every November and December:** on any server with Harry Potter films or shows, a Harry Potter
  station plays them in order from November 1 to December 31, and now and then in the evening they slip onto the
  stations they fit (never a horror station). This is built in.
- On the TV: an **On Your Stations** row on Home shows each station's number, name and what is on; picking one
  joins it partway through, and it moves on to the next programme when one ends. Watching a station marks nothing
  watched and changes no resume points.
- Stations follow a time zone set on the Stations tab (filled in from the browser), since Jellyfin in Docker often
  runs on UTC.
- Requires **Stingray Server 0.56.0**.

## 0.20.105

- Fixed: on Home, **On Now and Game Day showed empty boxes for some games.** Many sports feeds have no picture for
  the game, and some of their channels have no logo either. A programme whose picture is missing or won't load now
  shows its channel's logo, and when there's no logo, the game's name written on the card ("Baylor Bears vs.
  Missouri Tigers"), in smaller type on the narrow cards.

## 0.20.104

- New: **library filters stack.** The filter screen kept only one kind of filter: ticking a year wiped the genre you
  had ticked. Now genre, decade, year, parental rating, tags, features and one of Played / Unplayed / Resumable /
  Favorites all apply together ("a comedy from 1990 rated PG-13"). Each list shows how many are ticked, the Filter
  button says how many filters are on, there's one chip per filter above the library, and **All** clears them all.
- New: **several genres mean every one of them.** The server reads two genres as "either", so Comedy + Action used
  to show nearly everything. Stingray now keeps only titles carrying every genre ticked; the new genre rule entry
  under Genres switches to "any ticked". Works with any server version.
- New: a **Decades** list (1970s, 1980s...), so a decade is one tick instead of ten.
- Filter chips widen to fit their words.

## 0.20.103 / Stingray Server 0.54.3

- Fixed (server): a live channel whose source changed picture size partway through (Paramount dropped from 1080p to
  720p after an 11-second stall) left Rokus drawing at the old size: zoomed in and stuck in the top-left corner,
  until you backed out and reopened the channel. The server passes the picture through unchanged, so nothing told
  the TV. Its live watchdog now checks each segment's picture size, and when it changes it restarts the copy with a
  break in the playlist that the TV resets on. This doesn't count as a failing feed, so it never triggers a switch
  to a backup source. No changes to the Roku app.
- Requires **Stingray Server 0.54.3**.

## 0.20.102

- New: **Rail, a home layout with a slim strip of icons down the left**, now the default for anyone who hasn't
  picked a layout. Press Left to open it with names; the page behind steps back while it's open. The rows get the
  whole screen width. The menu is shorter: Live TV's screens (Guide, Recordings, Tonight, Sports, Networks,
  Multiview) sit under one **Live TV** entry, which shows the live rows while highlighted, and collections,
  playlists, photos, on-demand and the extras sit under **More**. Every other layout is still in
  Settings > Look > Home Layout, and a layout you already chose stays.
- Fixed: on Home, moving right along **On Now, Game Day, Tuned In or Pay-per-view** slid the highlight off the
  screen and blanked the pictures. Those rows mixed tile widths, which Roku only supports with wrap-around rows.
  Every tile in a row is now one width; channel logos keep their shape inside it.

## 0.20.101

- New (server owners): **Stingray for Google TV, Android TV and Fire TV is easy to install from your server.**
  Stingray Server now hands out the Android app as well as the Roku one (the newest from GitHub, kept on the server),
  and Stingray Web's **Get the TV app** tab has a new section that walks you through it: install the free
  **Downloader** app on the TV, type your server's address followed by **/tv** (for example `192.168.1.4:8096/tv`),
  press Install. It finds your server on the Wi-Fi by itself and signs in with Quick Connect.
- New: **Stingray for Android TV updates itself** (from version 0.5.0): when your server has a newer one, the app
  offers it as it starts; press Update and confirm. The plugin page lists the Android TVs it has seen and which need
  the update.
- The Roku app itself is unchanged in this version.
- Requires **Stingray Server 0.54.2**.

## 0.20.100

- Fixed: a news channel could vanish from the guide's **News** filter for the day when its guide called a programme
  something else (CNN's New Year's Eve special is a "Special"). The **Sports**, **Films**, **Kids** and **News**
  filters now include the channels in those groups, as well as whatever is airing that kind of programme.
- Fixed: **guide previews are lighter on your TV service**. A previewed channel now closes 30 seconds after you move
  on (it used to stay open for the full keep-open time, 5 minutes by default, so hovering down the guide could hold
  every stream), the next channel isn't opened ahead for a preview, and a preview never takes the last free stream or
  someone else's stream, so another TV or app can always tune.
- New (server owners): the control room in Stingray Web shows **Teamarr**, if you use it for sports game channels:
  whether its last run worked, when it last ran, how many game channels it made and how many of your provider's game
  streams it matched. It's found through Teamarr's guide feed in Dispatcharr, so there's nothing to set up.
- Fixed: **Bad picture** now also restarts this TV's player at the live point, a few seconds after the server has
  switched feed. If the sound had drifted out of step with the picture, the player used to keep that timing across
  the server's restart, so only leaving the channel and coming back fixed it.
- Fixed: What's New was empty for 0.20.99.
- Requires **Stingray Server 0.54.1**.

## 0.20.99

- New: the guide's **preview skips buffered channels**. A channel that plays through a delay buffer takes about
  half a minute to start, so resting on it no longer holds a stream to show nothing; other channels preview as
  before.
- New (server owners): **Stingray Scanner** for Dispatcharr now **learns from what people watch**. When a
  channel's source struggles in front of a viewer, it's quietly re-tested on a spare tuner, and if the problem
  comes back it's moved behind the channel's other sources, so the next viewer gets a working one. It never acts
  during an internet or provider outage, so a lapsed subscription can't cost you channels. Its checks now also
  catch a frozen picture, and it measures stutter properly (a stream's opening burst used to hide it).
  Stingray Line-up's sort keeps those sources at the back. Starts in dry run.
- Requires **Stingray Server 0.54.0**.

## 0.20.98

- New: **Tonight**, a new menu item under Live TV. It shows what's on across your channels this evening, grouped into
  **Movies, Sports, News, Kids** and **More tonight**, one tile per programme (the same film mirrored on several
  channels collapses to its soonest showing). Press **OK** to watch something on now, or to set a reminder for one
  still to come. Early in the day it previews 7–11pm; late at night it shows what's on for the next few hours.
- New: **Close Game Alerts**. When a game of one of your teams (My Teams) is **close in the final minutes** — a
  one-score game late on — a corner card invites you to jump in and watch the finish. It clears itself after 15
  seconds, and **OK** takes you straight to the channel. Each person can switch it off in **Settings > Profile &
  Notices**; it uses the same public sports scoreboard as the live scores, so it needs those left on by the owner.
- Requires **Stingray Server 0.53.0**.

## 0.20.97

- New: **Live scores on the Sports screen**. A game that's on now shows its running score and the clock (for example
  **Halftime · LOU 17 · AUB 24**), and a finished one shows the final. Scores come from a public sports scoreboard, so
  no sign-in and none of your data leaves. If you're catching up and don't want it spoiled, turn on **Hide scores (no
  spoilers)** (Settings > Live TV) to show only LIVE — for you, on every TV. The server owner can turn scores off for
  everyone (Stingray Server > Live TV). Covers the NFL, NBA, NHL, MLB, and college football and basketball.
- Needs Stingray Server 0.52.0, which fetches the scores and matches them to the games in your guide.

## 0.20.96

- New: **Sports**. A screen in the menu (under Live TV) that gathers the games worth watching: your teams' games **on
  now** and **coming up**, and **every sport on now** across your channels. Each game shows its channel and whether it's
  live; OK watches a live game, or sets a reminder for one still to come. Games mirrored on regional feeds or re-aired
  later collapse to a single tile, and real games come before studio shows. Add your teams in Settings > Live TV > My
  Teams to see the first two rows.
- Needs Stingray Server 0.51.0, which gathers the games and offers the Sports screen to TVs.

## 0.20.95

- New: **Backup feeds**. When a live channel's picture keeps breaking up or stops and restarting it doesn't bring it
  back, its source has died — so Stingray Server now asks your TV service to switch that channel to a backup feed and
  carries on, with no one watching having to lift a finger. It waits for a couple of failed restarts first, so a passing
  blip never sets it off, and never switches one channel more than once every 45 seconds. The household check (Stingray
  Server > Check) flags any channel that keeps falling back on a backup, so you can reorder or replace its sources. The
  server owner can turn it off under Stingray Server > Live TV.
- Needs Stingray Server 0.50.0, which switches a dead channel to a backup feed on its own.

## 0.20.94

- Fixed: on Roku TVs, tuning a channel from its guide preview opened full screen and then, a second or two later,
  shrank the picture into a small corner, muted. After tuning, the guide (still loaded behind the player) was
  restarting the preview, and that second live video pushed the full player into a picture-in-picture corner. The
  preview now never runs while a channel is playing over the guide, so the picture stays full screen.

## 0.20.93

- Fixed (properly this time): on some Roku TVs, tuning a channel straight from its guide preview opened full screen for
  a moment and then shrank the picture into a small top-left corner, muted. Those TVs put a second live video into a
  picture-in-picture window, and stopping the preview wasn't enough to free the slot. The guide now fully removes the
  preview's video before the full player opens, so the channel opens full screen and stays there on every TV.

## 0.20.92

- Fixed: tuning a channel straight from its guide preview could, on some TVs, open full screen for a moment and then
  shrink the picture into a corner with no sound. The guide now waits for the preview to let go of the video before the
  full player takes over, so the channel opens full screen and stays there.

## 0.20.91

- New: **Guide preview**. Resting on a channel in the guide for a moment plays it, **muted, in a small corner
  window**, so you can see what's on before you tune. It opens a stream each time, so it waits for the highlight to
  settle (about a second and a half) before starting, shows only one at a time, and never runs while you're picking a
  channel for Multiview or watching one with the guide over it. Each person has a **Guide Preview** switch (Settings >
  Live TV), and the server owner can turn it off for everyone (Stingray Server > Live TV). On by default.
- Needs Stingray Server 0.49.0, which offers the preview to TVs and lets the owner turn it off for the household.

## 0.20.90

- New: a **Recent Channels** row on the Home screen — the live channels you watched most recently on this TV, newest
  first, each showing what's on it now. One press jumps straight back to a channel. The row is kept on each TV (like
  the last-channel button), and hides itself until you've watched a channel. This pairs with the Favourites filter in
  the guide and the last-channel button already in the player.

## 0.20.89

- Changed: reminders, keyword alerts and your teams' game alerts no longer open a box in the middle of the screen that
  stays until you clear it. They now appear as a small card in the top corner, like the other notices, and clear
  themselves after 15 seconds. Press OK on one to open it and read it in full, then Watch now or Clear. They come one at
  a time, and each card's 15 seconds only starts once it reaches the screen. During full-screen video the card stays out
  of the way and never takes the remote.
- New: each kind of alert has its own on/off switch, per person, under Settings > Profile & Notices — Team Alerts,
  Keyword Alerts and Reminders, alongside the existing Server and Request notices.
- Needs Stingray Server 0.48.0, which tells the TV a team's game alert apart from a keyword alert so the two can be
  turned on and off on their own.

## 0.20.88

- Smoother home-screen scrolling: the spotlight darkens its backdrop by tinting the image itself instead of drawing a
  separate shaded layer over it, so the graphics chip blends one less full-screen layer on every frame. Measured about
  2 frames per second faster scrolling the home rows, with no change to how it looks.

## 0.20.87

- Changed: the home screen's spotlight fetches only what it shows (plot, genres, running time, ratings), about 1 KB
  instead of 30 KB, and only once the highlight rests on an item instead of for every item passed. Background work
  while scrolling waits on the screen about 45% less; the plot appears a moment after the highlight stops.
- Changed: each request to the server reads the server's address once instead of twice.
- Correction to 0.20.86: its note said scrolling freezes less. That was measured wrongly (start-up was counted in);
  0.20.86's gains are in loading the home screen, not in scrolling it.

## 0.20.86

- Faster home screen. Continue Watching appears about 4 seconds after starting Stingray instead of 15, and the
  screen freezes less while rows load and while scrolling them:
  - Each tile draws in less than half the time: it reads your settings and the item's details once instead of up
    to sixteen times.
  - The home rows' items are prepared without waiting for the screen, so a busy screen holds up the rows far less
    (and the start-up errors that can leave a row missing happen much less often).
  - Every request to the server does less work to build its address and sign-in details.
  - The guide's channel list no longer checks the "favourites at the top" setting once per channel.
- Changed: Continue Watching shows the 40 most recent titles (it had no limit; a long list took half a second to
  draw).

## 0.20.85

- Changed back: the TV guide loads its programmes the way it did in 0.20.83. Measured on a TV, 0.20.84's compact
  feed was no faster (the time goes on building the guide, not the download).

## 0.20.84 / Stingray Server 0.47.0

- Faster TV guide again (with Stingray Server 0.47.0): the guide's programmes come from Stingray Server as compact
  rows (field names once, then values) instead of one full record each, so there's much less for the TV to read.
  Older servers keep working as before.
- Changed: Stingray Line-up 0.4.1 sorts copies more carefully: a copy that claims HD but carries almost no picture (a
  still card) goes below real copies, and the copy a channel starts on only changes when another is clearly better
  (a sharper picture, smoother motion, or over 20% more bitrate), so channels don't reshuffle over small differences.
- Docs: the user guide covers the grouped menu, Networks, Wishlists, the control room, Guide check and the
  administrators' notices.

## 0.20.83 / Stingray Server 0.46.0

- New: the **night plan** (off until the server's owner ticks it, on the plugin page under Dispatcharr). With IPTV
  Checker in Dispatcharr: while its nightly copy check runs, Stingray Server stops it if viewers and recordings
  leave no spare provider line (it carries on the next night); when the check ends, Stingray Line-up sorts each
  channel's copies by the fresh results and Jellyfin's guide is refreshed.
- New: the **morning summary**: what the night did (copies checked, working and dead, channels re-sorted, guide
  refreshed, anything Stream Guard flagged), as a tile in the control room and a notice on administrators' TVs.
- New: **How it all fits** (docs/stingray/HOW-IT-FITS.md): a map of the pieces and how they connect, linked from the
  control room.

## 0.20.82 / Stingray Server 0.45.1

- Fixed: the control room no longer reports Dispatcharr's own built-in "custom" playlist (where streams added by
  hand go, with nothing to fetch) as failing.

## 0.20.81 / Stingray Server 0.45.0

- New: the **control room** in Stingray Web (administrators). Every part of the TV system on one page, each as a
  tile that's green, amber or red: Jellyfin and the recordings folder; Stingray Server, guide sync, Wrong guide?
  reports, alerts, Wishlists and the episode guard; Dispatcharr and its streams in use; each provider playlist
  (with when its subscription ends, amber three weeks ahead); every guide source; the Dispatcharr plugins (Stingray
  Line-up and Events, IPTV Checker, EPG Janitor, Guide Watchdog, Stream Guard, Title Swapper, reservoarr, Underfed
  and others) with their own status; Seerr and Wizarr. A "Needs you" list at the top, and actions on the tiles:
  refresh the guide, preview Line-up, sort copies, check Stream Guard or Guide Watchdog now, IPTV Checker's last
  results. Refreshes every minute.
- Fixed: in Stingray Web, a page still loading when you opened another could draw over the new page.

## 0.20.80

- Faster TV guide. Measured on a Roku Premiere+ with about 300 channels: the guide appears in about 1.9 s (was
  2.4 s), every channel's next six hours are in by about 5 s (twelve hours took about 9 s), and it no longer
  freezes for a moment every second or two while it loads, so scrolling stays smooth. Programmes are made about
  twice as fast, go into the guide a few hundred at a time between frames, the guide fills further ahead only
  while you pause, and the hidden-channel check runs while the channel list downloads.

## 0.20.79

- Fixed: moving up or down the side menu could take extra presses at a group heading (Live TV, Library, On
  Demand). Headings are no longer entries the highlight steps over: each sits above its group's first entry, so
  every press moves exactly one entry, however fast.

## 0.20.78 / Stingray Server 0.44.0

- New: **Dispatcharr's watchers on the TV** (off until the server's owner ticks it, on the plugin page under
  Dispatcharr). When Dispatcharr has the Guide Watchdog or Stream Guard plugin, their alerts show as notices on
  administrators' TVs: a guide source gone stale or running out of listings, channels quietly playing different
  content after a provider refresh. Stingray Server adds itself to Guide Watchdog's notification addresses and
  reads Stream Guard's last report every half hour.

## 0.20.77

- Changed: **the menu is in groups.** Live TV (the guide, Recordings, Networks, Multiview), Library (films, shows,
  collections, playlists, My List, Photos) and On Demand (the TV service's on-demand libraries as one entry, and
  Requests) each have a heading in the side menu; the highlight steps over headings. The extras used now and then
  (Apps, What should I watch?, My Stats, Watch Together, Phone Remote, Invite someone, Switch User) are under
  **More**, and the two photo entries are one **Photos**. Folded entries open a short list. Customise Menu still
  orders and hides entries, within their groups.

## 0.20.76 / Stingray Server 0.43.1

- Fixed: My Local Channels no longer changes a station's guide when it already has a listing named for the station
  (for example one chosen in Guide check), which could move it to a listing that no longer gets programmes.
- Fixed: a regional news channel only takes a guide named for it, never another city's guessed by Dispatcharr; one
  with no listing of its own goes without rather than showing the wrong programmes.

## 0.20.75 / Stingray Server 0.43.0

- New: **regional news** in My Local Channels (off until the server's owner ticks it, on the plugin page under Local
  channels). With someone's ZIP code, the area's regional news channels join its local stations when the TV
  service carries them: a city's CBS News, FOX LOCAL or NBC News stream, Spectrum News, News 12, Local Now. They go
  in the Locals line-up with a guide where one is found, and like local stations each person only sees their own
  area's.
- New: Stingray Line-up 0.4.0 (the Dispatcharr plugin) **sorts each channel's copies by quality**: working copies
  with the sharpest picture first (then frame rate and bitrate), copies found dead last, nothing removed. It reads
  what Dispatcharr and IPTV Checker have measured; until every copy of a channel is measured only dead copies move.
  A button, and an option to sort after every provider refresh; Undo puts the old order back.

## 0.20.74 / Stingray Server 0.42.2

- Fixed: a genre or search across every channel (Networks) could miss shows when the guide holds more than about
  40,000 programmes; Wishlists could too. Jellyfin now narrows the guide by the genre or a word first.
- Fixed: Networks leaves out the "Coming up" placeholder listings of event channels.
- Changed: on the TV, the Networks menu entry says what it's for, and the Options hint on a genre page sits at the top.

## 0.20.73 / Stingray Server 0.42.1

- Changed: the plugin page's Wishlists settings have their own heading on the Live TV tab, after Series recordings.

## 0.20.72 / Stingray Server 0.42.0

- New: **Wishlists** (off until the server's owner turns them on, on the plugin page). Ask for anything matching a
  genre, words, or both, on one channel or any, to be recorded automatically: for example new Anime, or anything
  with "Dragon Ball". Stingray Server checks the guide every half hour and records each match once, skipping what's
  already set to record; the owner limits how many Wishlists each person has and how many recordings each sets up.
  In Stingray Web: "Record these automatically" on a genre or search in Networks (or a network with a genre picked),
  and your Wishlists under Recordings. On the TV: Options (*) on a genre in Networks.

## 0.20.71 / Stingray Server 0.41.0

- New: **Networks** (on the TV, in the menu; and in Stingray Web). Pick a network to see every show it airs in the
  next two weeks as posters, with genres, the next airing, new episodes and what's already being recorded; filter by
  genre; or look across every channel by genre (Anime, Comedy, Documentary...) or by words on the web. Each show:
  record new episodes, record episodes you don't have, record the next airing, remind me, or watch it if it's on.
- Stingray Server: the guide grouped into shows (Stingray/Shows), for Networks and, next, Wishlists.

## 0.20.70

- New: Stingray Line-up 0.3.0 (the Dispatcharr plugin) moves channels to Schedules Direct when it has them
  ("Use Schedules Direct when it has the channel", on by default): more days of listings, genres and artwork.
  Guides chosen by hand in Guide check are never changed. The catalogue knows more of Schedules Direct's
  station names.

## 0.20.69

- Fixed: Stingray Line-up 0.2.2 (the Dispatcharr plugin). After Apply, some new channels could stay without
  programmes until the next scheduled guide refresh; Apply now loads every guide it assigned once its changes are saved.

## 0.20.68 / Stingray Server 0.40.1

- Stingray Line-up 0.2.1 (the Dispatcharr plugin): channels get their guide's logo (a West feed without one borrows
  its East channel's), and **Fix logos** fills in missing logos and replaces logos left from a guide a channel no
  longer uses; choosing a guide in Guide check changes the logo too. Undo puts the old logos back.
- Changed: Stingray Server's line-up watch also notices new channel logos, so Jellyfin shows them within minutes.

## 0.20.67 / Stingray Server 0.40.0

- New: **Wrong guide?** When a channel's guide doesn't match what's on, viewers press Wrong guide? among the player's
  buttons on the TV, and the server keeps the report. The administrator opens **Guide check** in Stingray Web: a still
  from the stream beside every guide that could fit the channel (East and West, each guide source), each with what it
  says is on now and next, and picks the one that matches; the guide follows within minutes. Any channel can be checked,
  reported or not; adult channels never get a still. Needs Dispatcharr and Stingray Line-up 0.2.0 there.
- Stingray Line-up 0.2.0 (the Dispatcharr plugin): the guide check's two actions, and Canadian guides among the
  candidates (providers sometimes pass Canadian feeds off as US ones).

## 0.20.66

- New: **Stingray Line-up**, a second Dispatcharr plugin (StingrayLineup.zip on the release). It builds a tidy line-up
  of US networks from your provider's streams in one press: one channel per network, numbered by category, every copy
  behind it, the right guide, optional West coast feeds as their own channels, and current names for renamed
  networks. It tidies channels you already have, says which networks your provider doesn't offer, and Undo takes it
  all back. See dispatcharr/README.md.

## 0.20.65 / Stingray Server 0.39.1

- Fixed: Jellyfin tags a channel "Kids" by itself whenever any programme in its guide is marked as children's (news
  and film channels included), so a "Kids" group listed most channels, and hiding it hid them. Stingray now leaves that
  tag out of Channel Groups and the guide's groups, and never hides channels by it (Stingray for Android TV 0.2.1 and
  Stingray Web too). The Kids filter, which goes by the programmes, is unchanged. Use another name, such as Kids &
  Family, for a children's group of your own.

## 0.20.64 / Stingray Server 0.39.0

- Changed: **Keep Jellyfin's guide in step with Dispatcharr** (plugin page, Live TV tab; it was "Refresh Jellyfin's
  guide when Dispatcharr's guide changes", and stays on). Stingray Server now also notices when Dispatcharr's line-up
  changes (channels added, removed, renumbered, renamed, moved to another group or line-up), and refreshes Jellyfin's
  guide at most every fifteen minutes instead of once an hour, so new numbers and channels show within minutes. The
  plugin page says when it last refreshed and why ("line-up changed: 3 renumbered").
- New: **Let Dispatcharr say straight away when it has refreshed** (off by default). Stingray Server adds a webhook to
  Dispatcharr's Connect settings for EPG Refreshed and M3U Refreshed, pointing back at itself with a secret, and keeps
  it up to date; turning it off removes it. It works out the address Dispatcharr reaches it at, or takes one you give.

## 0.20.63 / Stingray Server 0.38.0

- New: **Also tag each channel with its group** (plugin page, Live TV tab, Channel tags). Each channel also gets the
  group it has in its tuner's playlist (in Dispatcharr, the channel's group) as a tag, and the tag follows the channel
  when it moves to another group. Groups such as News, Sports or Kids & Family then become the groups people filter by
  in the guide and choose under Channel Groups, without a Jellyfin tuner per group. Adult channels never get their
  group as a tag. Off by default.

## 0.20.62

- Fixed: Stingray Events 0.1.5 (the Dispatcharr plugin). An event channel whose name gives no time (often an event
  that's over, with the name left behind) was listed as on all day, so the guide said something was on while the
  channel had nothing. Those now read "Time not listed: …" and are kept out of On Now and the sports rows. Times
  written as a bare 24-hour clock ("15.00", "20:00 Team vs Team", "16.15") are now read, so those events show at
  their time. Update by copying the new `stingray_events` folder over the old one, as before.

## 0.20.61 / Stingray Server 0.37.11

- Changed: **Send to another TV** and **Play on my TV** reach your own TVs from anywhere, but other people's TVs only
  from a device on the home network. Before, anyone signed in, wherever they were, could see every Stingray TV in use
  and send something to it. The list also no longer shows what someone is watching if they've turned off "Let others
  see what I'm watching".
- New: **Stingray for Android TV 0.2.0** (github.com/sudoicezen/stingray-androidtv): guide filters as toggles, hidden
  channels, the guide's channel menu, Play on my TV and hand-off, reminders and alerts, and Invite someone.

## 0.20.60 / Stingray Server 0.37.10

- Fixed: Multiview's menu could be wider than the screen, hiding its last option (Exit, after Save). It now shrinks
  to fit.
- New: **Only at home** for Multiview (plugin page, Live TV tab). Multiview and picture in picture are then only
  offered to devices on the server's home network (Jellyfin's LAN networks); elsewhere Stingray doesn't show them and
  the server refuses them.
- New: the server's owner can turn **Stingray Web** off (plugin page, Web tab). Its address then says it's turned
  off, the phone app opens Jellyfin's own web app, and the Get Stingray page goes with it (the one-command installer's
  download stays).
- Changed: the plugin page has a Users tab for Wizarr and new-account settings (they showed on every tab before), and
  Stingray Web and the Get Stingray page moved from the TVs tab to the Web tab.

## 0.20.59 / Stingray Server 0.37.9

- Changed: in Multiview and picture in picture, Stingray Server now sends every channel's sound alongside the
  picture as its own soundtrack. Choosing Sound on another channel switches soundtracks on the TV straight away; the
  picture keeps playing and no longer reloads. If a channel has no sound at all, or a TV doesn't list the
  soundtracks, the sound changes the way it did before.

## 0.20.58 / Stingray Server 0.37.8

- Changed: on phones, upright tablets and narrow browser windows (including the Android phone app), Stingray Web's
  menu no longer fills the top of the screen. A menu button at the top left slides it in down the left side; it
  closes when you choose a page, tap outside it or press Escape. The page's name shows beside the button, and Sign
  out sits at the bottom of the menu. Wide screens keep the menu along the top.

## 0.20.57 / Stingray Server 0.37.7

- New: **Stingray for Android** phones and tablets (github.com/sudoicezen/stingray-android): Stingray Web as an app,
  with Jellyfin's native player, Chromecast and downloads when you watch.
- Changed: Stingray Web shares its sign-in with Jellyfin's web player on the same address, so **Watch in the
  browser** no longer asks you to sign in again (and signing out of Stingray Web signs it out too). Inside the phone
  app, watching opens in the app ("Watch here").

## 0.20.56 / Stingray Server 0.37.6

- New: **Invite someone** in the Roku menu for administrators (with Wizarr linked in Stingray Server): pick one
  person for good, a month or a week, or up to 5 people; the TV shows the invitation link as a QR code to scan with a
  phone and text to the new person. (Also in Stingray for Android TV's Settings.)
- New: **Stingray Web installs as an app** on phones and computers: its own icon, full screen, a single swipeable
  menu row on phones. Chrome: Install app; iPhone Safari: Add to Home Screen. Installing needs an https address.

## 0.20.55 / Stingray Server 0.37.5

- New (optional): **Wizarr** link on the plugin page (address, API key, test). With it:
  - **Warn people before their access ends** (off until ticked): a notice on their TVs once a day and in Stingray Web,
    a set number of days before Wizarr ends their access.
  - **Invite someone** in Stingray Web's Settings for administrators: makes a Wizarr invitation and shows the link.
  - A ready-made **"Get Stingray" step** to paste into Wizarr's guest wizard, so invited people land on Get the TV app.
- New (optional): **New accounts** get your defaults (off until ticked): adult channels blocked, Live TV allowed,
  Watching Now sharing on or off. For accounts made by Wizarr or by hand from then on.

## 0.20.54 / Stingray Server 0.37.4

- New: **Play on my TV** (Stingray Web) and hand-off between TVs also reach **Stingray for Android TV**, the new
  Google TV / Android TV / Fire TV app (github.com/sudoicezen/stingray-androidtv).
- Fixed: after an update, Stingray Web could show the previous version's page until the browser was refreshed by
  hand. Its files now carry the version in their address.

## 0.20.53 / Stingray Server 0.37.3

- New: **Install on my Roku** in Stingray Web's Get the TV app tab. On a phone or computer on the same Wi-Fi as the
  Roku (in developer mode), type the Roku's address and press it: the page fetches this server's Stingray and hands
  it to the Roku's own installer, which asks for its developer login in a new tab. No download or upload by hand;
  those steps and the one-command installers are still there.

## 0.20.52 / Stingray Server 0.37.2

- Fixed: just after the server restarted, Stingray Web's Get the TV app tab could say the server had no copy of
  Stingray to hand out, until something else asked GitHub for the newest version. The tab now asks itself.

## 0.20.51 / Stingray Server 0.37.1

- Changed: **Stingray Web** is now at the shorter `<your server>/Stingray/`. The first address,
  `/Stingray/Companion/`, takes you there.
- Changed: the Get Stingray page is now Stingray Web's **Get the TV app** tab, behind sign-in. The link to send
  people stays `<your server>/Stingray/Get`: they sign in and land on the tab. The download stays open, so the
  one-command installer keeps working.

## 0.20.50 / Stingray Server 0.37.0

- New (Stingray Server): **Stingray Web**, companion pages at `<your server>/Stingray/Companion/`. Sign in with your
  Jellyfin account (or Quick Connect) for Home (Watching Now with Join and Watch Together, your teams' games, coming
  recordings, reminders), the **Guide** with the same toggle filters as the TV, programme actions (**Play on my TV**,
  watch in the browser, record, record series, remind me), channel favourite and hide, **Game Day**, **Teams &
  locals**, **Recordings** (scheduled, series, recorded, space), **Requests** and **Settings** that follow you to
  your TVs. Linked from the plugin settings page and the Get Stingray page.

## 0.20.49

- Changed: the guide's filters (Options > Filter, and Play in the guide over the picture) are **on/off toggles**.
  Tick any mix and a channel shows if it matches any ticked filter; All clears them. The ticks are remembered (the
  adult ones excepted). The channel list follows them too. "Adult channels only" is now **Adult channels** (tick it
  alone for only them).
- Fixed: an adult filter chosen in the guide over the picture could be remembered for the next pick without asking
  for the profile's PIN again.

## 0.20.48

- New: the guide's filter has **Adult channels only**, for accounts allowed to see them: shows just the adult
  channels without turning on Show Adult Channels, asking for the profile's PIN first if it has one. With Show Adult
  Channels on, **No adult channels** leaves them out. Neither is remembered as the guide's filter.
- Fixed: the **Channels** view (Live TV > Options > View > Channels) showed hidden channels, hidden groups and adult
  channels, and ignored the Local, My teams and group filters. It now matches the guide.

## 0.20.47 / Stingray Server 0.36.0

- New (optional, off by default): **On Demand to your library** (plugin page > Requests). An **Add to library**
  button on On Demand films and episodes downloads the file from your TV service and has Radarr or Sonarr import it;
  **Fill Seerr requests from On Demand** does the same for approved requests still waiting after a set time (24
  hours by default). Radarr and Sonarr are found through Seerr; downloads take turns, start only while the TV service
  has connections to spare and pause when people need them. Needs a drop folder both Jellyfin and Radarr/Sonarr can
  see (**Test** checks it).

## 0.20.46 / Stingray Server 0.35.0

- New (Stingray Server): **Refresh Jellyfin's guide when Dispatcharr's guide changes** (on by default, under
  Dispatcharr): new event names and channels now show within the hour, not at Jellyfin's next daily refresh.
  **Refresh guide now** on the plugin page refreshes at once, with a fresh download of every guide.
- New (Stingray Server): **Stations nobody needs**: local stations no one's ZIP code or teams' home area covers,
  nobody's favourite and with nothing set to record, listed on the plugin page with **Remove them now**, or removed
  by themselves once a day if you allow it.
- New: your guide leaves out other areas' local stations (when your server adds stations for several areas), keeping
  your own area's, your teams' and your favourites. **Show Other Areas' Local Channels** in Settings > Live TV >
  Channels shows them all.

## 0.20.45

- Fixed: in picture in picture with the small picture in a bottom corner, the menu covered it. The menu now goes
  along the top of the screen then.

## 0.20.44 / Stingray Server 0.34.2

- Fixed (Stingray Server): new local channels still showed no programmes after the guide refresh. Jellyfin keeps
  each downloaded guide file for an hour and re-reads that copy, so the refresh missed channels added since.
  Stingray now clears that copy before it asks Jellyfin to refresh, so the guide is downloaded afresh.

## 0.20.43 / Stingray Server 0.34.1

- Fixed (Stingray Server): new local channels sometimes showed no programmes until the next daily guide update,
  because Dispatcharr took longer than 3 minutes to read a large guide. Jellyfin's guide is now refreshed 4 and
  15 minutes after channels are added.
- Fixed (Stingray Server): a station that also carries other networks on its sub-channels (for example "NBC,
  ME-TV") got a name with commas, which Jellyfin cut short. Channels are now named for their main network
  ("NBC 11 (WPXI)"), and that network is used when choosing a city's main stations.

## 0.20.42 / Stingray Server 0.34.0

- New: **Add my teams' home stations** in My Teams (when the server adds local stations): the main stations of
  each of your teams' home cities, and any station there showing their games in the coming days, are added to the
  channels with their guide. Their games then show in Game Day and the guide's My teams filter.
- Fixed (Stingray Server): the plugin page's Local channels section showed under every tab; it's now under Live TV.

## 0.20.41 / Stingray Server 0.33.3

- Fixed (Stingray Server): after someone enters their ZIP code, the new local channels now get their programmes
  in the guide by themselves. Stingray sets each channel's guide through Dispatcharr's own "set guide" call, which
  makes Dispatcharr read that channel's programmes at once (a plain edit didn't), and refreshes Jellyfin's guide
  three minutes later, once Dispatcharr has them (straight away, it found none).
- Docs: a free guide source covering nearly every US local station (EPGShare01's US Locals) in Live TV setup.

## 0.20.40 / Stingray Server 0.33.2

- New: **Picture in picture** button in a live channel's playback controls: pick a second channel and it plays
  small in a corner while yours stays full screen with the sound. Its menu (OK) has **Swap** (the small one
  becomes big, and the sound follows) and **Move picture** (the next corner; needs Stingray Server 0.33.2).
- New: Multiview's menu always has **Layout**: two channels side by side or picture in picture; three or four as
  a grid or **one big, others small** (Stingray Server 0.33.2), with **Make big** on a small one.
- Better: picking a channel for Multiview, Picture in picture, Change or Add now says what OK does, and **Play
  opens the filter** (Favourites, Local, Sports, My teams, Films, News, Kids, channel groups). The filter is
  remembered for the next pick. Before, Play in that guide added a channel instead, and Change could add one.
- Fixed: changing the guide's filter while a programme's details were still loading could crash the app.

## 0.20.39 / Stingray Server 0.33.1

- Fixed (Stingray Server): local stations' guides. Dispatcharr's fuzzy guide matching left some without a guide
  and gave others a network feed ("Univision Network HD") or another time zone ("UniMás HD (Pacific)"). Stingray
  now gives each Locals channel the guide entry named exactly for its call sign (KNVA, then KNVA-DT, -TV, -CA...),
  corrects earlier guesses, and asks Dispatcharr only for stations with no such entry. "Add the missing ones now" on
  the plugin page also corrects the guides when there's nothing to add.
- Fixed (Stingray Server): installing Stingray on a TV from the plugin page could fail with "Error while copying
  content to a stream" and work on a second try. The Roku closes the connection after asking for its password; the
  upload now goes on a fresh connection and waits for the Roku's go-ahead.

## 0.20.38 / Stingray Server 0.33.0

- New: **My Local Channels** (Settings > Live TV > Channels > My Local Channels, with Stingray Server). Enter a US
  ZIP code to see your local stations (those an antenna would get there: full power within 60 miles, Class A 40,
  low power 25, from the FCC's public licence list), with ✓ and the channel number for those your channels carry.
  One press puts them in your favourites (Jellyfin's own, so every app sees them), and the guide's filter gains
  **Local**.
- New (Stingray Server, optional): **Add missing local stations to Dispatcharr** (plugin page > Local channels).
  When someone enters their ZIP code, each local station your TV service streams becomes one Dispatcharr channel
  (every copy of it behind, best first; guide matched by Dispatcharr) in a line-up of its own ("Locals", numbered
  from 5000). The first time, Stingray adds that line-up to Jellyfin as a tuner, copied from your existing
  Dispatcharr tuner and tagged Local, and refreshes the guide. Only the areas your people live in are added. The
  plugin page can look up any ZIP code and add an area by hand.

## 0.20.37 / Stingray Server 0.32.1

- Fixed (Stingray Server): the stream sign-in check refused a valid key sent the older ways (`api_key` in the
  address, `X-Emby-Token`), which Jellyfin 12 itself no longer reads; such keys are now checked like current ones.
  Stingray's theme songs and slideshow music used that older form and would have stopped; they now send `ApiKey`.
- Fixed (Stingray Server): My Teams counted the guide blocks around an event ("Coming up: ...", "Ended: ...") as
  games, which could time the notice wrongly or record the wrong block; a nickname two teams share (Giants: New
  York and San Francisco) now needs the full name or a clue to the league (NFL, Football, MLB, Baseball...); and a
  game listed under several names is recorded once (same team, same half hour).

## 0.20.36 / Stingray Server 0.32.0

- New: **My Teams** (Settings > Live TV > Channels > My Teams, with Stingray Server). Pick teams from those playing
  on your channels soon, from the NFL, NBA, NHL and MLB lists, or type any (Arsenal, Real Madrid...). Their games
  come first in Game Day (marked ★ My team), the guide's filter has **My teams** (channels with their games in the
  next 24 hours), a notice comes **10 minutes before each game** whatever you're watching, and **Record every game
  of my teams** schedules each game whichever channel it turns up on (event channels change number from game to
  game), once even when the game is on two feeds. Built-in teams match by full name or nickname ("Dallas Cowboys",
  "Cowboys"); per profile, on every TV.

## 0.20.35 / Stingray Server 0.31.1

- Security (Stingray Server): **video and audio streams need a Jellyfin sign-in.** Jellyfin answers its stream
  addresses (/Videos/{id}/stream, its HLS playlists and segments, /Audio/{id}/stream) without one, and an item's id
  is an MD5 of its type and file path, so anyone who could reach the server and guess a path (media managers name
  files predictably) could watch that title, on-demand titles included. Stingray Server now checks those requests
  for a valid sign-in (a user's token or an API key, however it's sent); the server itself and addresses on an
  exceptions list (for DLNA players and the like) are let through. On by default; plugin page > TVs > Stream sign-in.
  The Doctor warns when it's off.

## 0.20.34

- Fixed: accepting **Watch together** (from Watching Now), or creating or joining a Watch Together group on a TV that
  had just started, could do nothing: the group was asked for before Stingray's connection to Jellyfin was up. It
  now waits for the connection.
- Fixed: two harmless errors in the TV's log (an empty answer read as data; live notices with nothing back).

## 0.20.33 / Stingray Server 0.31.0

- New: **Watching Now**. A Home row shows what other people in the house are watching, with how far in. OK on one:
  **Join** starts the same title at the same point on your TV, each watching on their own (nothing changes on the
  other TV; a live channel is joined as a shared channel), or **Ask to watch together**: their TV asks them, and only
  if they accept does it open a Watch Together group at that point, which yours joins, in step from then on.
  People only see titles their own account may see; each person can hide themselves (Settings > Profile & Notices >
  Let Others See What I'm Watching, on by default); the administrator can turn it off on the plugin page.

## 0.20.32 / Stingray Server 0.30.4

- New: **an on-demand title is checked before it plays.** TV services often list titles they no longer serve, and
  the TV would spin for minutes. Stingray Server now asks each version for its first bytes (about a second): if the
  first doesn't answer and another does, that one plays; if none does, the TV says at once that the title isn't
  available from your TV service, and search leaves it out for a week before it's tried again. The free-stream
  check comes first, so a full service doesn't make titles look unavailable.

## 0.20.31

- Fixed: **on-demand films and episodes** (.strm files from a TV service) didn't start: Stingray played their address
  on the TV directly, but that address is often one only the server can reach (a Docker name such as
  `http://dispatcharr:9191`), and many such films keep their index at the end, which needs seeking. They now play
  through Jellyfin's repackaged stream (it copies what the Roku plays and converts the rest); a film started in about
  9 seconds in testing.

## 0.20.30

- Stingray Events 0.1.4 (the Dispatcharr plugin): **Show events from (hours before they start)**, 24 by default, so
  a provider listing games days ahead (ESPN+, college sports) doesn't fill the guide; and times written like
  "16:15 pm" (24-hour with am/pm) are read. Several event groups (sports by sport, for example) work side by side:
  list each channel group in its settings.

## 0.20.29 / Stingray Server 0.30.3

- New: **new-episode notices**. When an episode of a show you've been watching arrives (downloaded, recorded or on
  demand), your TV says so once: "New episode of Friends: S10E9 The Last One", or "3 new episodes of ...". On by
  default; plugin page > Server notices on the TVs.
- New: the sleep timer **warns a minute before** it stops playback; pressing Sleep then adds 30 minutes. Its message
  on films now names the Sleep button (Rewind is the sleep key only on channels).
- New (Stingray Server): the Get Stingray page explains **signing in with Quick Connect** (a code typed on a
  phone), when the server has Quick Connect on.

## 0.20.28 / Stingray Server 0.30.2

- New (Stingray Server): **the household first**, for servers shared with people elsewhere (plugin page, Live TV >
  When every stream is in use). **Streams kept for the household**: people outside the home network can't start a
  channel or on-demand film that would use them. **Someone at home takes an outside viewer's stream at once** when
  every stream is in use (off by default; the outside viewer is told; never an administrator's). Outside viewers'
  streams are marked in the takeover list, and faster surfing never opens a channel ahead into the household's
  streams. "At home" is Jellyfin's LAN networks.

## 0.20.27 / Stingray Server 0.30.1

- New: in Requests, a title your TV service has on demand gets **Watch Now (On Demand)**, beside Request.
- New: a film or series both in your own library and on demand **shows once in search** (your copy), and the
  on-demand film's page offers **Play Your Own Copy**. Matched by TMDb id. Needs Stingray Server 0.30.1.

## 0.20.26 / Stingray Server 0.30.0

- New: **on-demand films and series** from an IPTV service. [docs/ON-DEMAND.md](docs/ON-DEMAND.md) sets them up as
  ordinary Jellyfin libraries (Dispatcharr's VOD and the Xtream Library plugin), and with Stingray Server:
  - **On Demand in New Arrivals** (Settings > Home, off by default) keeps those libraries out of Home's
    new-arrivals rows, in every Jellyfin app; they're still in the menu.
  - Before an on-demand title plays, **a free stream is checked**: when every stream the service allows is in use,
    Stingray says so and offers to take one over, as for live channels.
  - Films playing through Dispatcharr **count as streams**, and can be taken over (never an administrator's).
  - **The Doctor** warns when an on-demand library makes trickplay previews or chapter images, or Intro Skipper may
    analyse it: each streams every title from the service.

## 0.20.25

- Fixed: Stingray updating itself from the server never offered the new version, and Settings > Profile & Notices >
  Update Stingray never got past checking (0.20.23 and 0.20.24 kept the result in a field every Roku task already
  has). Put 0.20.25 on those TVs once, from the plugin page or an install script; from then on they update
  themselves.

## 0.20.24 / Stingray Server 0.29.3

- New: **one-line installers**. With the Roku in developer mode, on a computer on the same network:
  `curl -fsSL https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.sh | bash` (Mac, Linux)
  or `irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1 | iex` (Windows
  PowerShell). They find the Rokus on the computer's network, ask for the developer password (not saved), and install
  the newest release; `--roku` / `-Roku` gives an address, `--from` / `-From` gets Stingray from a server with
  Stingray Server.
- New (Stingray Server): **the Get Stingray page**, `/Stingray/Get` on the server's address: one link a server
  owner sends people, with what Stingray is, the steps, and a download that opens on that server (the address set
  on the plugin page for people elsewhere, such as a proxy's, or the one the page was opened at). On by default;
  TVs tab > Get Stingray page.
- New: a Stingray downloaded from a Get Stingray page (or installed with `--from`) starts on that server the first
  time, so there's nothing to type but the sign-in.

## 0.20.23 / Stingray Server 0.29.2

- New: **Stingray updates itself from your Jellyfin server**, so TVs the server can't reach (family and friends
  elsewhere) stay current too. When the server has a newer Stingray, Stingray offers it when it starts (once per
  version); **Settings > Profile & Notices > Update Stingray** checks any time. The TV downloads the app from Jellyfin
  and installs it with its own developer password, asked once and kept on that TV. Needs Stingray Server 0.29.2.
- Changed (Stingray Server): the plugin page's TVs tab has one **TVs and Stingray updates** section: what's out and
  how many TVs at home need it, TVs at home (Update ticked TVs, overnight updates), TVs elsewhere (updating
  themselves, on by default), where new versions come from, and Add a TV (**Find TVs**, with a range or one address
  under More ways). Restarting Jellyfin is on the TVs tab and Series recordings on the Live TV tab; before, they
  showed on every tab.

## 0.20.22 / Stingray Server 0.29.1

- New (Stingray Server): **a Live TV set-up checklist** at the top of the plugin page's Live TV section. It ticks
  itself off as each step is done: tuner, guide, channels with programmes and logos, tags when there are several
  tuners, a recordings folder, series recordings that skip what you have, and Dispatcharr (optional). Each step not
  done says how, and links the step-by-step guide.

## 0.20.21

- New: **a first-start setup**. The first time a profile opens Stingray on a TV, four questions: the Home layout, the
  colours, how full Home should be, and (when the server has Live TV) whether you watch it. Each starts on the
  current choice, so OK keeps it; Back skips. It replaces that first What's New. Settings > Look > **Set Up Again**
  asks them again.

## 0.20.20 / Stingray Server 0.29.0

- New (Stingray Server): **Restart when it's safe**. A restart cuts a recording under way into two files, so the
  plugin page has a Restarting Jellyfin section: it says whether an update is waiting for a restart and what would
  be interrupted (recordings under way or starting within 10 minutes, people watching), and **Restart when it's
  safe** restarts Jellyfin by itself once nothing is. A setting (off by default) does this after every update.
  Administrators' TVs are told when an update waits and a recording is under way.
- New: in Recordings > Recorded, **Delete incomplete copies** clears incomplete recordings whose episode also has a
  complete copy (a whole recording, or the episode in another library, the same show under another name included),
  after asking. Needs Stingray Server 0.29.0.

## 0.20.19

- Changed: **Settings has six sections**: Look, Home, Libraries, Playback, Live TV and Profile & Notices, in place of
  Stingray, Global, Playback and User Interface. Live TV is split into Watching, Channels, Guide, Recording and Alerts,
  and Multiview; the technical playback options are under Playback > Advanced, the colour options under Look >
  Colours (advanced). Every setting keeps its value. Playback Controls Stay Up, listed twice before, is now once
  (Playback).
- Changed: the menu's **DVR is now Recordings**, and Jellyfin's plain Recordings folder is left out of the menu while
  it shows, so there is one Recordings, not two.
- Changed: while something plays behind the menus (when Roku keeps \* for itself), **Play opens options** on Home, in
  libraries and on details pages, as it already did in the guide. Otherwise Play still starts the highlighted item.

## 0.20.18 / Stingray Server 0.28.3

- Fixed (Stingray Server): "episodes I don't have" missed episodes kept under a different show name, such as a TV
  library's "Harry Potter" while the guide says "Harry Potter and the Philosopher's Stone", so they were recorded
  anyway. A show sharing an IMDb, TVDB or TMDB number with the guide's now counts as the same show, for the episode
  guard and for "You have this episode" in the guide. (The guide's show needs one recording or library entry of its
  own for its numbers to be known.)

## 0.20.17 / Stingray Server 0.28.2

- Fixed (Stingray Server): a recording still under way (no length yet) counted as having the episode: the guide
  said "You have this episode", and the episode guard could skip that episode's other airings while it recorded.
  It now counts only once finished, and only at 80% of the programme.

## 0.20.16

- New: in the guide over the picture (Up while watching a channel), **Play** opens a menu: watch the highlighted
  channel too (Multiview; not offered for the channel already playing), or a filter (All, Favorites, Sports, Films,
  News, Kids, and your channel groups). Before, filters needed going back to the menu and opening Live TV, since
  Roku keeps \* while a video plays.

## 0.20.15 / Stingray Server 0.28.1

- New: **docs/LIVE-TV-SETUP.md**, a step-by-step Live TV set-up: your provider in Dispatcharr, local stations from
  your ZIP code (a line-up file built on a web page, then a Dispatcharr plugin to build and match the channels), the
  rest of the streams, one line-up per group, Jellyfin's tuners and guide, Stingray Server's tags, and the TV.
- New (Stingray Server): **the Doctor checks Live TV**: tuners without a guide or channels, many channels with
  nothing in the guide or no logo, channel names used more than once on one tuner (a station whose streams became
  separate channels), several tuners without tags, series recordings that record every airing, and the episode
  guard switched off. Each finding says how to fix it.

## 0.20.14 / Stingray Server 0.28.0

- New: in DVR > Recorded, a recording holding under 80% of what the show's airings run in the guide is marked
  **INCOMPLETE** ("8 of 62 min"), and a show says how many of its recordings are.
- New: a programme's details in the guide say **You have this episode**, or that only an incomplete copy is in your
  library, and **Other Airings** lists the episode's other showings from now on, on any channel, with which are set
  to record; pick one to record it instead.
- Stingray Server: `/Stingray/Recordings/Incomplete` and `/Stingray/Recordings/Episode/{programId}`.

## 0.20.13

- New: **the spotlight's buttons are buttons**. Up from the first row moves onto them (Play or Resume, Details or
  Open, Watch, Options); Left and Right move between them, OK presses one, Down or Back returns to the rows. Options
  no longer needs the \* key, which Roku keeps for its own panel while anything plays, even behind the menus.
- New: on a menu entry without rows (DVR, Requests, Apps...), the key into the rows moves onto its card instead: the
  **Open** button, and Up to its tiles. The menu dims while the card has the focus.

## 0.20.12 / Stingray Server 0.27.1

- New: **the DVR screen** has four tabs (Left and Right change tab). **Recorded**: recordings by show, newest first,
  with how many aren't watched and what's recording now; a show's recordings can be played, played from the start,
  marked watched or deleted, and every watched recording (or a show's) deleted at once. **Coming Up**: by day, with
  clashes against the TV service's stream limit; don't record an airing, or record another airing of the same
  episode instead. **Series**: what each records, how many it keeps, when it records next; change what to record,
  how many to keep, start up to 10 minutes early, end up to an hour late, or stop it. **History** (Stingray Server):
  airings that won't record and why, and ones brought back; record one anyway. After a series recording changes,
  Stingray Server's episode guard checks again at once.
- Fixed (Stingray Server): Jellyfin skips every airing of an episode when the library has any copy of it, even a
  few minutes left by a recording that failed. The episode guard now schedules the next airing of such an episode
  (once; cancel it by hand and it stays cancelled), and says so in the history.

## 0.20.11 / Stingray Server 0.27.0

- New (Stingray Server): **the episode guard**. For series recordings that skip episodes already in the library,
  it keeps one airing of each episode (one recording now, else one you chose by hand, else the earliest) and cancels
  the repeats, and cancels airings of episodes already in a library. Jellyfin does this itself only when the guide
  gives airings episode ids, which many guides (an XMLTV from Dispatcharr, for one) don't: a marathon of two
  episodes had 55 recordings scheduled. Episodes match by series name (ignoring case, accents, punctuation, a
  leading "The" and a trailing year) and season/episode, or episode title. A recording counts once it holds 80% of
  the programme; a copy in another library once it's at least 5 minutes long. An airing is cancelled only once, so
  one you put back stays; one-off recordings are never cancelled. If the airing kept fails, the next one is
  scheduled. Every 10 minutes and 30 seconds after the schedule changes; on/off in Live TV settings. What it skips,
  and why, is kept for Stingray's recording history (`/Stingray/Recordings/History`).
- Fixed: a cancelled episode of a series recording still recorded. Jellyfin 12 marks it cancelled but leaves its
  start timer running; Stingray (cancel in DVR or the guide) and the episode guard save it once more, which stops it.

## 0.20.10

- New: **Record Series records the episodes you don't have**: every airing at any time on any channel, skipping
  episodes already in your library (Jellyfin matches season and episode numbers) and recording an episode shown twice
  only once. Jellyfin's own default depended on the episode picked: a new one recorded new airings only, a rerun
  recorded everything, even episodes you have. Settings > Stingray > Live TV > **Series Recordings** offers this
  channel only, or new episodes only.
- New: DVR > a series > **What to record…** changes an existing series recording the same way; the list says what
  each one records.
- Fixed: after watching a channel and going back to the guide, **\*** opened Roku's Options panel instead of the
  guide's. Roku keeps \* while a video plays (the channel carries on behind the guide); **Play/Pause** now opens the
  guide's options then, and the guide's hint says so.
- Fixed: the Live TV panel's channel count included channels hidden from this profile (hidden channels and groups,
  and adult channels).

## 0.20.9

- Fixed: the guide's Filter didn't list channel groups. Jellyfin's older tag list leaves live TV channels out; Stingray
  now asks the newer one, and builds the Options panel again once the groups arrive.
- Fixed: choosing a filter after the Options panel had been built a second time could apply a different filter (the
  panel kept the old list of names).
- Groups in the Filter list are labelled "Group: …", so a group called News isn't mistaken for the News filter
  (which goes by programmes, not channels).

## 0.20.8 / Stingray Server 0.26.0

- New: **channel tags by tuner**. Stingray Server's Live TV settings now have a tags box for each M3U tuner (replacing
  the Adult tick boxes; a tuner ticked there starts with "Adult"). Its channels get those tags and keep them after
  guide refreshes; tags it added come off again when you remove them, and tags you added by hand in Jellyfin stay. In
  Dispatcharr, one channel profile per group (locals, sports, Spanish...) added to Jellyfin as its own M3U tuner makes
  this easy. Jellyfin's Parental Control can block or allow tags per account, in every app.
- New: the guide's **Options > Filter** lists the server's channel groups (tags): only that group's channels.
- New: **Settings > Stingray > Live TV > Channel Groups**: hide or show each group for this profile, on every TV
  (with Stingray Server). Hidden groups leave the guide, channel surfing, My Channels and every row, like adult
  channels until Show Adult Channels is on.

## 0.20.7 / Stingray Server 0.25.0

- New: **adult channels**. In Stingray Server's settings (Live TV > Adult channels), tick the tuners whose channels
  are adult; their channels get Jellyfin's tag "Adult" and keep it after guide refreshes (every 10 minutes, and when
  you save). Block the tag for an account in Dashboard > Users > Parental Control, and Jellyfin hides those channels
  from it in every app. A tag Stingray Server added comes off again if you untick the tuner; tags you added by hand
  stay.
- New: Stingray hides channels tagged "Adult" from the guide, channel surfing, My Channels and every row on every
  profile, until Settings > Stingray > Live TV > **Show Adult Channels** is turned on. If the profile has a PIN,
  turning it on asks for it. Works without the plugin when an administrator tags channels by hand.

## 0.20.6

- New: a **Pay-per-view** row on Home and Live TV: pay-per-view and event channels on now (marked LIVE) or starting
  in the next day (with the start time), one tile per channel. It reads the guide's "Pay-per-view" category, which
  Stingray Events writes; it doesn't need Stingray Server. Game Day leaves those events to this row. Turn it off in
  Settings > Stingray > Live TV > Pay-per-view.
- Fixed: the progress bar on On Now and Game Day tiles never showed, because the tiles didn't carry the
  programme's start time.
- On Now leaves out event channels' "Coming up", "Ended" and "No event scheduled" slots, which had filled the row.
- The spotlight above a programme that hasn't started says when it starts, instead of LIVE and the time left in
  the channel's current slot.
- Stingray Events 0.1.2: only the event itself is marked Sports and Pay-per-view, so sports rows no longer list
  the "Coming up" and "Ended" slots; those slots are marked "Event placeholder" for apps to leave out. Update by copying the new `stingray_events` folder over the old
  one and pressing the Plugins page's reload button (or `POST /api/plugins/plugins/reload/`); settings are kept.

## 0.20.5

- New: **Stingray Events**, a plugin for Dispatcharr (0.35 or later), attached to this release as
  `StingrayEvents.zip`. It reads pay-per-view and event channels' names for the event, date and time (in the many
  styles providers use), writes a guide for each ("Coming up", the event, "Ended"), and hides placeholders, finished
  events and duplicates, after every provider refresh and every 15 minutes. Undo puts everything back. Every client
  of Dispatcharr benefits. See [dispatcharr/README.md](dispatcharr/README.md).

## 0.20.4 / Stingray Server 0.24.2

- Fixed: after choosing a new theme, the Settings screen kept the old theme's colours until you left it.
- New README: the Roku app and the Stingray Server plugin explained separately, with what works without the plugin.
  New pages: [TESTING.md](docs/TESTING.md), [FILES.md](docs/FILES.md), [SECURITY.md](docs/SECURITY.md) and
  [AI-TRANSPARENCY.md](docs/AI-TRANSPARENCY.md). Screenshots retaken with the new panels.
- Stingray Server: example addresses on the TVs tab changed to made-up ones.

## 0.20.3

- Fixed **Watch Together**: TVs now start together, stay in step (a TV more than 2 seconds out catches up),
  and pause and resume together. The group's position was a whole number, which Roku refuses for seeking, and
  the timer for "at this moment" commands refused its delay, so commands ran early.
- Fixed: a film started from Search went back to the beginning when it reloaded (after a seek in a converted
  video, or a playback error), and an error retry could restart from the beginning too.
- Fixed: after the screensaver, the remote was stuck on Home (only Back worked, asking to exit).
- Fixed: Live TV's playback controls ran off the screen (Favourite channel was cut off). Chapters and Cast &
  crew aren't shown on Live TV, and buttons narrow when there are many.

## 0.20.2

- **Menu Size** (Settings > Stingray): Small, Medium or Large side menu; Medium, slimmer than before, is the
  new default.
- Fixed: the highlighted card's swell and ring were cut off at the top and left; cards now have room round
  them, and rows are a little further apart.

## 0.20.1 / Stingray Server 0.24.1

- Fixed: Add to My List on a Requests page wasn't saved (the TV sent the fields in lower case; the server now
  accepts either).
- Fixed: with only "Not here yet" titles, the My List menu entry opened nothing; it now appears once My List
  has something in it. Options does nothing on a "Not here yet" tile, and its spotlight doesn't offer it.
- Fixed: Switch User left a video playing behind the menus, which carried on (and saved its progress) as the
  next person.
- Fixed: messages after night mode or a quality change were hidden by the reload; they show once playing again.
  Live TV's key hints no longer show on films.
- Night mode has its own icon (a speech bubble); the moon is the sleep timer.
- Now Playing in the menu has its own card ("OK: back to full screen").
- The Bad picture message reads properly; Tuned In cards don't repeat the channel name.

## 0.20.0 / Stingray Server 0.24.0

- **My List keeps titles you don't have yet** (Requests): Add to My List on a title's Requests page. It sits at
  the end of the My List row as "Not here yet", with its request state, and moves into My List when it arrives.
- **Doctor checks Skip Intro**: a TV library whose newest episodes have no intro or credits markers gets a note:
  no segment provider installed (such as Intro Skipper), or one not enabled for that library.

## 0.19.0 / Stingray Server 0.23.0

- **Bad picture button** in Live TV's playback controls (Stingray Server): with Dispatcharr, the channel switches
  to its next feed and the server restarts its copy; everyone watching carries on. Without a backup feed, the
  channel restarts.
- **Night mode** (moon button in the playback controls; Settings > Playback): stereo sound evened out by the
  server's Stereo Downmix Algorithm (Nightmode Dialogue for the full effect). Only the sound is converted.
- **Lower quality when buffering** (Settings > Playback, on by default): after two stalls in three minutes, the
  video carries on from the same spot at 8, then 4, 2 and 1 Mbps. Only that video; not Live TV.

## 0.18.0

- **New home screen panels**, in every layout. The top of the panel beside the menu is a **spotlight** for the
  highlighted item: its backdrop, logo, details, plot, time left, and what Play, OK and Options do. **Live TV**
  shows the highlighted channel: LIVE, the programme's times and time left, what's next, and counts of channels,
  recordings, sports on now and channels tuned in elsewhere. Rows below have rounded cards that swell with a ring
  in the theme's colour, and progress bars on programmes.
- **Cards for menu entries without rows**, in place of "Press OK to open": DVR (next recording, scheduled, space
  left, coming up), Requests (waiting, on the way, to approve, latest requests), Apps, Multiview line-ups, Watch
  Together groups, What should I watch? (ideas), My Stats (this week), Search, Switch User, Settings, and libraries
  such as Collections (size and newest).
- **New Settings screen**: each row shows the setting's current value; the panel shows the value, what the
  setting does and its choices, sized to fit; submenus list what's inside; Theme shows a preview of the
  highlighted theme.

## 0.17.1 / Stingray Server 0.22.1

- `tools/demo`: set up the demo server (free films, made-up shows and live TV) and re-take and publish the
  screenshots.
- The doctor check no longer warns about the update check in the first ten minutes after Jellyfin starts.

## 0.17.0 / Stingray Server 0.22.0

- **Hide channels**: Hide Channel in the guide's programme details; Settings > Stingray > Live TV > My Channels to
  hide or show any. Hidden channels leave the guide, surfing, On Now and Game Day; per person, on every TV with
  Stingray Server.
- **What's on next** in the channel banner.
- **Start on Live TV** (Settings > Stingray > Live TV): opens on the last channel watched.
- **Search finds programmes** in the guide for the next 7 days, with Watch now, Remind me, Record it or Go to the
  channel.
- **Your Stingray settings on every TV** (Stingray Server): kept per person on the server, picked up at sign-in.
- **Crash reports**: after a crash, the TV sends the Roku's crash report (scrubbed of addresses and tokens) to
  Stingray Server's log.
- **Doctor** on the Stingray status page: what isn't working and how to fix it.
- **Backup and restore** of Stingray Server's settings and saved data (TVs tab).
- **Faster surfing** (Stingray Server, with Dispatcharr): the next channel opens ahead of time when two streams
  are free.
- Fixed: guide results in Search only list programmes whose title matches.

## 0.16.8

- Fixed: Stingray crashed when you chose Switch User and went back to pick a server: the phone-remote listener
  kept asking a server that wasn't set any more. Requests are skipped while there's no server.
- Screenshots in the README and a gallery on the `screenshots` branch.

## 0.16.7 / Stingray Server 0.21.4

- **Scan the whole network** (Stingray Server, TVs tab): finds Rokus on the known Rokus' networks and on the LAN
  networks set in Dashboard > Networking (up to a /16 each), in the background with progress, no range needed.
- The TVs tab reads in order: Your Rokus (and Install), Find more Rokus (whole-network scan, a range, one
  address), Stingray updates (update check, automatic nightly installs).

## 0.16.6 / Stingray Server 0.21.3

- **Scan for Rokus** (Stingray Server, TVs tab): looks through a range of addresses (such as 192.168.50.0/24) for
  Rokus, on any network the server can reach, and adds the ones you choose.
- Install on ticked Rokus tries once more when a Roku drops the upload (seen on a Roku that was in standby).

## 0.16.5 / Stingray Server 0.21.2

- **Install on ticked Rokus** really installs now: the Rokus refused the upload ("Form Error: mysubmit Field Not
  Found") because .NET leaves form field names unquoted. Parts are labelled as a browser labels them, an answer
  that isn't a success is no longer reported as "Sent", and the Roku's own words go to Jellyfin's log.
- **Foreign-parts-only subtitles**: choosing a forced subtitle track remembers it as such for the rest of the show
  (episodes without one play without subtitles); Find Subtitles marks "foreign parts only" and machine-translated
  results.

## 0.16.4 / Stingray Server 0.21.1

- **Install on ticked Rokus** failed with "Error while copying content to a stream" (shown as "Is developer mode
  on?"): a Roku asks for the developer password only after an upload starts, then closes the connection. Stingray
  Server now signs in first (digest), then uploads once, and shows the real error when something else goes wrong.

## 0.16.3 / Stingray Server 0.21.0

- **Jellyfin plugin catalogue**: add `https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json`
  under Dashboard > Plugins > Repositories, and Stingray Server installs and updates like any other plugin. Each
  release that changes the plugin adds itself to the catalogue.
- **Automatic updates for the TVs** (Stingray Server, TVs tab, off by default): installs a newer Stingray at night
  on Rokus that already have it and aren't playing anything, using the saved developer password.

## 0.16.2

- DVR: the list no longer wraps round (its first heading showed again under Back).

## 0.16.1 / Stingray Server 0.20.0

- **Updates and Rokus** (Stingray Server, TVs tab): a daily check of GitHub for the newest Stingray (or a
  stingray.zip dropped into the server's app folder), each Roku's Stingray version, and a notice on
  administrators' TVs when an update is out. **Install on ticked Rokus** uploads the app to each Roku in developer
  mode; the developer password can be saved, encrypted. **Add a Roku by address** for new or replacement TVs.
- **Phone remote as a full remote**: arrows, OK, Back, Home, Options, playback, channel and volume, and what's
  playing on the TV.
- **Encoding follows Jellyfin's transcoding settings**: Multiview pictures (and channels that must be converted)
  use NVENC, QSV, VA-API, AMF or VideoToolbox when Jellyfin is set to, with its preset, and fall back to the CPU.
  A two-channel Multiview went from about eight CPU cores to under one on an NVIDIA server.
- The plugin's settings page is split into tabs: TVs, Live TV, Photos, Requests, Web.
- Release notes now carry the changelog section, so Stingray Server can read the versions.

## 0.16.0 / Stingray Server 0.18.1

- **Find Subtitles** in the subtitle menu: searches the server's subtitle providers (such as the OpenSubtitles
  plugin) and adds the one you choose, then reloads from where you were. For administrators and people allowed to
  manage subtitles.
- **Audio and subtitles per show**: the language chosen in an episode (or subtitles off) is used for the show's
  other episodes. Kept on the Roku, and with Stingray Server on every TV (Stingray Server: Audio and subtitles per
  show).
- **Live channel repair** (Stingray Server): a shared channel whose copy stops, stalls for 20 seconds or loses
  frames is restarted in place, with a discontinuity marker, so viewers see a short blip instead of a choppy
  picture. Found when Dispatcharr failed over to a backup feed and the running copy lost three quarters of the
  frames. Setting: Repair channels that stall or lose frames.
- Playlists trimmed for Start Over keep their discontinuity markers with the right segments.

## 0.15.0

- **Remove From Continue Watching**: Options (\*) on a Continue Watching tile. It forgets the resume point, so the
  tile leaves the row; played state and favourites are kept.
- **Because you watched…** rows on Home: films like the last film you finished (unwatched ones only) and shows like
  the last show you watched, from Jellyfin's "similar" suggestions. Also under Movies and Shows. Settings >
  Stingray > Because You Watched.
- **Guide filters**: Sports, Films, News and Kids next to All and Favorites in the guide's and channel list's
  Options > Filter. They keep the channels showing that kind of programme now or in the next 3 hours.
- Fixed: Options (\*) on Home's tiles did nothing since the menu redesign.

## 0.14.1 / Stingray Server 0.17.1

- **Phone remote address**: Stingray Server's settings can now give the address phones use to reach Jellyfin
  (for example your proxy's https address). The QR code and the address on the TV use it, so phones on a different
  network or VLAN from the TVs can connect. Empty keeps the old behaviour (the address the TV uses).

## 0.14.0 / Stingray Server 0.17.0

- **My Stats** (menu entry): hours watched in the last 7 and 30 days (films and episodes), the shows watched most
  this month, the latest played, and the total, from Jellyfin's watch history (each counts its full length on the
  day it was last played).
- **Recently Watched** row on Home (after Next Up). Settings > Stingray > Recently Watched.
- **Server notices** on the corner card: "Can't reach the Jellyfin server" after two missed checks a minute apart,
  and "Back in touch" when it answers again (works without the plugin). With Stingray Server: the recordings folder
  nearly full (below 50 GB, the server's setting), the TV service (Dispatcharr) not answering, Jellyfin waiting to
  restart after an update. Each shows once until it changes. Settings > Stingray > Server Notices; Stingray Server:
  Server notices on the TVs.
- The notice card is wider, so longer messages fit on two lines.

## 0.13.0 / Stingray Server 0.16.0

- **DVR** (menu entry, for people Jellyfin lets record): recordings coming up, flagged **CLASH** when more would record
  at once than the TV service has streams (Dispatcharr's limit, with Stingray Server); OK cancels one. Series
  recordings with their rule; OK sets keep all or keep the last 3, 5 or 10 (Jellyfin deletes the oldest beyond that
  after each recording), or cancels the series. With Stingray Server, the space left in the recordings folder, as a
  bar, marked NEARLY FULL below the server's setting (50 GB).

## 0.12.0 / Stingray Server 0.15.0

- **Send to another TV** (hand-off, with Stingray Server): a button in the playback controls lists the other Stingray
  TVs in use; the chosen one plays the same film or episode from the same point (or the same channel), within a few
  seconds, and this TV stops. The other TV plays it as whoever is signed in there (only if they can see it).
  Stingray Server: Hand-off on/off.
- **Ask Who's Watching** (Settings > Global): when more than one person has signed in on this TV, the profiles show
  at every start instead of signing back in to the last one. Themes and PINs already go with each profile.
- TVs collect phone-remote and hand-off commands every 3 seconds while Stingray is open (with Stingray Server).

## 0.11.0 / Stingray Server 0.14.1

- **Apps** (menu entry): the other apps on this Roku, with their own icons, and the TV's inputs (HDMI and so on) on a
  Roku TV; OK opens one. Stingray Server asks the Roku for its list and icons (a Roku app can't); without the
  plugin, Stingray shows the common streaming apps it finds installed. Screensavers are left out.
- **Stingray as the home screen** (Stingray Server, Dashboard > Plugins > Stingray Server): for each ticked Roku,
  the server checks every 3 seconds what it shows. When it lands on the Roku home screen (turned on, or after
  leaving any other app), Stingray opens. Pressing Home in Stingray leaves the Roku home screen alone for
  10 minutes (the setting), so Roku's own settings stay reachable. TV inputs and screensavers are never touched.
  The settings page lists the Rokus Stingray has been used on, with a tick box each. Needs the Roku's "Control by
  mobile apps" set to Permissive (or Enabled).
- A Roku TV that starts on its last input (Settings > System > Power > Power on) stays on that input; set it to
  Home for Stingray to open when the TV is turned on.

## 0.10.0 / Stingray Server 0.13.0

- **Game Day:** a row of sports on now or starting in the next few hours, from the guide's sports tags, one per
  channel, those on now first. On Home (after On Now) and on the Live TV entry. With Stingray Server and two or more
  games on at once, the first tile, "Watch N at once", opens them in Multiview (up to four, side by side or a grid).
  Works without the plugin too (just the games). Settings > Stingray > Live TV > Game Day and Game Day Hours Ahead
  (1, 3, 6 or 12).
- **Multiview presets:** Save in Multiview's menu names the line-up (channels, layout and whose sound). Presets are
  kept by Stingray Server per person, so every TV has them, and appear on the Live TV entry under Multiview
  Presets: OK starts one. Settings > Stingray > Live TV > Multiview Presets deletes them. Up to 20 per person.
- Game Day and the presets reload when you come back to Home.

## 0.9.2 / Stingray Server 0.12.3

- **Web app look, redone.** The first version only changed colours, and Estuary's are close to Jellyfin's own, so it
  looked unchanged. Now: a soft glow of the accent behind the page, an accent line under the header and the current
  page in the accent, row titles with the TV menu's accent bar, rounded posters that lift with an accent ring,
  picture-less tiles (Live TV, channels) as dark panels with the icon in the accent, outlined buttons that fill
  with the accent, and accent progress bars, counts and scrollbars. Checked in a browser against Jellyfin 10.11.
- `GET /Stingray/Web/theme.css?theme=ember` previews another theme without changing the setting.

## 0.9.1 / Stingray Server 0.12.2

- **Fix:** clicking Stingray Server under Dashboard > Plugins opened the status page instead of the settings.
  Jellyfin's web app opens a plugin's first page that is in the dashboard menu, and only the status page was. The
  settings page is now in the menu too, listed first ("Stingray Server"), with the status page after it
  ("Stingray"), and each page links to the other.

## 0.9.0 / Stingray Server 0.12.1

- **Remind Me** in the TV guide's programme details (for programmes still to come): when it starts (2 minutes
  before, the server's setting), a box appears over whatever is on screen, "Lakers at Celtics starts in 2 min on
  ESPN", with **Watch now** and **Dismiss**. The guide's buttons were reworked so Left/Right move along any number of
  them.
- **Keyword alerts:** Settings > Stingray > Live TV > Reminders and Alerts. Add a word or phrase ("Lakers",
  "Formula 1"); when a programme with it in its name or episode title starts, on any channel, the same box appears.
  Whole words only ("F1" doesn't match "TF1"). The same screen lists reminders to come (OK cancels one).
  Every TV the person is signed in on is told, each once.
- **Start Over** on a live channel watched through the shared pool: a button in the playback controls plays the
  programme from its beginning, from the segments the server keeps (as long as the channel has been open, up to the
  Multiview buffer, 30 minutes by default; more minutes means more disk). Pressed again: back to live.
- **Web app look** (Stingray Server): Jellyfin's web app in the same theme as the TVs (13 themes and a custom
  colour). One marked line is added at the top of Jellyfin's Custom CSS, and removed when turned off; the rest of the
  Custom CSS is left alone. Off by default.
- **Comskip advert markers** (Stingray Server): a Comskip `.edl` file beside a recording becomes Jellyfin
  "Commercial" segments, which the apps skip or offer to skip (Settings > Playback > Media Segment Actions >
  Commercial Segments). Stingray Server doesn't run Comskip; without `.edl` files this does nothing.
- Stingray Server settings: reminders on/off, keyword alerts on/off, minutes before the start, most keywords per
  person; web theme on/off, theme, custom colour; Comskip markers on/off.

## 0.8.0 / Stingray Server 0.10.0

- **Next Episode Countdown.** When an episode's credits start (Jellyfin's Outro segment, for example from the Intro
  Skipper plugin, or the last 30 seconds) and another episode follows, the credits shrink to the top-left corner,
  the Next Up card says "Next Up in 15" and counts down, and the next episode plays at 0. OK on Skip plays it now;
  Back keeps watching the credits full size. Settings > Stingray > Next Episode Countdown: off, 10, 15 (default),
  20 or 30 seconds.
- **Are You Still Watching** (from the Jellyfin app) is on by default: after 90 minutes without a key press,
  playback stops between episodes and asks. Settings > Playback.
- Skip Intro, Skip Credits, Skip Recap and so on were already in the Jellyfin app (Settings > Playback > Media
  Segment Actions: ask, skip or do nothing) and work with Intro Skipper; nothing changed there.
- **On This Day** (with Stingray Server and Immich share links): a Home row, after Next Up, of photos and videos
  from the shared albums taken on today's date in earlier years ("3 years ago"), newest first. OK opens the
  photo viewer as a slideshow of the whole row, with random songs from your music libraries (paused while a video
  plays). Stingray Server: On This Day on/off, days either side of the date (0 to 7) and the most photos (60).
  On the TV: Settings > Stingray > On This Day and Slideshow Music. The server picks the photos
  (`GET /ImmichSync/Browse/OnThisDay`) and serves the pictures, so it works wherever the TV is.
- **Phone Remote** (menu entry, with Stingray Server): a QR code and a 6-digit code. The phone's page (served by
  the plugin at `/Stingray/Remote/Page`, no Jellyfin sign-in: the pairing's secret is in the address) searches
  what the TV's user may see and sends Play or Open to that TV, which asks for commands every 3 seconds while a
  phone is paired. New code, Disconnect phones. Stingray Server: on/off and hours a phone stays paired (12). The
  QR code is drawn by the TV from rows the plugin works out (its own small encoder, checked module for module
  against qrencode).
- **Stingray dashboard page** in Jellyfin's dashboard menu (administrators): every app signed in during the last
  10 minutes and what it plays, live channels open on the server (who, Multiviews, recordings, when idle ones
  close), Dispatcharr streams in use, and requests waiting in Seerr. Refreshes every 10 seconds
  (`GET /Stingray/Dashboard`).

## 0.7.0 / Stingray Server 0.8.0

- **Request notices.** A card in the top corner, over whatever is on screen (video included), for 10 seconds:
  - "Ready to watch": something you asked for has arrived (or "Partly here" when some episodes have);
  - "Request declined";
  - for those Seerr lets approve requests, "New request: test asked for ...".
  TVs ask Stingray Server every 2 minutes (the server sets how often). The server compares each person's
  requests with what it saw last time, so the first look only takes note (no flood of old news); what it has
  seen is kept on disk, so a restart neither repeats nor loses notices.
- **Download progress** in Requests, from Radarr and Sonarr through Seerr: "Downloading 43%" on the poster,
  "Downloading · 43% · about 20 min left" above the rows and on the title page.
- Settings: Stingray Server > Seerr > Notices on the TV (arrivals and declines on/off, new requests for approvers
  on/off, how often TVs check, at least 30 seconds). On the TV: Settings > Stingray > Request Notices.
- Fix: parts of the app that start with it (the notices) can now see what Stingray Server offers; the list was
  made after the scene, so watching it did nothing.

## 0.6.2 / Stingray Server 0.7.3

- **Requests opens on its first row.** Rows load one by one, and the highlight used to stay on whichever came
  first, so Waiting for Approval could arrive above it, off the top of the screen. The screen now stays on the
  first row until you move, then keeps your place.
- Stingray Server checks the Seerr link when Jellyfin starts and when settings are saved, and the log (and the
  Test button) names who may approve requests: "linked, 15 users with Jellyfin accounts; may approve requests:
  …".
- Tested end to end: a user who may only request asked for a film from Stingray; it showed as waiting for
  approval on an approver's TV, was declined there, and the requester saw it as Declined.

## 0.6.1 / Stingray Server 0.7.2

- **Approve and Decline work.** The server's route used `{action}` as a parameter name, which ASP.NET Core
  reserves, so it never matched and the TV got "not found".
- Someone Stingray Server can't find in Seerr gets nothing from Requests and Search (and a "you aren't in Seerr
  yet" message), where before browsing ran as Seerr's owner account. Requesting was already refused.

## 0.6.0 / Stingray Server 0.7.1

- **Requests** (with Stingray Server and [Seerr](https://github.com/seerr-team/seerr)): a new menu entry with
  Waiting for Approval (for those Seerr lets manage requests), My Requests with each one's state (pending,
  approved, processing, available, declined), Trending, Popular Movies, Popular Shows and Coming Soon. A title
  page offers Request for a film, and Request All Seasons or Choose Seasons for a show (seasons already here or
  already asked for can't be ticked), Approve and Decline for a pending request, and Open in Library once it
  has arrived.
- **Search** also lists titles you don't have yet, in a row "Not in your library: request with Seerr". A title
  the library already has (by name and year) is not offered again, so stand-ins from plugins such as JellyBridge
  don't appear twice.
- Nobody signs in to Seerr on the TV: Stingray Server holds Seerr's API key and acts as the person using the
  TV, found by their Jellyfin account, so Seerr's own permissions and request limits apply. People must be
  imported into Seerr from Jellyfin first.
- Stingray Server: a Seerr section (address and API key) with a Test button. Every address box now takes a
  plain Docker container name: `jellyseerr` means http://jellyseerr:5055, `immich-server` means
  http://immich-server:2283. The Test buttons save the address and key that are typed in before checking.
- The Requests entry appears only when Stingray Server reports Seerr is linked (`features` in `GET /Stingray/Info`).

## 0.5.4 / Stingray Server 0.6.4

- **Home starts with what matters:** Tuned In, Continue Watching, On Now and Next Up come first, then the rest
  of your Jellyfin home rows. Continue Watching, On Now and Next Up appear even when Jellyfin's home screen
  settings leave them out.
- **Tuned In** (with Stingray Server): the channels already open on the server, from any Stingray TV or a
  Multiview, with what's on and how many are watching ("CNN · 2 watching"), or how long until an unwatched one
  closes. Choosing one joins it at once, with no new stream. It is on Home and on the Live TV menu entry, and
  refreshes every 30 seconds. Stingray Server lists them at `GET /Stingray/Live/Open`.
- **Side menu:** the highlighted entry swells a little and its name slides to the middle. While you're in the
  rows on the right, the entry they belong to keeps a faint mark.

## 0.5.3 / Stingray Server 0.6.3

- **Stream takeover.** When every stream the TV service allows is in use, a channel that can't start offers to
  take one over: a channel another Stingray TV is watching, or (with Dispatcharr linked) another app's stream,
  which Stingray Server stops through Dispatcharr. After an "Are you sure?" the channel starts in the freed
  stream. A Stingray TV that loses its channel stops and says who took it over (at its next heartbeat, within
  20 seconds). Recordings and Multiviews are never taken over.
- Four settings in Stingray Server (Live TV > When every stream is in use): let viewers take over a stream (on),
  never take over a stream an administrator is watching (on), also offer other apps' streams through
  Dispatcharr (on; never an administrator's in Jellyfin, whatever the settings), ask before taking over (on).
- A TV changing channel lets go of its previous channel first (like a cable box), so it never blocks itself
  when every stream is in use.
- Stingray tells Jellyfin the TV's name from Roku settings (for example "Living room") instead of its model, so
  Jellyfin's dashboard and takeover messages say which TV it is.
- Dispatcharr's channel names are read from `channel_name`.

## 0.5.2 / Stingray Server 0.6.2

- Multiview: when a channel you add can't start (for example all of the TV service's streams are in use), the
  sound stays on the channel that had it, instead of moving to the first channel. (The app is unchanged.)
- Tested with three TVs and Dispatcharr (4 streams): two TVs on one channel share one stream; when all 4 are
  in use, idle channels close to make room; with all 4 watched, a fifth channel is refused within seconds
  with a message, and the other channels keep playing.

## 0.5.1 / Stingray Server 0.6.1

- Live TV: Left/Right remember their order and place across channel changes, so they go through your open
  channels once and then on through the guide. Before, each new channel started the order again, so Right
  only swapped between your two most recent channels.
- Stingray Server: the Dispatcharr address can be just the container's name when Jellyfin and Dispatcharr
  share a Docker network (`dispatcharr` means http://dispatcharr:9191); a missing `http://` or port is filled in.
- Stingray Server checks the Dispatcharr link when Jellyfin starts and when the settings are saved, and writes
  the result ("Dispatcharr at ...: 0 of 4 streams in use.") to Jellyfin's log. The Test button shows its
  answer on its own line, with the reason when the link fails.

## 0.5.0 / Stingray Server 0.6.0

- **Shared Live TV** (with Stingray Server): a live channel is tuned once on the server and shared by every
  Stingray TV. Tuning a channel someone else is watching joins it at once, without buffering, and uses no
  extra stream from the TV service. Each TV pauses and rewinds on its own.
- Channels stay open after their last viewer leaves (5 minutes by default; set on the server, and per TV in
  Settings > Stingray > Live TV > Keep Channels Open), so going back to one is instant.
- Left/Right on a live channel go through this TV's channels still open first, then on through the guide.
- Multiview uses the same shared channels: channels you've just watched join a Multiview at once, and they
  stay open for a while after Multiview ends.
- Optional Dispatcharr link (address and an administrator's API key in the plugin settings): Stingray Server
  reads the TV service's stream limit and use, doesn't try channels that can't start, and closes channels
  nobody watches when another TV needs a stream. A Test button shows streams in use.
- Without Dispatcharr, a channel that doesn't start makes an idle channel close, then is tried once more.
- Settings > Stingray > Live TV > Shared Channels turns it off on one TV.

## 0.4.4 / Stingray Server 0.5.2

- Multiview: a channel you change gets the sound and the selection, as an added one already did.
- Multiview: a channel that doesn't start within about two and a half minutes is left out, and the others keep
  playing; the TV says which channel was left out. Before, one such channel ended the whole Multiview.
- Stingray Server removes Multiview files left behind by an earlier run (for example when Jellyfin was stopped
  while Multiview was running), and tries again when a folder can't be removed straight away.

## 0.4.3

- Multiview: a channel you add gets the sound and the selection, including the second channel when Multiview
  starts. Changing a channel leaves the sound where it was.

## 0.4.2 (app) / Stingray Server 0.5.1 (plugin)

Multiview fixes after testing the "hit or miss" behaviour:

- **The menu works every time.** After Back closed the menu, the remote's focus stayed on a button in the
  hidden menu, so the next OK pressed that invisible button (usually "Sound (on)") instead of opening the
  menu. Focus now goes to the screen.
- **No crashes or flipping back when changing quickly.** Only the newest answer from the server is used; an
  older one arriving late used to undo the change or crash the app.
- **Sound and layout changes take seconds.** The grid is built from the server's own copies of the channels,
  so changes no longer tune the channels again (about 8 seconds instead of up to minutes).
- **Arrows pick the channel on that side** (side by side: Left/Right; picture in picture: Right/Down for the
  small picture). Every press moves the selection.
- **The menu is the same every time**: it starts on its first option, always offers Sound ("Sound (on)" on
  the channel that has it), and Down no longer moves along the row.
- **Slow channels**: server and app wait up to about 2.5-3 minutes for channels to start, and the screen says
  what it is waiting for.

## 0.4.1

- Multiview: the channel menu fits on screen; the last option was cut off (shorter labels, no bullets,
  slightly smaller buttons).

## 0.4.0 (app) / Stingray Server 0.5.0 (plugin)

- **The server plugin is now "Stingray Server"** (formerly Immich Sync). Same plugin and settings; the
  release download is `StingrayServer.zip`.
- **Multiview without re-tuning** (with Stingray Server): the server keeps every channel open, each with a
  rolling buffer (30 minutes by default; plugin setting), plus the grid. Watch full screen switches to that
  channel's copy in about a second; Back returns to the grid at the same point. Pause and rewind work in the
  grid and full screen.
- **Record** a Multiview channel from the start of its buffer into Jellyfin's own recording folder. If no
  folder is set, or Jellyfin's user can't write to it, Stingray shows why and records nothing (see INSTALL.md).
- Channel video is copied as it is where possible (light on the server); a channel whose stream can't be
  copied is converted instead, automatically.
- **Without a plugin**, Multiview explains that it needs Stingray Server and offers the chosen channels one
  at a time. With the older Immich Sync plugin, Multiview works as before.

## 0.3.3

- **Multiview: pick a channel.** Arrow keys move a frame between the channels in the picture; OK opens that
  channel's menu: Watch full screen, Change channel (guide), Sound from this, Remove, plus Add a channel,
  Layout and Exit.
- **Watch full screen** stops the others; **Back to Multiview** in that channel's playback controls brings the
  same setup back. Switching waits 3 seconds and retries once, because the TV source can briefly refuse a
  channel that was just closed.
- **Settings > Stingray > Live TV**: how long the playback controls stay up (10, 20, 30 seconds or until
  closed), what Left/Right do on a channel (change channel or skip), optional remote shortcuts for live TV
  (Replay, Rewind, Fast Forward), and Multiview by on-screen menu or remote shortcuts.
- **Close (X)** button in the playback controls. They stay up 20 seconds by default (was 5). With "until I
  close them", Back only closes the controls.

## 0.3.2

- Live TV extras moved from remote shortcuts to **buttons in the playback controls** (press OK or Down while
  watching): Guide, Last channel, Multiview, Record and Sleep timer. Rewind, Fast Forward and Replay work as
  normal again, so you can catch up after pausing a live channel. Left/Right and Channel Up/Down still change
  channel, and Up still opens the guide.
- The Sleep timer button is on movies and episodes too.
- The playback controls show the name of the highlighted button (they are icons only).
- **Multiview controls on screen**: OK shows Layout, Sound, Add a channel, Remove and Exit, instead of
  shortcut keys.

## 0.3.1

- Watch Together tested with two TVs (join, synced start, pause and resume from either TV, skips, leaving).
  Fixed: a skip while the group was playing left every TV paused at the old position (Roku drops a seek
  that comes right after a pause); Stingray now seeks first and pauses once the player gets there.
- Live TV channel surfing like a cable box: quick Left/Right presses move the banner along the channels and
  only the channel you stop on is tuned, so several channels are never started at once.
- Channel Up/Down work on Roku TV remotes (tested on a TCL Roku TV).
- A channel that needed the second-try (remux) start goes straight to it next time, saving the failed try.
  The earlier Fox News failures came from two channel jumps colliding, which surfing now prevents.
- PIN and Photos dialogs use the theme's colours.

## 0.3.0

- **Watch Together**: Jellyfin SyncPlay. Create or join a group in the menu, then play anything: everyone in
  the group watches in sync, and Play, Pause and skips are shared. Works with the Jellyfin web app, phones and
  other TVs. Needs the server's plain http address (Roku can't open secure WebSockets).
- **Multiview with three or four channels** in a 2x2 grid: Up in Multiview adds a channel, Rewind removes the
  last. "Multiview" in the menu starts the last setup again. Needs server plugin 0.4.
- **Live TV extras**: Replay goes back to the last channel, Rewind sets a sleep timer (30-120 minutes, also
  stops movies), Fast Forward records the programme on now (needs DVR in Jellyfin), and Left/Right can step
  through favourite channels only.
- **What should I watch?**: a random pick from your libraries, filtered by type, genre, length and watched.
- **Screensaver**: library artwork or your Immich photos after 2-15 idle minutes.
- **Theme music** on movie, series and season details, when the server has theme songs.
- **Get More Themes**: community themes downloaded from this project (see themes/README.md), with a preview.
- **Customise Menu**: hide and reorder home menu entries.
- **Switch User** in the menu, and an optional **profile PIN** (kept on the Roku).
- **Photos**: album links saved in the server plugin are given to every signed-in user (plugin 0.4), so
  nobody has to type links on a remote. Adding a link in the app still works.
- Fixes: the spotlight layouts no longer show a stale picture on entries without rows; the first key press
  reaches the home menu; the Live TV banner hint wraps.

## 0.2.0

- **Photos for everyone**: anyone can add Immich album share links in Photos (+ Add album link), and remove
  them with *. Links saved in the server plugin still show up too; adding albums no longer needs a Jellyfin admin.
- **Two new home layouts**: Estuary Right (menu on the right) and Embuary (slim menu with a spotlight).
- **Seven new themes**: Midnight (pure black), Nord, Twilight, Sakura, Titan Gold, Crimson and High Contrast.
- **New look options** in Settings > Stingray: background artwork strength (bright, normal, dark, off) and the clock.
- **Live TV**: Left/Right (or Channel Up/Down) change channel, and a channel banner shows the number, name,
  programme and end time when a channel starts.
- Back while a video plays always sends it behind the menus, in one press, even with the controls showing.
  No buffering display is drawn over the menus.
- The horizontal menus' highlight is centred on the text.
- Stingray has its own version number, shows as "Stingray" in Jellyfin's dashboard, and has an About line
  in What's New (Settings > bottom line).
- Library views without a chosen view follow the new layouts too.
- Fixed: album links longer than 75 characters were cut off.
- Merged the Jellyfin Roku app up to 3.2.6 (soundtrack link on movie details, chapter markers in the
  playback controls, fix for a crash when returning from audio playback).
- Project: build workflow on GitHub (attaches the downloads to releases), issue templates, manual install
  guide, and a guide for pulling in changes from the Jellyfin Roku app.

## 0.1.0

First preview: media-centre-style home layouts (Estuary, Arctic, Aeon Nox, Bingie) and themes, library and
details screens in the same style, video that keeps playing behind the menus, Live TV guide over the picture, Multiview (two
channels at once), Immich photos and videos, and the photo grid fix (jellyfin-roku #1164).
