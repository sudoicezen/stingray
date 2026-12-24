"""composite.py SHOT FRAME OUT [scrim]: puts the channel's picture where the Roku's screenshot is black (it can't
capture video), darkening the top and bottom as the playback controls do."""
import sys
from PIL import Image, ImageDraw
shot = Image.open(sys.argv[1]).convert('RGB'); frame = Image.open(sys.argv[2]).convert('RGB').resize(shot.size)
w, h = shot.size
if len(sys.argv) > 4 and sys.argv[4] == 'scrim':
    shade = Image.new('L', (w, h), 0); d = ImageDraw.Draw(shade)
    for y in range(h):
        top = max(0.0, 1 - y / (h * 0.28)); bottom = max(0.0, (y - h * 0.62) / (h * 0.38))
        d.line([(0, y), (w, y)], fill=int(215 * max(top, bottom)))
    frame = Image.composite(Image.new('RGB', (w, h), (8, 10, 14)), frame, shade)
mask = shot.convert('L').point(lambda v: 255 if v > 6 else 0)
Image.composite(shot, frame, mask).save(sys.argv[3])
