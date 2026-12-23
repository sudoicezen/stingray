# Versions (checked 2026-12-18)

| Thing | Finding |
|---|---|
| Jellyfin server | 12.4, released 2026-10-26; targets `net10.0` [source] |
| Jellyfin.Controller NuGet | 12.4.0 is published [source] |
| jellyfin-plugin-template | Still on 10.11.5 / net9.0, so do not copy its versions [source] |
| Immich | 4.0.0, released 2026-12-18, breaking API changes; previous is 3.4.3 [source] |

The template README says the package version must match the installed server, otherwise
the plugin shows as NotSupported.

Prior art: one web search and one GitHub search found no Jellyfin plugin for Immich. An Emby one exists
(https://emby.media/community/topic/149999-immich-plugin/). Not an exhaustive search.
