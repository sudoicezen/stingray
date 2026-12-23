# Two live channels at once on a Roku (researched 2026-12-23)

- Roku developer forum: a Roku staff member says streaming from two Video nodes at the same time is not
  supported (same rule as the old roVideoScreen/roVideoPlayer). Other developers report the second player
  only works once the first is stopped. No official docs page states it; treat it as a hard limit.
- Common workaround on the forum: combine the feeds into one stream before it reaches the TV.
- Stingray's Multiview does that on the Jellyfin server (Immich Sync plugin 0.3): ffmpeg (Jellyfin's own
  build) opens both channels' stream URLs (from the tuner host, here an M3U playlist with unlimited tuners)
  and writes one 1080p H.264 + AAC live HLS stream. Layouts: side by side (two 960x540 pictures) or picture in
  picture (second channel 640x360 bottom right). Sound comes from one channel; swapping restarts the encode.
- Tested here with Jellyfin 12.4's ffmpeg on a test video: both layouts encode at about 3.5x real time on
  8 cores (libx264 veryfast). Not yet tested against real live channels on the server.
- Costs: a few seconds of extra delay (HLS), one encoder per Multiview, two upstream streams.
