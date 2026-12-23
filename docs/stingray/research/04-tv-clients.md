# TV clients

## Roku 3.2.5 [source]
- `PhotoDetails` is a real slideshow. Playing an album queues its `Photo` items.
- Images load from `/Items/{id}/Images/Primary`, so the server converts formats.
- Remote videos: `addVideoContentURL` opens the media source `Path` directly. If the host is
  loopback it uses its own server address plus `uri.path`, **dropping the query string**.
  Our signature is therefore in the path.

## Swiftfin 1.7.2 (Apple TV) [source]
- `BaseItemKind.supportedCases` is boxSet, movie, musicVideo, series, video. Photos are never
  requested, so no server plugin can make them appear as photos.
- Videos use `/Videos/{id}/stream`, which the server handles.
- Possible workaround, not built: render each album as a slideshow *video*. It would play on
  every client and could mix in clips, at the cost of encoding time and disk space.

Other TV apps (Samsung, LG, Android TV) have not been researched.

## 2026-12-19: Roku hangs when opening a photo [observed on the user's Roku, app 3.2.5, server 12.4]

- Thumbnails load; opening a photo from the album grid gives an endless spinner. No server errors.
- Jellyfin's image cache holds thumbnails but no 1920x1080-bounded copy, so the app apparently never
  asked for the full photo.
- Matches open issue jellyfin-roku #1164 (3.2.3, 3.2.4, not specific to this plugin). Cause not known there.
- In the source, the spinner stops only when `LoadPhotoTask` returns, and the grid path gives the viewer
  `lastFocus` and its focused index. If those are wrong nothing loads. That is our guess, not proven.
- Reported to work: Recently Added on the home screen, and the #/A/B/C filter. From source, pressing Play
  on an album uses a different path [not tested].
