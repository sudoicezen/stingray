# Changelog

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

First preview: Kodi-style home layouts (Estuary, Arctic, Aeon Nox, Bingie) and themes, Kodi-style library and
details screens, video that keeps playing behind the menus, Live TV guide over the picture, Multiview (two
channels at once), Immich photos and videos, and the photo grid fix (jellyfin-roku #1164).
