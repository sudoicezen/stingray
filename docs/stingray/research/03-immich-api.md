# Immich API, 3.4.3 vs 4.0.0 [source: OpenAPI specs at both tags]

Auth: `x-api-key` header.

| Need | Endpoint | Key permission |
|---|---|---|
| Albums | `GET /albums` | album.read |
| Assets in an album | `POST /search/metadata` with `albumIds` | asset.read |
| JPEG/WebP preview | `GET /assets/{id}/thumbnail?size=preview` | asset.view |
| Video stream | `GET /assets/{id}/video/playback` | asset.view |
| Memories | `GET /memories` | memory.read |
| People | `GET /people` | person.read |

These exist in both versions with the same permissions. `asset.download` is only needed for originals.

Differences that matter:
- v4 search responses drop `albums`, `assets.total` and `assets.facets`: page with
  `nextPage`/`nextCursor`, never `total`.
- v4 marks many fields nullable (`duration`, `width`, `height`, `albumThumbnailAssetId`...).
- v4 thumbnail `size` no longer accepts `original`.
- `AlbumResponseDto` has no `assets` list in either version.

Preview format is an Immich admin setting (v4 adds JPEG XL), so read Content-Type rather
than assuming JPEG.

## Share links (used since 0.2) [source: server code at both tags; tested]

- Link forms: `/share/{key}` and `/s/{slug}`. The API takes them as `?key=` or `?slug=`.
- `GET /shared-links/me` returns the link's album. `POST /search/metadata` accepts a link only together
  with `albumIds`. Thumbnails and video playback also accept it. "Allow download" is not needed.
- With "show metadata" off, assets lack `updatedAt`, `visibility`, `isTrashed` and `isOffline`. Still sent: `id`, `type`,
  `localDateTime`, `thumbhash`, `livePhotoVideoId`. Trashed items are excluded by the search itself.
- Expired, deleted and wrong links all give 401, so they cannot be told apart.
- `/shared-links/me` checks a link's password. In the source, the key check used by the other routes
  does not [source, not tested]. The plugin does not rely on this and rejects such links.
- `/albums/{id}` (the browser address) has no key in it and needs a login.
