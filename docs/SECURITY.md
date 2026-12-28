# Security: what Stingray and Stingray Server can and can't do

Stingray is a Roku app that talks to your Jellyfin server. Stingray Server is an optional Jellyfin plugin that adds
features only the server can provide. This page says what each one can reach, what it keeps, and what it never does.
Where it writes: [FILES.md](FILES.md).

## The short version

- **No tracking, no account, no cloud of ours.** Stingray talks to your Jellyfin server. The plugin talks only to the
  addresses you give it (Immich, Seerr, Dispatcharr), your Rokus on your own network, and GitHub for the "new version"
  check, which you can turn off.
- **Everything goes through Jellyfin's own sign-in.** The plugin's features use the TV's Jellyfin session; the
  server-owner pages need a Jellyfin administrator.
- **The Roku developer password is optional and encrypted.** Only needed if you want the plugin to install Stingray on
  your TVs.
- **Never open a Roku's control port (8060) to the internet.**

## The Roku app

- Signs in to Jellyfin like the official app (password or Quick Connect). "Save Credentials" keeps a Jellyfin access
  token on the Roku, not your password.
- Keeps its settings, PINs and remembered choices on the Roku (Roku's own app storage). A profile PIN keeps people out
  of each other's profiles on that TV; it isn't a security boundary against someone with your Jellyfin password.
- Album links you add on the TV for Photos are stored on the TV and opened through Immich's public share links.
- **Crash reports** (with the plugin): after a crash, the TV sends Roku's crash record to the plugin. Web addresses,
  IP addresses, access tokens and long ids are removed on the TV first. They go only to your Jellyfin server's log.

## Stingray Server

### What it reaches

| Where | What for | When |
|---|---|---|
| Your Rokus, on your network (Roku's local control port, 8060) | Which apps and inputs a Roku has, opening one, whether it's on, its version; Stingray as the home screen; the Doctor | Only Rokus you tick on the TVs tab (or that have Stingray signed in), and only on your local network |
| Your Rokus' installer page (port 80, developer mode) | Installing or updating Stingray | Only when you press Install, or overnight if you turn automatic updates on |
| Stingray on a TV, asking for the app | The newest Stingray package (signed-in users), for TVs updating themselves | When a TV checks for or installs an update; off with one tick (TVs elsewhere) |
| Immich | Album share links you add | When a TV opens Photos |
| Seerr | Requests, as the person using the TV | When someone uses Requests |
| Dispatcharr | Stream limits, which channels are playing, switching a channel to its backup feed | When Live TV is used, if you set it up |
| GitHub (api.github.com) | "Is there a new Stingray?" | Once a day; off with one tick |

It sends nothing about what anyone watches to anyone.

### Roku control

Roku's control port lets anyone on the same network press buttons and open apps on that Roku; Roku calls it
"control by mobile apps". The plugin uses it the same way a phone remote app does. That's why:

- the plugin only works with Rokus on your local network, and only those you choose;
- Roku TVs need **Settings > System > Advanced system settings > Control by mobile apps** set to **Permissive**
  (or "Enabled") for the plugin to see them; the Doctor tells you which need it;
- **don't forward port 8060 from your router.** Anyone on the internet could then control the TV.

### Streams need a sign-in

Jellyfin answers its video and audio stream addresses without a sign-in, and an item's id is an MD5 of its type and
file path. Anyone who can reach the server and guess a path (media managers name files predictably) could therefore
watch that title without an account. Stingray Server puts a check in front of those addresses (/Videos/…/stream,
the HLS playlists and segments, /Audio/…/stream): a request needs a valid Jellyfin sign-in, or comes from the server
itself or an address on the exceptions list. On by default (plugin page, TVs tab, Stream sign-in); the Doctor warns
when it's off. Players that are handed a bare stream address (some DLNA or casting setups) need an exception.

### The Roku developer password

Installing an app in developer mode needs the password you set when you turned developer mode on (user `rokudev`).
It isn't your Roku account password, and it can't do anything but install or remove the one test app.

- Typing it each time you press Install is the default; nothing is kept.
- If you tick "Remember it", it's encrypted (AES-GCM) in one file, with the key in another file, both readable only by
  Jellyfin, and kept out of the plugin's settings (which the settings page rewrites) and out of backups.
- "Forget the password" deletes both files.
- A TV updating itself (Settings > Profile & Notices > Update Stingray) asks for its own developer password once and
  keeps it in that Roku's storage. It's used only to reach that TV's installer at `127.0.0.1`, never sent to the
  server. "Forget this TV's developer password" on that screen removes it.

### Who can use what

- **TV features** (shared channels, Multiview, requests, reminders, settings on every TV…) need the TV's Jellyfin
  session, and each acts as that person: Requests ask Seerr as them, so what they may request is Seerr's decision.
- **Server-owner pages** (settings, status, Doctor, TVs, backup and restore) need a Jellyfin administrator.
- **Video and picture links** that Roku's player opens directly (shared channels, Multiview, Immich videos and
  pictures, app icons) are signed: the link itself is the pass, it only opens that one item, and a changed link is
  refused.
- **Phone Remote**: the TV shows a 6-digit code and a QR code. Whoever has it can search and play on that TV, as that
  TV's user, until the pairing ends (12 hours by default; the server owner can set 1 to 168), or until the TV stops
  it. It can't reach other TVs or other people's things.

### Backups of its settings

"Download backup" contains the plugin's settings (including the Seerr and Dispatcharr API keys you entered) and
per-person data (Stingray settings, hidden channels, saved line-ups, reminders, audio and subtitle choices). It does
**not** contain the Roku developer password. Keep the file somewhere private.

## Reporting a problem

If you find a security problem, please open an issue without the details first, saying you'd like to report one
privately, and we'll arrange how.
