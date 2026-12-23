"""Draws the Stingray icons and splash screens: ocean blue, unlike the purple official app."""
import math
import sys
from PIL import Image, ImageDraw, ImageFont

FONT = "/usr/share/fonts/truetype/noto/NotoSans-Black.ttf"
TOP, BOTTOM = (0, 150, 200), (0, 40, 90)


def ray(cx, cy, s):
    """Outline of a stingray seen from above, nose up; s is the wingspan."""
    def bez(a, c, b, n=30):
        return [((1 - t) ** 2 * a[0] + 2 * (1 - t) * t * c[0] + t * t * b[0],
                 (1 - t) ** 2 * a[1] + 2 * (1 - t) * t * c[1] + t * t * b[1]) for t in (i / n for i in range(n + 1))]
    right = (bez((0, -0.30), (0.22, -0.30), (0.52, 0.02))      # nose to wing tip
             + bez((0.52, 0.02), (0.30, 0.10), (0.10, 0.28))   # wing tip back towards the body
             + bez((0.10, 0.28), (0.07, 0.33), (0.0, 0.34)))   # rounded rear of the body
    full = right + [(-x, y) for x, y in reversed(right)]
    return [(cx + x * s, cy + y * s) for x, y in full]


def draw(w, h, path, icon):
    scale = 4  # draw large, then shrink for smooth edges
    W, H = w * scale, h * scale
    img = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(img)
    for y in range(H):
        t = y / max(H - 1, 1)
        d.line([(0, y), (W, y)], fill=tuple(int(a + (b - a) * t) for a, b in zip(TOP, BOTTOM)))
    s = min(W, H) * (0.62 if icon else 0.42)
    cx, cy = W / 2, H * (0.40 if icon else 0.42)
    d.polygon(ray(cx, cy, s), fill="white")
    tail = [(cx + 0.012 * s * math.sin(i / 10 * math.pi), cy + (0.32 + i * 0.03) * s) for i in range(11)]
    d.line(tail, fill="white", width=int(s * 0.022), joint="curve")
    for ex in (-0.07, 0.07):  # eyes
        r = 0.018 * s
        d.ellipse([cx + ex * s - r, cy - 0.17 * s - r, cx + ex * s + r, cy - 0.17 * s + r], fill=TOP)
    font = ImageFont.truetype(FONT, int(H * (0.15 if icon else 0.07)))
    text = "Stingray"
    tw = d.textlength(text, font=font)
    d.text(((W - tw) / 2, H * (0.74 if icon else 0.74)), text, font=font, fill="white")
    img.resize((w, h), Image.LANCZOS).save(path)


out = sys.argv[1]
for name, size in {"fhd": (540, 405), "hd": (290, 218), "sd": (246, 140)}.items():
    draw(*size, f"{out}/channel-poster_{name}_stingray.png", True)
for name, size in {"fhd": (1920, 1080), "hd": (1280, 720), "sd": (720, 480)}.items():
    draw(*size, f"{out}/splash-screen_{name}_stingray.png", False)
