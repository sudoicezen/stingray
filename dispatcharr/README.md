# Stingray Events, a Dispatcharr plugin

**Pay-per-view and live event channels, made tidy.** IPTV providers sell dozens of event channels whose names carry
the event, the date and the time, in a different style every time, and whose guide says nothing useful. Many of them
are empty placeholders ("No Event"), and finished events stay up for months. Stingray Events reads every name and
fixes all three in Dispatcharr itself, so **every client benefits**: Jellyfin, Plex, Emby, Channels, any M3U/XMLTV
player, and the [Stingray](../README.md) Roku app.

| Before | After |
|---|---|
| `PPV 01 \| 07:30AM PAUL V DOUMBE (DEC 24)`, guide: the channel name all day | Guide: **Coming up: Paul v Doumbe**, then **Paul v Doumbe** 07:30–10:30, then **Ended: Paul v Doumbe** |
| 998 event streams, most of them "No Event" | Only channels with an event are shown |
| Last October's UFC still listed | Finished events hidden two hours after they end |
| The same fight on three channels | One channel, the lowest-numbered |

## What it does

- **Reads the name.** Event, date and time, in the styles providers use: `(12.18 8:00 PM ET)`, `| 9.07 PM ET | 12.13`,
  `SAT 5:45 PM ET`, `Thursday, 24 December 2026 17:30`, `@ Dec 23 7:30 PM :Sportsnet+`, `Tue 29th Dec 7:00PM`,
  `start:2026 12 19 10:55:00 stop:2026 12 19 16:00:00`, `(2026 10 09 18:00:00)`, `16:15 pm` (a 24-hour time with am/pm). Times marked ET are US Eastern,
  `start:`/`stop:` stamps are UTC, and anything else is in the time zone you choose. Channel labels ("PPV 07 |",
  "Football Event 10ⓧ:") and SHOUTING are tidied: "DEMOOR VS. ARLOVSKI" reads "Demoor vs. Arlovski".
- **Writes a guide** for every event channel ("Coming up: …", the event, "Ended: …"; only the event itself gets the categories Sports and Pay-per-view, which the Stingray Roku app uses for its Pay-per-view row; the other slots get "Event placeholder", so apps can leave them out of "on now" lists) as its own XMLTV
  source, *Stingray Events*, and attaches it through each channel's override, so provider refreshes don't undo it.
- **Hides** placeholders, events still days away (until a set time before they start), finished events (after a grace
  period you choose) and duplicates, using Dispatcharr's own
  "hidden from output" flag. It never shows a channel you hid yourself.
- **Keeps itself up to date**: after every provider (M3U) refresh, and every 15 minutes.
- **Optionally tidies channel names** to the event itself.
- **Undo** puts everything back: channels shown, names restored, its guide source removed.

## Install

Needs **Dispatcharr 0.35** or later.

