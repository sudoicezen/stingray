# 002: Share links instead of an API key

Status: accepted 2026-12-19 (requested by the user) and built in 0.2

The user pastes Immich album share links. This replaces the API key and the album picker.

- Better: no key to create, and the plugin can only see the linked albums instead of the whole account.
- Cost: a share link works for anyone who has it, and passwords are not supported.
- The link's own address is used, with an optional internal address for when Jellyfin cannot reach it.
- Each album folder holds a marker with its link's id. A dead link no longer reveals its album's name,
  so without the marker the cleanup could not tell its folder from a removed one.
- Dead links keep their photos, because an outage or expiry must not empty the library. The task fails visibly.
- Video links carry the link id and are signed together with it, so removing a link also stops its videos.
