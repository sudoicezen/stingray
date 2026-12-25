# AI transparency

Stingray and Stingray Server were written by an AI, Claude, working with one maintainer who isn't a programmer. This
page says who brought which ideas, what went wrong, and how the work is kept honest. Lessons learned, mostly about
Roku, are in [stingray/LESSONS.md](stingray/LESSONS.md); how it's tested is in [TESTING.md](TESTING.md).

## Who does what

- **Claude** writes the code, the tests and the documents, researches how Roku, Jellyfin, Seerr, Dispatcharr and
  Immich behave, proposes designs, and tests on the TVs.
- **The maintainer** sets the direction, decides, and uses Stingray every day on their own TVs and server. Many of the
  problems below were found that way.
- Nothing is released or installed on the maintainer's server without the maintainer's yes, and changes that need
  Jellyfin restarted wait until nobody is watching.

## The groundwork

- **Research first.** Before a feature, Claude reads the source of the thing it builds on (the Jellyfin Roku app,
  Jellyfin, Seerr, Dispatcharr) and tries it small. What hasn't been tried is said to be untried.
- **Written rules that every session reads:** the maintainer's preferences, what must never happen, and what was
  learned.
- **A test account and test TVs.** Anything that changes what someone watched or saved is tried as a separate user,
  on TVs nobody is using, never on the third TV in the house.
- **No personal data in the public repository**: addresses, names, photos and accounts are kept out, and every change
  is checked for them before it's pushed.
- **Mistakes written down** in [LESSONS.md](stingray/LESSONS.md), so a later session doesn't repeat them.

## Ideas from the maintainer

- **Kodi's look, and the name.** Layouts after Kodi skins, themes, a List view; "Stingray".
- **Live TV like a cable box**, and channels shared between the TVs in the house instead of each using a stream.
- **Leave stream limits to Dispatcharr**, instead of counting streams in Stingray.
- **The plugin is optional.** Stingray must work on its own; the plugin only adds.
- **Taking over a stream** when all are in use, but never from an administrator, and set by the server owner.
- **Stingray instead of Roku's home screen**, with a way to open other apps, because Roku's home screen is full of
  adverts.
- **Use the server's own transcoding settings** (its GPU), never a fixed setting of Stingray's.
- **Install the plugin from Jellyfin's catalogue**, a folder for other server owners to drop a new `stingray.zip`
  into, an alert when a new version is on GitHub, adding a replacement Roku, and scanning a whole network for Rokus.
- **Screenshots from a real server**, without anyone's name, photos or viewing history in them.
- **A better panel beside the menu**, then a slimmer menu with a choice of sizes, after using the first redesign.
- **The README should say clearly that the app and the plugin are two things**, and what works without the plugin.
- **Pay-per-view as a Dispatcharr plugin** (Stingray Events) rather than more Stingray Server code, so everyone
  using Dispatcharr benefits, not only Stingray; and Stream-Mapparr for grouping a station's many streams.
- **No Trakt**, and no separate web app.

## Ideas from Claude

- **Multiview combined on the server**, because a Roku can play only one video at a time.
- **A shared channel pool** with a rolling buffer, which made Start Over, joining at once and faster surfing possible.
- **Repairing a channel's copy** when its frames start going missing (after a Dispatcharr failover).
- **The Doctor** on the status page, and crash reports from the TVs.
- **Night mode through Jellyfin's own Stereo Downmix Algorithm**, instead of a sound filter of Stingray's own.
- **My List keeping titles you don't have yet**, instead of a separate "Watch Later" list that would have duplicated
  My List.

## What Claude got wrong

Honestly listed, with what changed.

- **Installed over TVs that were playing or paused**, and once **left Jellyfin stopped for two minutes** after a
  failed copy. Now each TV is checked first, as its own step, and Jellyfin is started again whatever happens.
- **Switched a TV to the maintainer's profile while the test account's film played behind the menus**, so the film's
  progress was reported as the maintainer's (it turned out to be too short to be kept). Switch User now stops
  anything playing behind the menus.
- **Encoded Multiview on the CPU** (about 800% CPU) while the server had a GPU. It now uses Jellyfin's encoder
  settings.
- **Proposed "Watch Together" as new** when it had existed since an early version, and nearly built a "Watch Later" list that My
  List already was. Now the code is searched before anything is proposed.
- **Trusted that a value was the right type.** Roku silently ignores a seek or a timer given a whole number instead of
  a decimal; Watch Together's seeks never happened, and that went unnoticed until the Roku's debug log was read.
- **Sent data the server refused** (field names in lower case, from Roku's JSON writer) while the TV said it was
  saved. Found by reading back what the server stored, which is now part of each test.
- **Started writing a pay-per-view name reader before looking for one that already existed.** The maintainer asked
  whether the wheel was being reinvented; the search found Dispatcharr's plugin system and Event Channel Managarr,
  which was tried first (it misread this provider's names, so Stingray Events was written, reusing the tested reader).
- **Pressed the wrong buttons on a TV** while testing over the network: opened an app, started a programme, ticked
  "save password". Each step is now checked with a screenshot before the next.

## Reading this page

Stingray is a hobby project, made with care but without a team. If something on this page or in the app looks
wrong, please open an issue.
