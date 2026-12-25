# Where things are kept

Stingray (the Roku app) keeps its things on each Roku; Stingray Server (the optional Jellyfin plugin) keeps its things
in Jellyfin's own folders. Nothing is kept anywhere else. What each can reach: [SECURITY.md](SECURITY.md).

## On each Roku (the app)

In Roku's private storage for the app, removed when you delete the app:

- your Stingray and Jellyfin app settings, per person;
- saved sign-ins ("Save Credentials"): a Jellyfin access token, not your password;
- profile PINs, the last channel, hidden channels and per-show audio and subtitle choices (when there's no plugin, or
  as this TV's copy when there is);
- album links you added for Photos.

## On the Jellyfin server (the plugin)

Paths are relative to Jellyfin's configuration folder (in Docker usually `/config`).

### `plugins/Stingray Server_<version>/`

The plugin itself, put there by Jellyfin's catalogue. Jellyfin manages it; a new version gets a new folder.

### `plugins/configurations/`

| File | What's in it |
|---|---|
| `Jellyfin.Plugin.ImmichSync.xml` | The plugin's settings from its settings page (Immich links, Seerr and Dispatcharr addresses and API keys, Live TV, TVs, phone remote…). The name is from when the plugin was called Immich Sync. |
| `Stingray/user-prefs.json` | Per person: Stingray settings that follow you to every TV, hidden channels, My List titles you don't have yet |
| `Stingray/track-prefs.json` | Per person and show: the audio and subtitle language chosen |
| `Stingray/multiview-presets.json` | Per person: saved Multiview line-ups |
| `Stingray/reminders.json` | Per person: programme reminders and keyword alerts |
| `Stingray/seerr-seen.json` | Which Seerr changes each person has already been told about, so a notice comes once |
| `Stingray/crash-reports.json` | The last 50 crash reports from TVs (already scrubbed of addresses and tokens on the TV) |
| `Stingray/roku-dev.secret`, `Stingray/roku-dev.key` | Only if you chose to remember the Roku developer password: the password encrypted, and its key, kept apart |
| `Stingray/app/` | A `stingray.zip` you dropped in yourself for the TVs tab to install (instead of downloading from GitHub) |

### Temporary folders (in Jellyfin's temp folder, often `/tmp/jellyfin`)

| Folder | What's in it | Cleared |
|---|---|---|
| `stingray-channels/` | Shared Live TV channels: the last 30 minutes of each open channel (for Start Over and joining at once) | When a channel closes (5 minutes after the last viewer leaves, by default) |
| `stingray-live/` | Live Multiview pictures | When the Multiview ends |
| `stingray-multiview/` | Older single-use Multiview pictures | When it ends |

Live TV recordings, including those made from Multiview, go to **Jellyfin's own recording folder** (Dashboard > Live
TV > DVR), never somewhere of the plugin's own.

### Jellyfin's data folder

`data/immich-sync/` is used only if you turn on the optional Jellyfin photo library of Immich albums (for other
Jellyfin apps).

## Removing everything

- **The app:** delete it from the Roku (Home, highlight it, `*`, Remove), or turn developer mode off.
- **The plugin:** uninstall it in Dashboard > Plugins and restart Jellyfin, then delete `plugins/configurations/Stingray/`
  and `plugins/configurations/Jellyfin.Plugin.ImmichSync.xml` if you don't want its settings kept.
