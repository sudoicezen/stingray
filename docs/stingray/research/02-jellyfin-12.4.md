# Jellyfin 12.4 behaviour [source: tag v12.4 of jellyfin and jellyfin-web]

## Channels cannot deliver photos
`ChannelMediaType.Photo` exists, but `ChannelManager.GetChannelItemEntityAsync` only tests
for Audio. Everything else becomes Episode, Movie, Trailer or `Video`. A photo sent through
`IChannel` is therefore stored as a `Video`, and the photo slideshow will not open for it.
Channels do suit videos. Channel responses are cached for 3 hours.

## Web slideshow (`photoPlayer`, `slideshow.js`, `playbackmanager.js`)
- Used when the first queued item has `MediaType` Photo.
- Playing a PhotoAlbum or a homevideos library queues photos only ("we do not handle mixed
  queues currently"). Videos play separately.
- If the user may download (the policy default), it loads `/Items/{id}/Download`, not the
  resized image. That endpoint serves `item.Path`, so a Photo needs a real file there, in a
  format browsers can show. A HEIC original would be a problem; a JPEG preview would not.

## Library files
- `PhotoResolver` makes `Photo` items in `photos` libraries, or `homevideos` with
  EnablePhotos on.
- It hides an image whose name starts with the base name of a video in the same folder.
  `IMG_1.strm` hides `IMG_1.jpg` and `IMG_10.jpg`. Generated names must avoid this.
- `.strm` files become videos; only http, https, rtsp and rtp targets are accepted.
