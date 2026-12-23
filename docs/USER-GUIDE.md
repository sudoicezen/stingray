# Stingray user guide

How to use Stingray with a Roku remote. For installing, see [INSTALL.md](INSTALL.md).

## The home screen

The menu lists Home, your libraries, and Stingray's own entries: Photos, What should I watch?,
Multiview (after you've used it), Watch Together, Search, Switch User and Settings.

| Button | What it does |
|---|---|
| Up / Down (or Left / Right, depending on the layout) | Move along the menu. The rows follow the highlighted entry. |
| Right (Estuary), Down (Arctic, Bingie), Up (Aeon Nox), Left (Estuary Right) | From the menu into the rows. |
| The opposite direction, or Back | From the rows back to the menu. |
| OK | Open the highlighted item or menu entry. |
| Back (on the menu) | Asks whether to leave Stingray. |
| Replay (↻) | Bring a video playing behind the menus back to full screen. |

When a video plays behind the menus, **Now Playing** appears at the top of the menu as another way back.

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

## Live TV

| Button | What it does |
|---|---|
| Left / Right, or Channel Up / Down | Change channel. Press quickly to surf: the banner moves along and only the channel you stop on is tuned. |
| Up | The TV guide over the lower part of the picture; the channel keeps playing above it. |
| OK (in the guide) | Watch the highlighted channel. |
| Play (in the guide) | Watch the highlighted channel together with this one (**Multiview**). |
| Back (in the guide) | Close the guide. |
| Replay (↻) | Back to the last channel. |
| Rewind | Sleep timer: each press goes 30, 60, 90, 120 minutes, then off. Playback stops when it runs out. |
| Fast Forward | Record the programme on now (needs DVR set up in Jellyfin). |
| Back | Send the channel behind the menus. |

A banner shows the channel number, name, programme and when it ends whenever the channel changes.

### Multiview (two to four channels)

Start it with **Play** in the guide over a channel. Needs the Immich Sync plugin on the server.

| Button | What it does |
|---|---|
| OK | With two channels: side by side, or picture in picture. |
| Play | Take the sound from the next channel. |
| Up | The guide, to add a channel (up to four, shown as a grid). |
| Rewind | Remove the last channel added. |
| Down | Show or hide the help banner. |
| Back | Leave Multiview. |

**Multiview** in the home menu starts your last setup again.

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

Albums come from the Immich Sync plugin on the server (an administrator adds them once, for everyone), or
from **+ Add album link** at the bottom of the album list.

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

## Settings > Stingray

| Setting | What it does |
|---|---|
| Home Layout | Estuary, Estuary Right, Embuary, Arctic, Aeon Nox or Bingie. |
| Theme | Thirteen built-in themes, Custom, and any you download. |
| Background Artwork | How strongly the highlighted item's artwork shows behind the home screen. |
| Show Clock | The time in the corner. |
| Custom Theme Colour | The highlight colour of the Custom theme. |
| Get More Themes | Download community themes, with a preview. OK installs and uses one. |
| Customise Menu | OK shows or hides an entry. Play picks it up; Up / Down moves it; Play or OK puts it down. |
| Screensaver | Library artwork, your Immich photos, or off. |
| Screensaver Delay | 2, 5, 10 or 15 minutes. |
| Theme Music | Play a movie's or show's theme song on its page (when the server has one). |
| Channel Left/Right | All channels, or favourites only. |
| Profile PIN | A 4-digit PIN asked when switching to your profile. Kept on this Roku only. |

**Switch User** in the menu goes back to the user list. A profile with a PIN asks for it.

The version number at the bottom of Settings opens **What's New**.
