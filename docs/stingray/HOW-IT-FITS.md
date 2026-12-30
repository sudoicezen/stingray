# How it all fits

Stingray is a family of pieces. This page shows how they connect, and what each one is for. All of them are
optional except the TV app itself: a Roku with Stingray and a Jellyfin server is a complete setup, and every other
piece adds something.

```mermaid
flowchart LR
  subgraph Watch["On the TVs and phones"]
    Roku["Stingray for Roku"]
    ATV["Stingray for Android TV"]
    Web["Stingray Web<br/>(phones, browsers, control room)"]
  end

  subgraph Server["Your media server"]
    JF["Jellyfin"]
    SS["Stingray Server<br/>(Jellyfin plugin)"]
  end

  subgraph TV["Live TV service"]
    D["Dispatcharr"]
    LU["Stingray Line-up<br/>(networks, numbers, guides, copies)"]
    EV["Stingray Events<br/>(event channel guides)"]
    CHK["IPTV Checker<br/>(tests copies at night)"]
    W["Guide Watchdog · Stream Guard<br/>(warnings)"]
    TS["Title Swapper<br/>(sports matchups)"]
  end

  subgraph Outside["Outside services"]
    P["Your TV provider<br/>(playlists, on demand)"]
    G["Guide data<br/>(Schedules Direct, others)"]
    SE["Seerr (requests)"]
    WZ["Wizarr (invitations)"]
  end

  Roku & ATV & Web -->|"sign in, watch, record"| JF
  Roku & ATV & Web -->|"guide filters, Networks, teams,<br/>Wishlists, reminders, Watching now"| SS
  SS <-->|"plugin inside"| JF
  JF -->|"tuner and guide"| D
  SS -->|"keeps the guide in step, Guide check,<br/>local channels, night plan, control room"| D
  D -->|"webhook: guide or playlist refreshed"| SS
  D --> P
  D --> G
  LU & EV & CHK & W & TS -.->|"plugins inside"| D
  W -->|"alerts"| SS
  SS --> SE
  SS --> WZ
```

## The pieces

| Piece | What it does | Where |
|---|---|---|
| **Stingray for Roku** | The TV app: Kodi-style menus, the guide, Networks, Game Day, Multiview, recordings | Roku |
| **Stingray for Android TV** | The same idea for Google TV, Android TV and Fire TV (Fire OS) | Android TV |
| **Stingray Web** | Guide, Networks, recordings, requests and settings in a browser or on a phone; for the server's owner, Guide check and the control room | Served by Stingray Server at `/Stingray/` |
| **Stingray Server** | The Jellyfin plugin behind the extras: guide filters and channel groups, Networks and Wishlists, My Teams and local channels, reminders, Watching now, keeping Jellyfin's guide in step with Dispatcharr, the night plan and the control room | Inside Jellyfin |
| **Dispatcharr** | Manages the live TV service: playlists, channels, guides, stream failover | Its own container |
| **Stingray Line-up** | A catalogue of US networks: matches the provider's streams to networks, numbers channels by category, picks guides (preferring Schedules Direct), fixes logos, sorts each channel's copies by measured quality | Plugin inside Dispatcharr |
| **Stingray Events** | Guide entries for event and pay-per-view channels, from their stream names | Plugin inside Dispatcharr |
| **IPTV Checker** | Tests every copy of every channel at night (resolution, dead, black or frozen) | Plugin inside Dispatcharr |
| **Guide Watchdog, Stream Guard** | Warn when a guide source goes stale, or a channel quietly plays different content; Stingray Server shows their alerts on administrators' TVs | Plugins inside Dispatcharr |
| **Title Swapper** | Replaces "College Football" in the guide with the matchup | Plugin inside Dispatcharr |
| **Seerr, Wizarr** | Requests for films and shows; invitations for new people | Their own containers, linked from Stingray Server |

## A night, in order

With the night plan on (Stingray Server, plugin page):

1. **IPTV Checker** tests copies in its night window. If viewers and recordings leave no spare provider line, Stingray Server stops it for the night; it carries on the next night.
2. When the check ends, **Stingray Line-up** sorts each channel's copies by the fresh results (working, sharpest first; dead last).
3. **Jellyfin's guide** is refreshed, and **Title Swapper** has already put matchups in it after the last guide refresh.
4. **Stream Guard** checks every morning that no channel changed content.
5. A **morning summary** goes to the control room and, as a notice, to administrators' TVs.

## Where to look when something's wrong

Open **Stingray Web → Control room** (administrators). Every piece above has a tile there that's green, amber or red,
with a "Needs you" list at the top and actions on the tiles.
