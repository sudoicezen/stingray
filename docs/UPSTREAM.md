# Keeping up with the Jellyfin Roku app

Stingray is a fork of [jellyfin-roku](https://github.com/jellyfin/jellyfin-roku). Its git history includes
theirs, so their fixes can be merged in.

## One-time setup

```
git remote add upstream https://github.com/jellyfin/jellyfin-roku.git
```

## Merging their latest changes

```
git checkout stingray
git fetch upstream
git log --oneline HEAD..upstream/master     # what's new
git checkout -b upstream-merge
git merge upstream/master
```

Then resolve conflicts (see below), build with `tools/build.sh`, test on a Roku, and merge the branch into
`stingray`.

## Where conflicts happen, and what to keep

| File | Keep |
|---|---|
| `manifest` | Stingray's `title`, version numbers and `*_stingray.png` images. Take their other changes. |
| `components/movies/MovieDetails.xml` / `.bs` | Stingray's layout (poster column, button column, positions); add their new nodes into it. |
| `components/home/*` | Stingray's menu and rows; their HomeRows data changes usually merge cleanly. |
| `components/video/VideoPlayerView.bs`, `OSD.bs` | Both: Stingray's background playback, guide, channel banner and Back handling are marked with `' Stingray:` comments. |
| `source/static/whatsNew/` | Their files can stay; Stingray shows the file for its own version. |
| `settings/settings.json` | Both. The Stingray section stays first. |

Search for `Stingray` in a conflicted file to see which parts are ours. Every Stingray change carries a
`' Stingray:` comment or lives in `components/stingray/`, `source/utils/stingray*.bs` or `server/`.

## After merging

- Run through the main paths on a Roku: home layouts, a library, a details screen, playback with Back to the
  menus and Replay, Live TV guide and channel change, Photos.
- Add a line to `CHANGELOG.md` naming the jellyfin-roku version merged.
