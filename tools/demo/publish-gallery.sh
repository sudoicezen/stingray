#!/bin/bash
# Publishes screenshots to the "screenshots" branch: JPEGs plus the gallery page (gallery.md becomes its README).
#   tools/demo/publish-gallery.sh DIR     (DIR holds tv-*.png, server-*.png and phone-remote.png)
set -euo pipefail
DIR="$(cd "${1:?usage: publish-gallery.sh DIR}" && pwd)"
HERE="$(cd "$(dirname "$0")" && pwd)"
REPO="$(git -C "$HERE" rev-parse --show-toplevel)"
WORK="$(mktemp -d)"
python3 - "$DIR" "$WORK" <<'PY'
import os, sys
from PIL import Image
src, out = sys.argv[1], sys.argv[2]
for name in sorted(os.listdir(src)):
    if not name.endswith('.png'): continue
    im = Image.open(os.path.join(src, name)).convert('RGB')
    if name.startswith('tv-') and im.size[0] > 1280: im = im.resize((1280, 720))
    if name.startswith('server-') and im.size[1] > 2600: im = im.crop((0, 0, im.size[0], 2600))
    im.save(os.path.join(out, name[:-4] + '.jpg'), quality=87, optimize=True)
PY
cp "$HERE/gallery.md" "$WORK/README.md"
git -C "$REPO" worktree add --detach "$WORK/tree" >/dev/null 2>&1
cd "$WORK/tree" && git checkout -q --orphan screenshots-new && git rm -rfq . && git clean -fdxq
cp "$WORK"/*.jpg "$WORK/README.md" . && git add -A && git commit -q -m "Screenshots" && git push -q -f origin HEAD:screenshots
cd "$REPO" && git worktree remove --force "$WORK/tree" && git branch -D screenshots-new >/dev/null && rm -rf "$WORK"
echo "Published to the screenshots branch."
