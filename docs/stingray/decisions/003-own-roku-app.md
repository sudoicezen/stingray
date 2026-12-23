# 003: Our own Roku app (proposed 2026-12-19)

Requested: Immich built into the app; a TV guide over the live picture; playback that continues in the
menus, with a way back. Base: fork of jellyfin-roku 3.2.5 (commit 2c4c7f5, GPL-2.0).

## Found in the source
- One `VideoPlayerView` is created per playback (`components/manager/ViewCreator.bs`) and pushed as a screen.
- Back stops the video (`VideoPlayerView.bs`, end of `onKeyEvent`), and `SceneManager.pushScene` swaps the
  current screen out of the single `content` group. Both must change for playback to continue.
- The player's queue is cleared on Back, and several places assume the active screen is the player
  (`ViewCreator.onStateChange`, `MainEventHandlers`). These are the main regression risks.
- A full guide exists (`components/liveTv/schedule.*`), used only by `LiveTVLibraryView`. It can be reused as an overlay.

## Found in Roku's docs (search summaries, pages not read in full)
- `onKeyEvent` key list has no Guide key. channelup/channeldown are described as for TimeGrid.
- Background playback while focus is elsewhere: no official statement found. Must be proven on a device.

## Plan, each step proven on a real Roku before the next
1. Photo grid fix: done, works on the Roku (2026-12-22).
2. Player moves to a layer of its own in BaseScene: Back shrinks it to a corner window instead of stopping it.
3. Guide overlay on the live picture.
4. Immich section that talks to Immich directly with a share link. No Jellyfin plugin, copies or library needed.

## Limits
- Assume one video at a time: starting another one replaces the one in the corner.
- Sideloaded app: no store updates; upstream fixes must be merged by hand.

## User decisions (2026-12-22)
- App name: Stingray. Look: Kodi (Estuary) style for the home screen, library views and details screens.
- Keep-playing: NOT a corner window. The video keeps playing full screen as the background and the menus
  draw over it while browsing. Live TV is the exception: the channel list takes the bottom quarter to half
  of the screen and the channel keeps playing above it.

## Built so far (tested on a test Roku, 2026-12-22)
- Home: Kodi-style side menu (Home first, then libraries, Search, Settings); the right side shows rows for
  the highlighted entry (Home = all standard Jellyfin rows). HomeRows still loads data but is hidden.
- Themes: Settings > Stingray > Theme (Estuary/Kodi default, Ocean, Ember, Forest, Jellyfin Classic).
  A theme writes the app's own colour settings plus Stingray's panel/accent (`source/utils/stingrayTheme.bs`).
- Library "List" view (View dropdown): Kodi-style title/year list with a highlight bar, details and plot
  on the right (`components/stingray/KodiListItem.*`, `applyKodiListLayout` in VisualLibraryScene).
- Details screen (MovieDetails): Kodi Info-style poster column on the left (series poster for episodes),
  logo/title, info and plot in the middle, slimmer button list on the right. Buttons stay a vertical
  list because the screen's key handling depends on it.
- Background playback (tested on a test Roku with a Friends episode, 2026-12-23):
  Back while playing moves the VideoPlayerView out of the screen stack into BaseScene's `bgVideoLayer`
  (under a 55% dimmer); it keeps playing (position kept advancing). Home, library and details screens
  hide their own artwork while `scene.backgroundVideoActive`. Replay brings it back (`foregroundVideo`).
  Pause + Back stops it (Back on the controls no longer un-pauses). Starting anything else stops it.
  A background video that finishes or fails is removed without touching the screen stack.
  Not yet: Live TV bottom channel list, a "Now Playing" menu entry, autoplay of the next episode in the background.
- Live TV guide overlay (tested 2026-12-23, AMC -> Fox News): Up on a live channel opens the existing
  Schedule component in `overlayMode` over the bottom ~45% (TimeGrid, 4 rows, starts on the playing channel).
  Select switches channel via jumpTo "playbackSelectedItem" (openPlaybackSelectedItem now plays tvchannel items);
  Back closes it. Channels started from "On Now" are queued as type "program", so both count as live TV.
- Home menu shows "Now Playing" at the top while a video plays behind the menus; it calls foregroundVideo.
- Home layouts (Settings > Stingray > Home Layout, tested on a test Roku 2026-12-23): Estuary,
  Arctic (top bar), Aeon Nox (menu band at the bottom, one widget row), Bingie (spotlight + rows).
  One home screen rearranges itself (`applyLayout` in Home.bs); horizontal menus are a one-row RowList
  (`KodiMenuItem`). Research: docs/research/06-kodi-skins.md.
- Immich in Stingray (tested on a test Roku 2026-12-23): menu entry "Photos". The app reads the
  share links from the Immich Sync plugin's settings (Jellyfin admin only) and talks to Immich directly
  through the link (the user's links are reachable from every network). Albums list, thumbnail grid
  (1,033 photos + 103 videos in a family album), full-screen viewer, slideshow, videos. Gotchas: Immich answers
  search/metadata with 201; FormatJson lowercases keys, so request bodies are written by hand.
- Plugin 0.3 (built, all tests pass, NOT installed on the server): browse API (signed, relative links;
  11 new e2e checks) and Multiview (docs/research/07-multiview.md).
- Fixes: first key press works at once; Back leaves a library in one press; "Last Played" removed from the
  details info line; Bingie spotlight fetches the plot; Custom theme with a chosen highlight colour.
- Plugin 0.3 installed on the server 2026-12-23 01:17 UTC after checking nothing was playing (0.2 backed up in
  a plugin-backups folder next to the Jellyfin config). Multiview tested live on a test
  Roku: Starz Encore + TruTV (NHL), side by side and picture in picture (frames checked on the server), about
  2 of 16 cores; Back stops the encoder and deletes its files. Started with Play in the guide overlay, because
  Roku's own options panel takes * while a video is on screen.
- An episode that finishes behind the menus continues with the next one, still behind the menus (tested:
  Freakazoid S01E07 -> S01E08). The player's late extras (Skip Intro) are kept hidden there.
- Kodi-style fanart behind the series and season screens. Movie/show libraries without a chosen view follow
  the home layout (Estuary: List, Arctic/Aeon Nox: Grid, Bingie: Presentation).
- Not done: Channel Up/Down keys (most Roku remotes lack them; the guide covers switching).
- 0.3.0 (2026-12-23), tested on a test Roku: Watch Together (create group, play, Ready, synced Unpause, shared
  Pause/Play and Seek; leaving on disconnect), Live TV last channel / sleep timer / favourites stepping,
  What should I watch?, screensaver (artwork), community themes (download, preview, install), menu editor
  (hide, move), Switch User with PIN (wrong PIN retry, right PIN), three-to-four channel Multiview (ffmpeg
  filter checked on test patterns, then live after plugin 0.4 was installed on 2026-12-23: three channels in the grid, Back stops the encoder). Not tested: recording from
  the banner, theme music (no theme songs on the server).
- 0.4.0 / Stingray Server 0.5.0 (2026-12-23): live Multiview tested on a test Roku: full screen in about 1 s
  without re-tuning, back to the grid at the same point, pause; a 30-second Multiview recording into
  Jellyfin's DVR folder (98 s file: buffer plus recording, H.264/AAC), after the folder's owner was fixed.
  With the folder unwritable, the TV showed the reason and nothing was recorded.
