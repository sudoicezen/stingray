# Lessons

## 2026-12-18: an API enum is not proof of a feature
Assumed a Jellyfin Channel could serve photos because `ChannelMediaType.Photo` exists. The
server never handles it. **Now:** trace a value to the code that consumes it before
designing around it.

## 2026-12-18: official templates go stale
The plugin template targets 10.11/.NET 9 while the server is 12.4/.NET 10. **Now:** take
versions from the release being targeted.

## 2026-12-18: check the client before building for it
The Apple TV app cannot show photos at all, and Roku drops query strings from loopback links.
Neither is visible from the server side. **Now:** read the client's code for each target device.

## 2026-12-18: passing API tests did not mean the settings page worked
A selected album appeared unticked because Immich ids have dashes and Jellyfin's JSON ids do not.
Saving would have dropped it. **Now:** test pages in a browser and compare ids in one format.

## 2026-12-18: three failures were the test's fault, not the plugin's
Immich started before its database was ready; checks ran before Jellyfin attached images; and a
browser without a locale broke jellyfin-web. **Now:** find the cause before changing the plugin.

## 2026-12-19: ask how the user wants to use it, not only what it should do
0.1 needed an API key with exact permissions and an album picker. The user wanted to paste a link.
**Now:** describe the setup steps to the user before building them.

## 2026-12-19: read the log even when the tests pass
Every check passed, but a Jellyfin warning showed that it skips empty library folders, so removing the
last link would have left its photos listed. **Now:** check the server log after each test run.

## 2026-12-19: a working request does not mean a working app
Roku was called "expected to work" because its image request succeeded in our tests. The app has an open
bug that stops it from sending that request. **Now:** search the client's open issues as well as its code.

## Roku grid: fix the app, not the photos (2026-12-19)

- Proposed turning every photo into a short still video. The user rejected that. Don't revive it.
- Misread "no that doesnt work either" as a video fault and chased server logs. When a short reply could
  refer to two things (a test or a proposal), ask, or check both readings.
- Also took FFmpeg logs for Immich playback by their timestamps alone; they were a film. Check the item name first.
- Fix attempt is a patched Roku app, see `roku/README.md`. Untested on a device.

## Roku SceneGraph: custom fields on ContentNode (2026-12-22)
- A ContentNode menu entry with an extra field named `action` was always treated as having it:
  ContentNode already has built-in fields, and `hasField` found one. Prefix our own fields (`stingrayAction`).
- `LookupCI` on a node returns "" (not invalid) for an empty built-in field like `title`, so `?? fallback` never runs.
- Debugging on the TV: `nc <roku> 8085` shows `print` output; screenshots only work for the developer app.
- Hiding a RowList (`visible=false`) and setting `focusable=false` does not stop the app giving it focus.
  What worked: its own onKeyEvent sees the keys while hidden, so it asks the parent to move focus.
- Never move focus from inside a `focusedChild` observer: it fires again and loops (rows went blank on the TV).
- Before pressing buttons on a Roku, screenshot or query `/query/active-app` first: presses sent while the
  Roku showed its own menus opened Roku's "Live TV Guide" app.
- Roku screenshots (dev web UI) leave the video picture out: a playing video shows as black. Check playback
  with ECP `/query/media-player` (state and position) instead.
- A SceneGraph Video node kept playing after being moved to another parent with appendChild (Roku OS 16.0.4).

## Freeze when switching channel with one playing behind the menus (fixed 2026-12-23)
- Cause: starting a new item stops the background video; my "background video stopped" handler cleared the
  play queue, which already held the new channel; CreateVideoPlayerView then crashed on the empty queue
  (QueueManager.setSelectedAudioStreamIndex). The app restarted with "Loading Channel Data" stuck on screen.
- Fix: `isBeingReplaced` on the old player; its stop no longer clears the queue.
- Back on a live channel often hit a re-buffer and stopped it instead of backgrounding: buffering now counts as playing.
- Not every child of a Video node has `visible` (Timers): check `isSubType("Group")` before touching it.
- `deploy.sh` with an unchanged package does not restart the app ("Identical to previous version").
- The dev console allows one connection: kill old `nc` sessions before starting a new capture.
- Roku takes * (options) for its own panel while a Video node is in the focus chain, even if a child of it
  (our guide overlay) has focus: use another key there (Play).
- Check the server for playback before restarting it: a Roku in the house was mid-movie when the plugin
  update was first due; the restart waited.
- Roku's keyboard text box keeps only 75 characters unless `textEditBox.maxTextLength` is raised; Immich
  share links are about 100. Found by logging what the Roku received and comparing it with the link.
- The playback controls (OSD) turn every key they don't use, Back included, into a "hide" action, so the
  player never sees that Back. The OSD now reports Back as its own action.
- The buffering spinner belongs to the whole app (`startLoadingSpinner`), not the player, so hiding the
  player's children does not hide it. It must not be started while the video is behind the menus.
- Roku's system font has no arrow symbols (◀ ▶ ▲ draw as boxes): write "Left/Right" instead.
- A RowList draws its focus highlight about 20 px left of a custom item's text; drawing the highlight inside
  the item keeps the two aligned.
- Merging jellyfin-roku 3.2.6 conflicted only in `manifest` and `MovieDetails.xml` (see docs/UPSTREAM.md).
- Roku number precision: epoch milliseconds (~1.7e12) must be LongInteger end to end. Int() and Float lose
  precision at that size, and LongInteger + Float (Val() returns Float) silently becomes Float, which made
  SyncPlay timestamps up to a minute wrong and a clock offset of +31 s. Use `seconds& * 1000&` and ToInt().
- Roku seeks to keyframes, landing up to ~0.6 s from the target; Jellyfin SyncPlay accepts Ready only within
  0.5 s, so it kept sending Seek. Report the requested position when the player is within 1.5 s of it.
