#!/bin/sh
# Runs inside the jellyfin image: makes a short video for each made-up episode (title card, moving light, quiet tone)
F=/usr/lib/jellyfin-ffmpeg/ffmpeg
FONT=$(ls /usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf 2>/dev/null || find / -name "*.ttf" 2>/dev/null | head -1)
find /work/shows -name "*.txt" | while read t; do
  base="${t%.txt}"; [ -f "$base.mp4" ] && continue
  title=$(cat "$t" | sed "s/'//g"); show=$(basename "$(dirname "$(dirname "$t")")")
  case "$show" in "The Lighthouse"*) c=0x12304a;; "Orbit"*) c=0x3c1450;; *) c=0x0a3c3c;; esac
  $F -nostdin -hide_banner -loglevel error -f lavfi -i "color=c=$c:s=1280x720:r=24:d=150" -f lavfi -i "sine=f=220:d=150" -f lavfi -i "sine=f=330:d=150" \
    -filter_complex "[0:v]drawtext=fontfile=$FONT:text='$show':fontsize=64:fontcolor=white:x=(w-tw)/2:y=h/2-90,drawtext=fontfile=$FONT:text='$title':fontsize=42:fontcolor=0xdddddd:x=(w-tw)/2:y=h/2+10,drawbox=x='mod(t*120\,w)':y=h-60:w=160:h=8:color=white@0.6:t=fill[v];[1:a]volume=0.05[a1];[2:a]volume=0.05[a2]" \
    -map "[v]" -map "[a1]" -map "[a2]" -c:v libx264 -preset veryfast -crf 30 -c:a aac -b:a 64k \
    -metadata:s:a:0 language=eng -metadata:s:a:0 title="English" -metadata:s:a:1 language=fra -metadata:s:a:1 title="Français" "$base.mp4"
  rm "$t"
  printf '1\n00:00:02,000 --> 00:00:08,000\n%s\n\n2\n00:00:20,000 --> 00:00:26,000\nMade-up demo subtitles.\n' "$title" > "$base.eng.srt"
  printf '1\n00:00:40,000 --> 00:00:46,000\n[Bonjour !]\n' > "$base.fra.forced.srt"
done
echo episodes done
