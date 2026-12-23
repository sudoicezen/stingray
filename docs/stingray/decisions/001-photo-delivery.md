# 001: How photos reach Jellyfin

Status: accepted 2026-12-18 (user chose synced albums) and built

| Option | Result |
|---|---|
| Channel plugin | Rejected for photos: they become Video items |
| Database-only Photo items with remote images | Rejected: the web slideshow downloads `item.Path`, which would not be a file |
| Custom web page in jellyfin-web | Allows photos and videos mixed in one slideshow, but not expected to reach native TV apps [assumed] |
| Synced library | Recommended: real Photo items, stock slideshow |

Recommended: a scheduled task writes Immich previews as image files, and `.strm` files for
videos, into a folder used by a "Home Videos and Photos" library. Each `.strm` points to a
plugin endpoint that streams from Immich, so the Immich key never reaches clients or disk
in those files.

Costs: previews use disk space, and new photos appear after a sync, not instantly.

Details settled while building:
- Links use loopback (`http://127.0.0.1:8096/...`): Jellyfin opens them itself, inside its container.
- The video endpoint is anonymous because ffmpeg and TV players cannot log in. Each link carries an
  HMAC signature for one asset. It is in the path, see research/04.
- The plugin does not create the library, so photos are not exposed to every Jellyfin user by surprise.
- Only files matching the plugin's own name pattern are ever deleted, and only after Immich
  answered successfully.