- Closing a Roku dialog fires its own wasClosed; a loop reusing the same message port reads it as Cancel.
  Use a fresh port per dialog and unobserve before closing.
- A LabelList consumes Up/Down even when the screen calls setFocus on itself; to drag an entry, follow the
  list's itemFocused instead of intercepting keys.
- Keep the remote-control test honest: wait until the app has finished starting before sending keys, and check
  a screenshot before each Select (several stray presses opened other screens or the exit question).
- Before restarting Jellyfin, check every TV: another TV was playing in Stingray, so the plugin 0.4 install waited.
- Roku also drops a seek that comes right after a pause (not only the reverse). For SyncPlay: seek while
  playing, then pause once the position has arrived, then report Ready.
- ECP keypress ChannelUp/ChannelDown reach the app as "channelup"/"channeldown" on Roku TVs (tested on a TCL).
- Channel switching must be debounced: two quick jumps collide and can end in "Live TV Playback Failed".
- Roku starts a long live HLS playlist near its beginning, and ignores EXT-X-START. To start at a chosen point,
  serve a playlist that begins there (`?from=<segment>`): it keeps growing, so pause and rewind still work.
  Roku's reported live duration lags the real stream by several seconds, so don't compute positions from it.
- Some IPTV streams send packets without timestamps; a straight `-c:v copy` fails ("first pts and dts value
  must be set"). `-fflags +genpts+discardcorrupt+igndts` fixes it; keep re-encoding as an automatic fallback.
- Check folder permissions before blaming code: the Jellyfin DVR folder was owned by root while Jellyfin runs
  as uid 1000, so Jellyfin's own recordings would fail too. Stingray reports it rather than working around it.
- A Python "cut from A to B" edit on a file where B had moved removed several functions: re-check function
  lists after large edits, and commit working states more often.
- **Design and test for slow TV sources.** The user's IPTV channels can take up to two minutes to start.
  Multiview was first built as if channels start in seconds: server and app gave up after 40-60 s, tests
  waited too little, and every sound or layout change re-tuned all channels (minutes, looking like "nothing
  happens"). Now: start timeouts of 2.5-3 minutes, channels tapped once and never re-tuned for a change (the
  grid reads the server's own copies, so a sound switch takes about 8 s), and tests wait at least 2 minutes.
- **Async answers can arrive out of order.** Each change starts a new request; an older answer arriving last
  overwrote the newer state (the sound flipped back) or was read before it existed (crash). Accept only the
  answer of the latest request (compare the task node with the current one).
- **Menus must behave the same every time.** The button row remembered its last highlighted option and left
  out "Sound" on the channel that had it, so the same presses did different things. Always start on the first
  option and keep the same options (show "Sound (on)" instead of hiding it).
- **Arrow keys must match the picture.** With two channels side by side, any arrow toggled between them, so
  Right on the right channel jumped left. Left/Right now go to the channel on that side.
- **"Hit or miss" reports need a log running the whole time** and slow, step-by-step reproduction with
  screenshots; guessing from one failed run led to several wrong conclusions here.
- **One bad channel must not end Multiview.** (0.5.2) With four channels, one channel didn't deliver within the
  wait and the server stopped the whole session; the app's automatic retry then asked for the same four again.
  Now the server leaves that channel out, keeps the rest, and the app shows which one. The likely cause was the
  TV source's limit on channels at once: another TV in the house was tuning Live TV at the same time, and its
  channels failed too. Test with that in mind: Multiview uses one source connection per channel.
- **Replacing the plugin file under a running Jellyfin** makes its shutdown fail (BadImageFormatException while
  disposing the plugin's services), so their clean-up never runs. Stingray Server now clears its Multiview
  folder when it starts. Prefer: stop Jellyfin, replace the file, start it.
- **Shared channels (0.5.0).** Every live channel is one ffmpeg copy in a server-wide pool, held by TVs
  (renewed by a 20-second heartbeat, lapsing after 45 s), Multiviews and recordings. A channel nobody holds
  stays open for the keep-open time. Dispatcharr's stored "current_viewers" isn't live: count the channels
  in `/proxy/stats/` instead, against each active profile's `max_streams` (0 = unlimited; skip the locked
  built-in "custom" account). Fields the player expects from a Jellyfin stream (subtitle and audio lists,
  `transcodeParams`) must be filled in for a non-Jellyfin stream, or the player crashes reporting playback.
- **Jellyfin keeps a plugin's version in `meta.json`** and doesn't update it when the DLL is replaced, so the
  dashboard showed 0.5.1 after installing 0.5.2 and 0.6.0. Edit it while Jellyfin is stopped (documented in
  INSTALL.md).
- **The playback controls lose their highlight after Up** from the bottom row on a live channel. Seen with
  shared channels on and off, so it predates them; not yet fixed.
- **Each channel change makes a new player**, so anything a player works out for Left/Right (the order, the
  place in it) is lost on the next channel unless it's kept app-wide. Right only swapped between the two most
  recent channels until the order was kept in `m.global.stingraySurf` (0.5.1).
- **The user gives addresses the way their setup knows them**, e.g. a Docker container name. Fill in a missing
  scheme and the service's usual port rather than failing quietly, and log the result of a settings check.
- **Takeover (0.6.3).** Tested with three TVs plus the test user driven through the API: an administrator's
  streams were never offered; another Stingray TV's was taken over and that TV was told at its next heartbeat;
  another app's stream was stopped through Dispatcharr (`POST /proxy/ts/stop/<id>`, administrator key) and the
  new channel started. Dispatcharr's stats name the channel `channel_name`, not `name`. A TV switching channel
  must let go of its old channel before asking for the new one, or it blocks itself when every stream is in use.
- **`pkill -f` over ssh matches the remote shell's own command line** and kills the ssh session. Match by
  process name and check /proc/PID/cmdline instead.
- **`dim` is a reserved word in BrightScript** (like `run`): a parameter named `dim` breaks the whole file, and
  brighterscript then reports every function in it as missing. Rename and the hundred errors go.
- **On Home, a hidden HomeRows holds the focus at start** and passes keys on to the menu, so the menu's
  `listHasFocus` is false until something focuses it. Don't style menu items from `listHasFocus`; Home marks
  them itself (`stingrayDim`) when the rows really take the focus.
- **`box` is reserved in BrightScript too** (like `run`, `dim`): a variable named `box` breaks the whole file.
- **A controller method named `Request` hides `ControllerBase.Request`** (CS0108, and warnings are errors).
  Call it something else (`MakeRequest`).
- **Seerr can act for a user with one API key:** send `X-Api-Key` plus `X-API-User: <Seerr user id>`; without
  the second header everything happens as user 1 (the owner). Map Jellyfin to Seerr users through `/user`
  (`jellyfinUserId`). This keeps Seerr's own permissions and limits per person.
- **Roku fonts have no ☑/☐ symbols:** they draw as empty boxes. Use plain text such as `[x]` and `[ ]`.
- **`<input type="url">` in a Jellyfin settings page blocks Save** when it holds a bare container name such as
  `jellyseerr`, and the browser may say nothing obvious. Use `type="text"`, `novalidate` on the form, and
  complete the address on the server.
- **A Test button that checks saved settings confuses people:** they type, press Test, and it checks the old
  values. Make Test save what's typed (only those fields) first.
- **JellyBridge puts stand-ins for Seerr's titles into the library**, so library search and Seerr search find
  the same film. Drop Seerr results whose name and year the library already has.
- **When steering a Roku over ECP, look before each step:** menu entries that appear after a server check
  (Requests) shift positions, and a key pressed before start-up finishes can land on the wrong screen or leave
  the app.
- **ASP.NET Core reserves the route names `action`, `controller`, `area`, `handler` and `page`.** A route such as
  `Requests/{id}/{action}` never matches and answers 404 with no body. Name the parameter something else.
- **Never fall back to an owner identity.** When a per-user lookup fails (someone not in Seerr), return nothing
  or refuse; don't send the request without `X-API-User`, which Seerr treats as its owner.
- **Jellyfin 10.11 wants `Authorization: MediaBrowser ...`** for sign-in; the old `X-Emby-Authorization` header
  gets "400 Error processing request".
- **A RowList keeps its focused row at a fixed place, so rows above it are off screen.** When rows load in any
  order, a row inserted above the highlight is invisible and looks missing. Hold the highlight on the first row
  until the viewer moves.
- **Add a global field before creating the scene if anything in the scene watches it.** `m.global.observeField`
  on a field that doesn't exist yet silently does nothing, so a component made with the scene never heard the
  value change.
- **Notices need a first look that only takes note.** Compare with what was seen last time, keep that on disk,
  and limit how often each person's TV can make the server ask Seerr.
- **Watching a 10-second card with screenshots every 10 seconds misses it.** Look every 3 seconds, and look for
  something only the card has (its coloured stripe), not "dark pixels".
- **Home has its own selection handler** (`onSelectedItemEvent`), separate from the one Search and other screens
  use (`onItemSelectedEvent`). A new kind of tile has to be handled in both.
- **Check the server's markers before blaming the player.** Intro Skipper had marked some Friends and Tom and
  Jerry episodes with an "Intro" from 1-2 minutes to the very end and no credits marker, so Skip Intro showed all
  the way through and the next-episode countdown never started. List `/MediaSegments/{id}` for a few episodes.
- **Roku fast-forward on a converted stream restarts it,** and the reported position then counts from the restart.
  To test something at the end of an episode, play a short episode (a 7-minute one) through in real time.
- **Background playback is a feature:** Back sends a video behind the menus and it keeps going (and moves on to
  the next episode). To stop it in a test: Pause, Back, Back, or leave the app.
- **A QR encoder is small enough to write;** check it against `qrencode -l M -8 -m 0 -t ASCII`. Encoders may pick
  different masks; compare all eight and expect one to match exactly.
- **Test as the test account where watching changes progress,** and untick "Save Credentials" so its password
  isn't stored on the TV.
- **Jellyfin's SDK assemblies aren't available to the tests at run time** (they're referenced build-only). Put logic
  worth testing in classes with no Jellyfin types (the EDL reader, the QR encoder, keyword matching).
- **`IMediaSegmentProvider` in Jellyfin 10.11 has `CleanupExtractedData` too;** read the interface from the SDK
  version actually referenced, not from memory.
- **A CSS `@import` only works before every other rule,** so a managed block in Jellyfin's Custom CSS goes first.
- **Hand-wired focus code doesn't grow:** the guide's three buttons each had their own Left/Right cases. A list of
  the buttons showing, with one move function, takes any number.
- **Check the TVs in one step and restart in another.** A check in the same command as the restart can't stop it.
- **Per-person notices must be per TV too.** Reminders and alerts were handed to whichever of a person's TVs asked
  first, so the TV they were watching could miss it. Track "told" per device.
- **Test notices on the test account.** An alert set on the user's own account popped up on the TV they were
  watching.
- **Jellyfin opens a plugin's first page that is in the dashboard menu** (`findBestConfigurationPage` in
  jellyfin-web prefers `EnableInMainMenu`). With a settings page and a status page, put both in the menu and list
  the settings first, or the plugin's settings can't be reached from the plugin list.

- **Look at a theme before shipping it.** Estuary's colours are a few shades from Jellyfin's own, so the first web
  theme "did nothing". A throwaway Playwright container (signed in as the test account, the stylesheet swapped in
  with `context.route`) shows the real page in seconds, without restarting Jellyfin.
- **Jellyfin 10.11's header and menus are MUI components** (`MuiAppBar-root`, `headerButton MuiButton-root`,
  `MuiMenuItem-root`); style those as well as the older `skinHeader`/`emby-*` classes.
- **On the sign-in screen, closing the user name keyboard moves focus to the password box by itself.** Pressing Down
  then lands on "Save Credentials" and ticks it. Go straight to Select for the password.
- **Home doesn't rebuild the rows on screen while you're in them** (so the highlight never jumps); new tiles show
  once you move to the menu and back. A refresh has to update the hidden rows and let that happen.
- **An app can open another Roku app with `roAppManager.LaunchApp(channelId, "", params)`** (tested on Roku OS
  on the TCL: YouTube opened). Sending ECP to the Roku itself (`/launch/...`, even `/query/...`) is refused (403 /
  empty). `IsAppInstalled(channelId, "")` says whether an app is there; there is no list of installed apps.
- **The Roku home screen is an "app" too:** ECP's active-app says `<app id="562859" type="home" ui-location="home">Roku
  Dynamic Menu</app>`. Recognise it by `type="home"`, not by its name or a missing id.
- **Ask for the total, don't count the page:** a played-items query with `Limit: 2000` returned exactly 2000; use
  `EnableTotalRecordCount` and `TotalRecordCount`.
- **To test "server unreachable", stop the container for three minutes** and screenshot the TV every 10 seconds;
  change a plugin setting in its XML while Jellyfin is stopped to trigger a server-side notice, then put it back.
- **Phones and TVs aren't always on the same network.** The phone remote first used the address the TV uses, which
  a phone on another Wi-Fi or VLAN can't reach. Anything a phone opens needs an address the admin can set (usually
  the proxy's), with the TV's address only as the fallback.
- **A copy of a live stream can go bad while its source stays up.** When Dispatcharr failed over to a backup feed
  mid-stream, the long-running `-c copy` ffmpeg kept going but lost about three quarters of the frames (75 frames
  in 5-second segments instead of 300), so the picture looked like a slow connection. A fresh connection was
  perfect. Measure the output (frames per segment), not just whether the process runs, and restart in place with
  `append_list` so the playlist continues after an `#EXT-X-DISCONTINUITY`.
- **The queue's copy of an item isn't the item.** Episodes queued from a show's page lacked `SeriesId` and
  `MediaStreams`; fetch the item when they're needed.
- **Encode the way the server is set up to.** Multiview's grid used libx264 regardless of the server, and took
  eight CPU cores on a server with an NVIDIA GPU set up for NVENC in Jellyfin. Read Jellyfin's EncodingOptions
  (hardware type, VA-API device, preset) every time, and fall back to the CPU only when the GPU encoder won't start.
- **GitHub's "latest release" skips pre-releases.** Stingray's releases are pre-releases, so `/releases/latest`
  answers 404; list `/releases` and take the first that isn't a draft.
- **A Roku's installer drops the upload to ask for the password.** .NET's built-in digest support sends the body
  first, gets a 401 mid-upload and the connection closes ("Error while copying content to a stream"). Ask with an
  empty request first, answer the challenge yourself, then upload once. And never word an unknown error as a
  guess ("Is developer mode on?"): show the real one.
- **Check where a plugin lives before replacing it.** The user moved to the catalogue, which installs to
  `plugins/Stingray Server_<version>`; a script copying into the old folder failed after stopping Jellyfin and left
  it down. Look first, and start Jellyfin again whatever happens.
- **The Roku's form reader needs quoted field names.** `MultipartFormDataContent` writes `name=mysubmit`; the Roku
  answers 200 with "Form Error: mysubmit Field Not Found". Set each part's Content-Disposition with quoted names.
  And an unrecognised 200 answer is not a success: report it as a failure and log the page.

## 2026-12-24: TV tests of 0.18–0.20

- **FormatJson and key case.** An associative array written as a literal (`{ TmdbId: 1 }`) came out of
  `FormatJson` with lower-case keys on a Roku. Set keys one by one (`aa["TmdbId"] = 1`) when the server
  expects capitals, and make the server accept any case anyway.
- **Seeking resumes playback.** On Roku, setting `seek` on a paused Video starts it playing again. Code that
  pauses and then seeks (Watch Together's Pause command) leaves the video playing. Seek first, then pause once
  the player reports playing at the new position.
- **Messages before a reload vanish.** Anything shown just before stopping and reloading a video is hidden
  by the reload; keep it and show it when the video plays again.
- **Switch User and background video.** A video playing behind the menus kept playing after Switch User and
  reported its progress as the next person. Stop background video before switching.
- **Sign-in form.** After the user name, the form moves to the password box by itself; on some Rokus
  "Save Credentials" starts ticked. Check both before pressing Submit when driving it over ECP.
- **Jellyfin's Update Plugins task runs at start-up.** A restart fetches a newer catalogue version; a second
  restart loads it.

## 2026-12-24: Watch Together and other fixes (0.20.3)

- **Types Roku refuses silently.** `video.seek = x` needs a Float: a LongInteger / Integer (e.g. ticks divided
  by 10000000) is refused with "Type mismatch" in the debug console and nothing happens. A Timer's `duration`
  is the same. Divide by `10000000#` / `1000#`. The debug console (port 8085) shows these errors; read it.
- **Item nodes without `startingPoint`.** Search results (SearchData) had no `startingPoint` field, so
  `setTopStartingPoint` failed and every reload started from 0. The queue now adds the field when missing.
- **Restart after stop.** Setting `seek` while a Video is stopped is often ignored; set `content.PlayStart`.
- **Focus after an overlay.** Walking `focusedChild` to the deepest node goes inside lists (ArrayGrid); giving
  focus back there leaves keys going nowhere. Stop at the list.

## The Options (*) key while a video plays (0.20.10)

While any Video node is playing, even one hidden behind a screen and without focus (Stingray's channel carrying on
behind the guide), Roku keeps * for its own Options panel (Volume mode, Accessibility); the app never receives it.
The guide's TimeGrid also swallows Instant Replay. Play does get through, so the guide opens its options on Play
while a channel plays behind it, and says so in its hint. Found by logging every key the screen received.

## Jellyfin series recordings (0.20.10)

Jellyfin's Timers/Defaults sets RecordNewOnly = !program.IsRepeat and SkipEpisodesInLibrary = RecordNewOnly, so
Record Series on a new episode skips reruns of episodes you lack, and on a rerun records everything, even episodes
you have. SkipEpisodesInLibrary matches a library series by name and an episode by season and episode number
(programmes without them are never skipped); with it on, timers sharing a ShowId are recorded once, except ShowIds
ending 0000 (films), so a film set as a series rule records every airing. Tested: Friends, 86 airings, 228 episodes
in the library: exactly the 3 missing ones were scheduled.

## Jellyfin 12: a cancelled series episode still records (0.20.11)

DefaultLiveTvService.CancelTimerInternal marks an episode of a series recording Cancelled and saves it with
TimerManager.AddOrUpdate(timer, resetTimer: false), which leaves its in-memory start timer running; the fired
handler never checks the status, so it records anyway unless the server restarts first. Saving the timer again
(POST /LiveTv/Timers/{id}, which only copies the padding) goes through TimerManager.Update, which stops the start
timer and, seeing Cancelled, doesn't restart it. Stingray's cancel does that, and Stingray Server's episode guard
does it for every cancelled series episode. (Found through the JellyDVR plugins' notes, then checked in Jellyfin's
source.)

## Jellyfin skips an episode for any copy, however short (0.20.12)

With SkipEpisodesInLibrary, IsProgramAlreadyInLibrary only asks whether a library episode with that series name,
season and episode exists: a 7-minute stub of a failed recording counts. Saving a series recording re-plans at once,
so every airing of that episode is cancelled. The episode guard counts a recording only at 80% of the airing and
schedules the next airing of such an episode (once). Scheduling a cancelled airing again (CreateTimer) marks it
manual, and Jellyfin's series refresh never cancels manual timers.

## A restart cuts a recording in two (0.20.20)

Restarting Jellyfin while it records ends that recording's file; after the restart Jellyfin starts the timer again
into a new file, so one airing becomes several pieces (Harry Potter on 25 December: six pieces from three plugin
updates). Stingray Server's Restart when it's safe waits until nothing records, nothing starts within 10 minutes and
nobody watches, then calls ISystemManager.Restart(). Updates should go through it, not the dashboard's Restart.

## Installing on a Roku from code (0.20.23, 0.20.24)

- A sideloaded app can install onto its own Roku: POST the zip to `http://127.0.0.1/plugin_install` with digest
  authentication (user rokudev). The TV replaces the app at once, so the request never returns on success.
- The installer refuses an unsigned upload while the body is still being sent, which breaks .NET's
  HttpClient digest retry ("Error while copying content to a stream"). Sign in first with a small GET, then upload.
- It wants quoted form field names (`name="mysubmit"`), which .NET's MultipartFormDataContent leaves out.
- Stingray's releases are marked pre-release, so GitHub's `releases/latest` is 404: list the releases instead.

## A Task node already has a "state" field (0.20.25)

Every Task node has a built-in, read-only `state` (init, run, stop, done). An interface field named `state` is
silently ignored: setting `m.top.state` in the task does nothing, and the screen reads the task's own run state.
0.20.23's update check reported its result there, so the update was never offered. Use another name (`outcome`).

## On-demand .strm films on a Roku (0.20.31)

- Jellyfin marks a .strm item's source as remote (IsRemote, Protocol Http) and the app played MediaSources[0].Path
  directly. That address is whatever the plugin wrote, often a Docker name (`http://dispatcharr:9191`) the TV can't
  resolve. Play them through Jellyfin instead.
- Jellyfin's plain static pass-through of a remote MP4 stalls on the Roku at about 13% when the file's moov index is
  at the end. Asking PlaybackInfo with EnableDirectPlay=false and EnableDirectStream=false gives a TranscodingUrl
  (HLS); Jellyfin's FFmpeg seeks the remote file itself and the film started in about 9 seconds.
- A .strm source's Container is "strm" only until Jellyfin probes it; then it's the real one ("mp4"). Detect it by
  IsRemote + Http + not an infinite (live) stream.
- Many of a provider's duplicate VOD entries are dead (HTTP 404 at the provider); about two in three of the films
  listed more than once failed in a sample of 20, against one in ten of the rest.

## Watch Together needs the socket first (0.20.34)

Jellyfin takes SyncPlay/New and SyncPlay/Join only from a session whose WebSocket is connected. Posting them right
after starting the SyncPlay task, before it connects, does nothing (no error, no group). Queue the request and send
it from the "connected" callback.

## Jellyfin stream addresses and item ids (0.20.35)

Jellyfin's /Videos/{id}/stream (and the HLS and audio stream routes) answer without a sign-in. Item ids aren't
random: an item's id is MD5(UTF-16LE(type full name + file path)) as a GUID (checked on four items:
"MediaBrowser.Controller.Entities.TV.Episode" + "/tv/..."). Published advisories assume the ids can't be guessed.
Stingray Server's StreamGuard (an IStartupFilter middleware) asks IAuthorizationContext for a valid sign-in on those
routes. Any token value passes Jellyfin's own anonymous endpoint, so presence alone isn't a check.

## Dispatcharr: new channels join every line-up unless told (0.20.38)

`POST /api/channels/channels/` adds the new channel to **every** channel profile when `channel_profile_ids` is
left out (Dispatcharr keeps that for backward compatibility); `[]` means none, `[id]` only that one. A new profile
likewise starts with every channel unless `start_empty: true`. Stingray's local stations always pass both, or
they'd appear in every tuner, the adult one included.

Local stations' data: FCC LMS `facility.dat` (service codes DTV full power, DCA Class A, LPD low power; status
LICEN/LICRP/LICSL) placed by the community of license against the Census place gazetteer, ZIPs from the Census ZCTA
gazetteer. Both public domain; Nielsen market tables (the usual "ZIP to DMA" files) are not, so they're avoided.

