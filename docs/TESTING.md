# How Stingray is tested

Last updated for Stingray 0.20.3 and Stingray Server 0.24.1.

Stingray is tested on real Rokus against a real Jellyfin server, and the plugin's logic has automated tests. This
page says what's tested, how, and what isn't tested yet. Numbers are counted, not estimated.

## The plugin: automated tests

`server/build.sh` builds Stingray Server in Docker and runs its test suite before anything is released: **171 tests
in 17 test files**, all passing. They cover the parts that can be checked without a server:

- Live TV: playlist trimming that keeps discontinuity markers, segment health (when a channel is repaired), the next
  channel for faster surfing, Dispatcharr's answers and errors;
- Multiview: layouts, ffmpeg arguments, encoder choice from Jellyfin's transcoding settings (GPU kinds, CPU fallback);
- Rokus: the installer's sign-in (checked against RFC 2617's own example) and the form it sends, address ranges for
  "find Rokus", release versions, Stingray as the home screen;
- what TVs may store (settings, hidden channels, My List titles) and what's refused;
- Requests: turning Seerr's answers into what the TV shows;
- the Doctor's rules (Rokus, encoder fallbacks, repairs, Skip Intro, plugins installed by hand);
- reminders and keyword alerts, per-show audio and subtitles, On This Day, the phone remote's address and QR code,
  Comskip markers.

Not covered by automated tests: the encrypted developer-password store and the crash-report rule (both checked by
hand).

## The app: built and checked

`tools/build.sh` builds `stingray.zip` with BrighterScript, which type-checks and lints every file; a build with an
error or warning isn't released. There are no automated tests that run the app itself: Roku apps only run on a Roku.

## On real TVs

Each change is installed on two test Rokus and tried by hand before it's released:

| TV | Model | Screen | Roku OS |
|---|---|---|---|
| TCL Roku TV | 32S327 | 720p | 16.0.4 |
| Roku Premiere+ | Premiere+ | 1080p | 16.0.4 |

The rules for those tests:

- **A test account**, not the owner's: anything that changes what someone has watched, requested or saved is done
  as a separate Jellyfin user, signed in without saving its password on the TV.
- **Look before installing.** Each TV is checked for something playing or paused before an install or a server
  restart, and left alone if it is. A third TV in the house is never touched.
- **Screenshots and the Roku's debug log.** Each step is checked with a screenshot of the TV, and Watch Together and
  playback problems with the Roku's debug console (port 8085), which shows errors the app itself can't. Two of the
  worst Watch Together bugs were found only there.
- **The server's own log**, to confirm what the TV did (which channel opened, what Dispatcharr answered, which
  account a playback was saved under).

### Tested on the TVs (December 2026)

| Release | Tested |
|---|---|
| 0.18 | The spotlight and cards in all six layouts; the new Settings screen; Movies, Shows, Home, Live TV |
| 0.19 / Server 0.23 | Bad picture (Dispatcharr's answer, the channel restarted, playback carried on); night mode on and off, kept after a restart; the server's conversion for night mode (picture copied, sound converted) checked through the API |
| 0.20 / Server 0.24 | My List titles not in the library (add, show, open, remove); "Who's watching?"; settings sent to and taken from the server; Start on Live TV; the "Next" banner; faster surfing |
| 0.20.2 | Menu Size small and medium; the card swell no longer cut off |
| 0.20.3 | Watch Together on two TVs: started together, within half a second for over a minute, paused and resumed together; the screensaver no longer leaves the remote stuck; Live TV's controls fit |

## The demo server

The plugin's settings pages and status page are photographed on a separate demo Jellyfin server with free films,
made-up shows and a made-up TV service (`tools/demo/`), so screenshots never show anyone's real data. The same
server is used to try plugin updates from the catalogue before a real server gets them.

## Not tested yet

Honestly listed, so nobody assumes otherwise:

- **Crash reports sent by a TV** (receiving one is tested; a real crash hasn't happened since).
- **Lower quality when buffering** (needs a real slow connection).
- **A My List title moving into My List when it arrives** (needs a requested title to arrive).
- **4K Rokus and newer Roku OS versions** than 16.0.4.
- **Jellyfin versions other than 12.4.0.**

## What went wrong, and what changed

Mistakes and what was learned from them, many of them Roku quirks, are in
[docs/stingray/LESSONS.md](stingray/LESSONS.md). Each one led to a fix and, where possible, to a check that catches
it next time.
