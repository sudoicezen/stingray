# Test results

## 2026-12-19, version 0.2 (share links) [tested]

- 17 unit tests pass. `dev/e2e.py`: 39 checks pass on Immich 3.4.3 and 4.0.0, with links using Immich's
  public name through nginx. New: advice for each kind of wrong link, custom-name link with metadata
  hidden, no repeated copying, dead link keeps photos, removed link removes them, last link removed.
- `dev/browser.py` (Immich 4.0.0): paste, save, error message, reload, album grid, slideshow.
- Unexplained: Immich 4.0.0 did not come up on one of four starts in this session. Its logs were lost; the next start was fine.
- The "not tested" list below still applies.

## 2026-12-18, version 0.1 (API key) [tested]

Setup: Jellyfin 12.4 and Immich on one Docker network, Jellyfin reached through nginx.
Generated test images and one 20 s H.264 video. Immich machine learning was off.

- `dev/e2e.py`: all checks pass on Immich 3.4.3 and 4.0.0. Covers the minimal API key, album
  selection, photo/video/album item types, web and Roku image URLs, range and HEAD requests through
  the proxy, forged link rejection, streaming, transcoding, removal, and a failed Immich login
  keeping existing photos.
- `dev/browser.py` (Immich 3.4.3): settings page, album ticks surviving a save, album grid, slideshow.

Not tested: a real TV, real photos (HEIC, RAW, live photos), HEVC video, large albums,
shared albums, Jellyfin with a base URL, HTTPS.