## Roku uploads: a fresh connection after the challenge (0.20.39)

The Roku's `/plugin_install` closes the connection after its 401 digest challenge. .NET's HttpClient pooled that
connection and wrote the upload into it: "Error while copying content to a stream", fine on a retry. Probe with
`Connection: close`, upload with a separate client (no pooling) and `Expect: 100-continue`. Tested 5/5 on two TVs.

## Dispatcharr guide matching for locals (0.20.39)

`/api/epg/epgdata/` ignores `epg_source` and returns all entries (70k, about 1 s). Fuzzy `match-epg` is unreliable
for locals (network feeds, Pacific feeds); Schedules Direct names entries by call sign (KNVA, KNVA-DT, KTFO-CA), so
exact call-sign lookup is right. Schedules Direct only has stations in the account's chosen line-ups.

## Dispatcharr reads a channel's programmes only through set-epg (0.20.41)

Dispatcharr's `refresh_epg_programs` signal fires only when a channel is saved with `update_fields` naming
`epg_data`. `POST /api/channels/channels/{id}/set-epg/` does that (and handles Schedules Direct); a plain PATCH of
`epg_data_id` doesn't, so the channel shows no programmes until the source's next full refresh. Jellyfin's guide
refresh then needs a few minutes' head start.

## A guide source for US locals