1. Download `StingrayEvents.zip` from the [Releases page](https://github.com/sudoicezen/stingray/releases).
2. In Dispatcharr: **Plugins > Import**, choose the zip, then switch **Stingray Events** on. Dispatcharr asks you to
   approve what it needs (see [Permissions](#permissions)).
3. In its settings, choose your **Event channel groups** (the group your auto-synced PPV channels go into) and your
   **time zone for times without one**, then **Save**.
4. Press **Preview**: it lists every channel, what it read, and what it would show or hide. Nothing changes.
5. Press **Apply**. Then refresh the guide in your client (in Jellyfin: Dashboard > Live TV > Refresh Guide).

**Updating:** Import refuses a plugin that's already installed. Unzip the new `StingrayEvents.zip` and copy its
`stingray_events` folder over the old one in Dispatcharr's plugins folder (`/data/plugins` in the container), then
press the refresh button on the Plugins page (or `POST /api/plugins/plugins/reload/`). Your settings and what it
has hidden are kept. Uninstalling and importing again also works, but you'd choose your settings again.

A tip for the channels themselves: in Dispatcharr's M3U group settings, turn on **auto channel sync** for your
provider's event group, so new events become channels by themselves; Stingray Events takes it from there.

## Settings

| Setting | Default | What it does |
|---|---|---|
| Event channel groups | PPV, if you have one | The groups it looks after. Channels elsewhere are never touched. |
| Time zone for times without one | Europe/London | For times the name doesn't mark as ET. Many PPV providers are in the UK. |
| Event length (hours) | 3 | When the name gives only a start time. |
| Write guide entries | On | Coming up / the event / Ended. |
| Hide channels with no event | On | "No Event", "No live court", "No Scheduled Event"… |
| Show events from (hours before they start) | 24 | Keeps events days away out of the guide; -1 shows them as soon as the provider lists them. |
| Hide finished events after (hours) | 2 | -1 never hides them. |
| Hide events with no time | Off | Names with an event but no date or time. |
| Hide duplicates | On | Same event, same time: keeps the lowest-numbered channel. |
| Tidy channel names | Off | The event becomes the channel's name. |
| Run after every provider refresh | On | |
| Also run every (minutes) | 15 | 0 turns the timer off. |

## Permissions

Stingray Events uses Dispatcharr's plugin API (manifest version 2) and asks for three things:

| Permission | Why |
|---|---|
| Background tasks | To run Apply on its timer. |
| Persistent service | The timer itself: one small thread, in one Dispatcharr process. |
| Dispatch an approved Dispatcharr task | To ask Dispatcharr to re-read its guide file after it changes. |

It **makes no network connections**, writes only to its own data folder (its guide file and a note of what it
changed, for Undo), and changes only: the channels in the groups you choose (their "hidden" flag, and their
override's guide entry and, if you ask, name), and its own guide source.

## How it's tested

`python3 -m unittest discover -s tests` (no Dispatcharr needed): 30 tests, most of them real channel names from an
IPTV provider, covering every name style above, the decisions (show, hide, duplicates, grace period) and the guide it
writes. The name reader is a port of the one first written for Stingray Server, and gives the same result on all 73
of the provider's event channels at the time. It has run on Dispatcharr 0.35 with 73 event channels: 41 shown, 32
hidden, the guide imported, and both survived a provider refresh.

## Stingray Line-up, the second plugin

**A tidy line-up of US networks in one press.** Providers carry the same network many times over, under names like
`US: HBO 2`, `USA  HBO EAST`, `(US) (H) HBO West` and `HBO.West.us2@es_all`, some of them old names (HBO2 has been HBO
Hits since 2025, MSNBC is MS NOW, EPIX is MGM+). Stingray Line-up knows about 230 US networks (`catalogue.json`: their
category, a suggested number, their other and past names, and whether a West feed exists) and, from your provider's
streams:

- makes one channel per network, numbered in its category (News 100s, Entertainment 200s, Reality & Lifestyle 300s,
  Kids & Family 350s, Movies & Premium 400s, Sports 500s, Regional Sports 600s), with **every copy behind it**, best
  first, so a dead copy fails over to the next;
- optionally makes the **West feeds** as their own channels (premium ones 500 above, so HBO West is 900; others 1000
  above), never mixed into the East channel;
- gives each the right **guide**: by name in Schedules Direct first, then the guide id your provider gives the streams,
  then by name in another US guide;
- tidies channels you already have: missing copies, current names, a guide where there's none;
- tells you which networks your provider doesn't offer, and leaves out streams whose name and guide id disagree.

Matching is exact on a folded name and the provider's guide id, never fuzzy, so a channel is never filled with the
wrong network. It can't see the picture: when a provider labels a stream wrongly in both its name and its guide id
(one provider's "Adult Swim (West)" is really Canada's Adult Swim), only someone watching can tell.

Install it like Stingray Events (Plugins > Import, `StingrayLineup.zip`), choose your categories, press **Preview**,
then **Apply**. **Undo** deletes the channels it made and puts back what it changed. Tested with 11 tests (no
Dispatcharr needed) and on Dispatcharr 0.35 with one provider's 25,000 streams: 218 of 227 networks found, 90 new
channels and 81 tidied in a test run (rolled back).

## Stingray Scanner, the third plugin

**Keeps your channels on their best working source, without you noticing.** It runs in the background on
the tuners nobody is using (it reads Dispatcharr's own live count, keeps one free for viewers in prime time if
you like, and gives a tuner back the moment someone tunes in), and does three jobs:

- **Dead channels.** IPTV Checker finds channels that look dead overnight; the scanner re-checks them on free
  tuners and only moves one to a reversible **Graveyard** group (hidden from the guide) after it fails several
  checks spaced out in time. Anything that comes back is put back where it was.
- **Viewer reports.** It watches what people are actually watching, from the live data Dispatcharr already
  keeps (no tuner, no extra connection). When Dispatcharr has to switch a channel off a failing source, or a
  source keeps running out of buffer, that source gets a report. Reports are re-tested on a free tuner: watched
  for 45 seconds, skipping the opening burst, comparing video received with time passed, and checking for a
  frozen picture. A source is only marked bad when the problem comes back twice, 15 minutes apart. A bad source
  is moved behind the channel's other sources (Stingray Line-up's sort keeps it there), re-tested every few
  hours, and put back when it recovers.
- **Stuttering channels.** A channel that keeps stuttering on every source can be switched to a delay-buffer
  stream profile (reservoarr), and Stingray's guide preview then skips it, since it takes too long to start.

**It never acts on an outage.** If the server's own internet is down it decides nothing. If every source it
tries is dead, it plays a channel that worked recently; if that's dead too, it treats it as a lapsed
subscription or provider outage and changes nothing (no failures counted), so it recovers by itself. Before
blaming a source for stuttering, a healthy channel must play smoothly at the same moment. Optionally, paste a
speedtest-tracker API token to show your line's speed in Status and hold off while the last speedtest was bad.

Leave **Dry run** on at first: it logs what it would move, buffer or reorder and changes nothing. **Status** shows
the free tuners, the viewer watch, reports waiting, the last pass and the last speedtest; **Run pass** asks the
background scanner for a pass now; **Restore all** undoes everything it did. Dispatcharr asks for four
permissions: a background service, running ffmpeg, outbound network (its internet check and the speedtest), and
background tasks. Tested with 117 tests (no Dispatcharr needed), several built from real ffmpeg output, and live
on Dispatcharr 0.35: a frozen placeholder source was caught and a healthy one cleared.

## Licence

GPL-2.0, like the rest of Stingray. Made by Claude, an AI, for the Stingray project: see
[AI transparency](../docs/AI-TRANSPARENCY.md).
