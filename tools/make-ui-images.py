#!/usr/bin/env python3
"""Draws the Stingray UI pieces in images/stingray (fades, rounded corners, focus ring, pills, tiles).
All are white so the app tints them with blendColor. Run again after changing a radius."""
from PIL import Image, ImageDraw
import os
OUT = os.path.join(os.path.dirname(__file__), '..', 'images', 'stingray')
os.makedirs(OUT, exist_ok=True)
S = 4  # draw large, then shrink, for smooth edges

def nine(img, name):
    """Adds the 1-pixel 9-patch border: the middle third stretches."""
    w, h = img.size
    out = Image.new('RGBA', (w + 2, h + 2), (0, 0, 0, 0))
    out.paste(img, (1, 1))
    px = out.load()
    for x in range(w // 2 - 1, w // 2 + 2): px[x + 1, 0] = (0, 0, 0, 255)
    for y in range(h // 2 - 1, h // 2 + 2): px[0, y + 1] = (0, 0, 0, 255)
    out.save(os.path.join(OUT, name + '.9.png'))

def smooth(size, draw):
    big = Image.new('RGBA', (size[0] * S, size[1] * S), (0, 0, 0, 0))
    draw(ImageDraw.Draw(big), S)
    return big.resize(size, Image.LANCZOS)

# Fades: background colour on one side, clear on the other
w = 512
fade = Image.new('RGBA', (w, 4))
for x in range(w):
    # solid behind the text, then falling away
    a = int(255 * min(1.0, 1.25 * (1 - x / (w - 1)) ** 0.9))
    for y in range(4): fade.putpixel((x, y), (255, 255, 255, a))
fade.save(os.path.join(OUT, 'fade-left.png'))
fade.transpose(Image.FLIP_LEFT_RIGHT).save(os.path.join(OUT, 'fade-right.png'))
up = Image.new('RGBA', (4, w))
for y in range(w):
    a = int(255 * (y / (w - 1)) ** 1.4)
    for x in range(4): up.putpixel((x, y), (255, 255, 255, a))
up.save(os.path.join(OUT, 'fade-bottom.png'))
up.transpose(Image.FLIP_TOP_BOTTOM).save(os.path.join(OUT, 'fade-top.png'))

# Card corners: opaque outside a rounded rectangle (radius 14), clear inside
r = 14; n = 2 * r + 4
def corners(d, s):
    d.rectangle((0, 0, n * s, n * s), fill=(255, 255, 255, 255))
    d.rounded_rectangle((0, 0, n * s - 1, n * s - 1), r * s, fill=(0, 0, 0, 0))
nine(smooth((n, n), corners), 'card-corners')

# Focus ring: 5 px edge, radius 18
r2 = 18; n2 = 2 * r2 + 4
nine(smooth((n2, n2), lambda d, s: d.rounded_rectangle((0, 0, n2 * s - 1, n2 * s - 1), r2 * s, outline=(255, 255, 255, 255), width=5 * s)), 'focus-ring')

# Pill (round ends, height 50) filled and outlined, and a tile (radius 16)
nine(smooth((54, 54), lambda d, s: d.rounded_rectangle((0, 0, 54 * s - 1, 54 * s - 1), 26 * s, fill=(255, 255, 255, 255))), 'pill')
nine(smooth((54, 54), lambda d, s: d.rounded_rectangle((0, 0, 54 * s - 1, 54 * s - 1), 26 * s, outline=(255, 255, 255, 255), width=2 * s)), 'pill-outline')
nine(smooth((40, 40), lambda d, s: d.rounded_rectangle((0, 0, 40 * s - 1, 40 * s - 1), 16 * s, fill=(255, 255, 255, 255))), 'tile')
print('done')