EPGShare01's `epg_ripper_US_LOCALS1.xml.gz` (about 58 MB, daily, about 5 days) covered 1,843 of the 1,908
full-power and Class A US stations tested, named by call sign (KNVA-DT, KTFO-CD). Schedules Direct allows four
line-ups per account, so it can't cover a country.

## Dispatcharr's guide read can outlast a fixed wait; commas break M3U names (2026-12-28)

- After `set-epg`, Dispatcharr reads the programmes in the background. With a large source (a provider guide that
  also carries the US Locals entries) this took over 3 minutes, so a Jellyfin refresh at 3 minutes found none.
  Stingray now refreshes at 4 and 15 minutes.
- The FCC network field can list sub-channel networks ("NBC, ME-TV"). In an M3U `#EXTINF` line Jellyfin takes the
  name after the last comma, so "NBC, ME-TV, 11 (WPXI)" became "(WPXI)". Keep channel names comma-free.
- The real cause, found later the same day: Jellyfin's XMLTV provider re-reads its downloaded copy
  (cache/xmltv/<provider id>.xml) for an hour (`_maxCacheAge`), so any refresh within the hour misses new
  channels. Stingray deletes that copy before refreshing. Admins refreshing by hand can hit the same thing.

## The repo ignores every .svg file

`.gitignore` starts with `*.svg`, so a new SVG (such as Stingray Web's icon) is silently left out of a commit and the
server build fails in CI with "Could not find file ... .svg" for the embedded resource. Add new SVGs with
`git add -f`, and check `git ls-files` for every embedded resource before tagging.

- **Switching Multiview's sound without a gap.** (0.20.59 / Server 0.37.9) The grid used to carry one channel's
  sound, so changing it rebuilt the stream. Now the grid is a master playlist: the picture (v.m3u8) plus one
  soundtrack per channel (a0.m3u8-a3.m3u8, an EXT-X-MEDIA audio group, the chosen one DEFAULT=YES). The Roku lists
  them as availableAudioTracks (named audio_1, audio_2... in channel order) and switches with `audioTrack`, and the
  server keeps the same stream when only the sound changes. Things that had to follow: `?from=N` on a master
  playlist is passed on to every playlist it names (the segment numbers of picture and sound line up, both cut every
  2 s); the TV's start-point lookup reads the picture playlist; segment names are v000123.ts / a0000123.ts. ffmpeg
  refuses to start (straight away) when a channel has no sound at all, so the server then falls back to one soundtrack.
- **Testing streams on the Roku:** a Roku won't play HLS packed inside a channel (pkg:/ gives state "error"), so a
  test stream needs a web server the TV can reach.

## Event channel names without a time (2026-12-29)

Providers leave an event's name on its channel after the event is over, often with no date or time ("BOXING 01 : Paul
v Doumbe"). Listing such a name as the programme for the whole day made the guide promise something the stream
didn't have (the provider shows its own "temporarily unavailable" card). An event with no time is now listed as
"Time not listed: …" in the placeholder category, which On Now and the sports rows leave out. Bare 24-hour times
("15.00", "20:00 Team vs Team") are read; with a dot only times on the five minutes count, so "12.29" stays a date.
An event with a time but no date is still taken as today, so a stale name with a time can still look live.

## Matching provider streams to networks (2026-12-29)

- Providers name one network many ways ("US: HBO 2", "USA  HBO EAST", "(US) (H) HBO West"), and each stream carries
  the provider's own guide id ("hbo2.us", "hbowest.us", "showtime.us+3h", "HBO.West.us2@es_all"). Fold both to a key
  and match exactly against a catalogue of names and past names; the guide id is the better signal for East or West.
- Prefixes need care: "USA" must be tried before "US", or "USA FANDUEL..." folds to "afanduel...".
- "West" is sometimes part of a name (FanDuel Sports West, ...Southwest) and "west" is inside "Westerns": try the
  whole name first, and never treat "western(s)" as the West feed.
- The provider's labels can be wrong in both name and guide id: its "Adult Swim (West)" was Canada's Adult Swim. Only
  the picture tells, hence the guide check (a still beside each guide's "on now").
- Dispatcharr keeps programmes only for guide entries a channel uses; to see what another entry says is on, read the
  XMLTV file Dispatcharr downloaded (media/cached_epg), which only code inside Dispatcharr can do.
- US premium networks have East and West feeds only; Central and Mountain watch East ("8/7c"). Unlabelled is East.

## Group headings in a Roku side menu (0.20.77–0.20.79)

Headings as list entries that the highlight "steps over" don't work on Roku: a jump made from inside the list's
itemFocused callback is not reported back (the screen keeps the old entry's content) and races the focus
animation, and animateToItem swallows presses that arrive while it runs (fast presses lose one per heading).
MarkupList doesn't support ContentNode sections either (they render as entries). What works: a one-column
MarkupGrid with rowHeights, the first entry of each group given a taller row that draws the heading above it.

## TV guide speed (0.20.80)

Measured on a Premiere+ with ~300 channels: the server answers every guide request in under 0.1 s; the time is all
on the Roku. Setting a ContentNode field that has an onChange handler (JFContentItem's `json` → setFields) from a
Task costs a render-thread rendezvous: ~0.5 ms per node, so thousands of programmes took seconds. Set the fields
directly with one setFields() and keep the record in a field without a handler (ScheduleProgramData.liteJson), or
set a flag the handler checks first (ChannelData.precomputed). And never append ~1,000 nodes to a TimeGrid in one
render-thread callback (70–300 ms freezes): queue them and merge ~120 per 30 ms Timer tick.

## A smaller guide download didn't make the Roku guide faster (2026-12-29)

Stingray Server 0.47.0 added a compact programme feed (field names once, then rows): half the bytes of Jellyfin's
LiveTv/Programs for the same channels. Timed on a Roku Premiere+, alternating runs, it was no faster (first paint
2.07 s against 1.92–1.95 s; download and read per 60-channel batch 100–270 ms against 60–260 ms). The Roku parses
JSON natively and quickly, and the server took longer to build the feed than Jellyfin's own reply. The time goes on
creating the guide's nodes, not on the download. The Roku app went back to LiveTv/Programs in 0.20.85; the endpoint
stays on the server, unused. Measure before building a speed-up.

## Where a Roku's time goes (home screen, 2026-12-29; corrected the same day)

The first version of this entry stated remembered Roku behaviour as fact, without reading Roku's documentation. That
broke this project's research-first rule. It has been rewritten against Roku's own docs (github.com/rokudev/dev-doc,
tag v2.0: core-concepts/threads.md, performance-guide/sgnode-access.md, performance-guide/optimization-techniques.md,
references/scenegraph/list-and-grid-nodes/rowlist.md). Each claim is marked **[docs]** (Roku documents it),
**[measured]** (timed on a Roku Premiere+ in the guest room) or **[assumed]** (neither, still to check).

What the docs say:

- **[docs]** Task nodes are owned by the render thread, "including threads launched by the Task node itself", so a task
  reading its own `m.top` fields waits for the render thread every time. So does every access to `m.global`, and each
  dot in `x.y.z` on a render-owned node is a separate rendezvous (`m.global.session.user.id` is three).
- **[docs]** Every read or write of a node field copies the data; reading `m.global.session` or `node.json` copies the
  whole value each time. Roku's advice: "read field values just once into a local variable".
- **[docs]** A rendezvous costs about 100–200 µs on typical hardware, but the task is blocked until the render thread
  answers, so while the render thread is busy each one waits that long.
- **[docs]** Nodes a task creates are owned by that task: setting their fields does not rendezvous, and observers on
  them run in the task. (The optimisation page also says `onChange` "is usually executed on the render thread", in the
  context of a task's own fields; for a task-created node with an `onChange` handler, where it runs is **[assumed]**
  to be the task, from the threads page, and not measured.)
- **[docs]** For smooth animation, all BrightScript on the render thread must finish within 16 ms per frame.
- **[docs]** `variableWidthItems` on a RowList "is only supported when rowFocusAnimationStyle = fixedFocusWrap"; the
  home rows use `floatingFocus` and set it for programme rows. Not yet looked into.
- **[docs]** Tools: the `sgrendezvous` ECP commands and `logrendezvous` (port 8080) count rendezvous and their
  durations; Perfetto traces show copies and rendezvous. These are better than ad-hoc timing prints.

What was measured, and what fixed it (0.20.86):

- **[measured]** One read of `m.global.session` on the render thread: about 0.45 ms. Home tiles made six per redraw
  for their colours, and read `itemData.json` up to ten times. Reading each once took a tile redraw from 12.3 ms to
  5.5 ms.
- **[measured]** Continue Watching's task took 8.9 s although its request took 0.26 s. Building its items as plain
  data in the task and making the nodes on the render thread (`homeStub` / `homeNodes`) brought it to 1.5 s. **Why**:
  the first version of this entry said the item's `onChange` handler (`setData`) ran on the render thread. Per the
  docs above it more likely ran in the task, and what waited was the `m.global` reads inside it (each image URL read
  the server address from `m.global.session`). The fix works either way; the stated cause was wrong. **[assumed]**
  until measured with `sgrendezvous`.
- **[docs + measured]** The home task read `m.top.itemsToLoad` up to 31 times to choose its loader; the guide's
  channel task read `m.top.favoritesAtTop` once per channel; each request read `m.global` about 14 times for its
  address and sign-in header. Now read once (the server address has its own small global field,
  `stingrayServerUrl`, kept by `session.Update`). "Rendezvous aborted" errors at start-up fell from about 15 to 0–6
  per launch.
- **[measured]** The network is not the problem: requests the server answers in 30 ms take 30–300 ms on the TV, and a
  smaller download (0.20.84's compact guide feed) changed nothing.
- **[measured]** Scrolling the home rows once they have loaded (25 presses) sets tile content about 230 times, with
  only 2–3 freezes (0.7–0.9 s in all), at about 35 fps. Earlier figures (380 redraws; "12 s of freezing before, 5–8 s
  after") were **wrong**: port 8085 replays the whole session's log when you connect, so those runs counted start-up
  too. Read the log only from the point the test starts. The first version of this entry also blamed "fixed-focus
  rows redrawing every tile on each press"; that was **wrong** for sideways movement (the home rows use
  `floatingFocus` sideways and `fixedFocus` vertically).
- **[measured]** The menu's first real layout takes about 0.6 s (setting its content); about 0.14 s of that is the
  entries' own `init`. That the rest is font loading is **[assumed]**.
- **[measured]** Each row arriving costs 0.3–0.6 s of render time, mostly inside the RowList. Applying the rows that
  arrive within 0.15 s of each other in one callback (tested, not kept): total freeze barely changed (7.7–8.0 s to
  6.7–7.3 s), the longest freeze grew (1.1 s to 1.5 s) and Next Up appeared later (4.1–4.5 s to 4.9–5.1 s), though
  rendezvous waiting fell by a third. So several rows placed in one callback are **not** laid out once.
- **[measured, with `sgrendezvous`]** At start-up there are about 1,150 rendezvous, adding up to about 50 s of waiting
  across tasks; one line, `get_url`'s single read of `m.global.stingrayServerUrl`, waited 260 times for 13–16 s in all
  (61 ms each instead of the documented 0.1–0.2 ms) because the render thread was busy. 0.20.87 stopped `APIRequest`
  reading it twice per request (260 to 183 waits).
- **[measured]** The home spotlight asked for the whole item (about 33 KB for a film, with chapters, media sources
  and cast) for every item the highlight passed. 0.20.87 asks for only what it shows (about 1.3 KB) once the highlight
  has rested 0.3 s: rendezvous waiting while scrolling fell from 3.8–3.9 s to 2.1–2.2 s, but frame rate (about 35 fps)
  and freezes did not change. What limits scrolling now is the spotlight redrawing itself about six times per press
  (about 58 ms per press, against the 16 ms frame budget).
- **[measured]** Per press while scrolling, the spotlight runs once (`showItem`, about 10 ms on the render thread) and
  once more when the plot arrives after the highlight rests. An earlier claim that it redraws "about six times per
  press" divided a count of all its function calls by the presses, and was **wrong**. Keeping the backdrop still while
  scrolling did not change the frame rate either (34–36 fps without, 35.5–37.5 with): neither the spotlight's code nor
  its backdrop is what holds scrolling near 35 fps. What does is **unknown**.
- **[community, unconfirmed]** A developer reports (Roku forum thread 11684, Oct 2026, Roku OS 16.0.4, no staff reply,
  no timings) that `appendChildren` or `replaceChild` on the focused RowList row lays the row out again and gives every
  visible item component new content (images reload, the row flashes, a held scroll stops); setting fields on items
  already in the row rebinds only those items. Their workaround, after SGDEX's pagination: fill rows with placeholder
  items and update them by setting fields. The home screen replaces whole rows on every refresh (Tuned In every 30 s,
  Watching Now, returning home); not yet measured here.
- **Where the platform comes from:** BrightScript began at BrightSign (Roku's former signage sister company); it is
  BASIC-derived with objects (Roku compares it to Python, BASIC, Ruby and Lua), compiled to bytecode on each load and
  interpreted, with no JIT. Roku OS, SceneGraph and the interpreter are proprietary and unpublished (Roku's only open
  OS, Roku LT, runs in remotes); `brs` and the BrightScript Simulation Engine are independent re-implementations. So
  the sources are Roku's docs (rokudev/dev-doc), the RokuCommunity guide (rokucommunity.github.io/roku-guide; e.g.
  task threads run about 6:1 slower than the render thread in the author's own benchmark), developers' forum
  reports, and measurement on the TV.
- **[measured, with graphics-frame-rate]** What holds home scrolling near 41 fps is **graphics compositing, not
  BrightScript**. Roku's own home screen scrolls at 55-60 fps on the same box, so the hardware can do it. The home
  spotlight stacks several see-through full-screen layers (the backdrop poster, a darkening rectangle, and three fade
  images), all re-blended every frame while the row animates under them. Removing them all: ~51 fps (+10, but that is
  the whole look). Folding the darkening rectangle into the backdrop by tinting the poster's `blendColor` instead of
  drawing a rectangle over it (one fewer full-screen blend, identical appearance): ~43 fps (+2, consistent; kept in
  0.20.88). No effect: whether the spotlight follows on every keypress or only once the highlight rests; decoding the
  backdrop at its drawn size vs 1280x720. **Lesson**: on this class of box, each translucent full-screen layer
  composited every frame costs a few fps; the lever for scroll smoothness is fewer blended layers, not faster script.
- **[measured]** Hold a key with ECP `/keydown/<key>` ... `/keyup/<key>` and sample `/query/graphics-frame-rate`
  every 0.4 s: the cleanest way to read steady-state scroll fps (ignore the first sample, which catches the start).
- **[docs]** Tools that work: `POST :8060/sgrendezvous/track`, `GET :8060/query/sgrendezvous` (every second: it keeps
  1,000 events), `POST :8060/sgrendezvous/untrack` (the docs' example path `/query/sgrendezvous/track` returns 404;
  the table's `/sgrendezvous/track` works), and `GET :8060/query/graphics-frame-rate` (Roku OS 12+; 0 fps when nothing
  is moving, so only meaningful during animation).

Results **[measured]**, Continue Watching on screen after starting the app: 15.0 s before, 4.0 s after; screen frozen
9.9 s of the first 15 s before, 7.3–8.9 s after; scrolling 25 presses froze the screen 12.0 s before, 5–8 s after.
