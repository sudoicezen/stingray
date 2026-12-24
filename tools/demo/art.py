import random, os
from PIL import Image, ImageDraw, ImageFont, ImageFilter
random.seed(7)
F='/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'
if not os.path.exists(F):
    import glob; F=(glob.glob('/usr/share/fonts/**/DejaVuSans-Bold.ttf', recursive=True) or glob.glob('/usr/share/fonts/**/*.ttf', recursive=True))[0]
def font(n): return ImageFont.truetype(F, n)
def grad(w,h,c1,c2):
    im=Image.new('RGB',(w,h)); d=ImageDraw.Draw(im)
    for y in range(h):
        t=y/h; d.line([(0,y),(w,y)], fill=tuple(int(c1[i]*(1-t)+c2[i]*t) for i in range(3)))
    return im
def shapes(im, col, n=14):
    d=ImageDraw.Draw(im,'RGBA'); w,h=im.size
    for _ in range(n):
        r=random.randint(w//12,w//3); x=random.randint(-r,w); y=random.randint(-r,h)
        d.ellipse([x,y,x+r,y+r], fill=col+(random.randint(25,70),))
    return im.filter(ImageFilter.GaussianBlur(3))
def text_center(im, text, size, y, fill=(255,255,255)):
    d=ImageDraw.Draw(im); f=font(size)
    lines=text.split('\n')
    for i,l in enumerate(lines):
        w=d.textlength(l,font=f); d.text(((im.size[0]-w)/2, y+i*size*1.15), l, font=f, fill=fill, stroke_width=max(2,size//25), stroke_fill=(0,0,0))
shows={
 'The Lighthouse Keepers':((18,40,70),(200,140,60),'A family keeps the last lighthouse on a storm-battered coast.'),
 'Orbit Kitchen':((60,20,80),(240,90,120),'Two chefs run the only restaurant on a space station.'),
 'Paper Moons':((10,60,60),(120,220,190),'An animated tale of a girl who folds paper into living things.'),
}
for name,(c1,c2,_) in shows.items():
    d=f'shows/{name}'; os.makedirs(d, exist_ok=True)
    p=shapes(grad(1000,1500,c1,c2),(255,255,255)); text_center(p, name.replace(' ','\n',1) if len(name)>14 else name, 110, 980); p.save(f'{d}/poster.jpg', quality=88)
    b=shapes(grad(1920,1080,c1,c2),(255,255,255),20); b.save(f'{d}/fanart.jpg', quality=85)
    l=Image.new('RGBA',(1200,300),(0,0,0,0)); text_center(l, name, 120, 80); l.save(f'{d}/logo.png')
chan=[('Harbor\nNews 24',(160,20,30)),('Summit\nSports',(20,90,170)),('Summit\nSports 2',(20,120,200)),('Cinema\nGold',(150,110,20)),
      ('Kid\nRocket',(230,120,20)),('Wild\nPlanet',(30,120,60)),('Metro\nComedy',(130,40,150)),('Weather\nNow',(40,150,190))]
os.makedirs('logos', exist_ok=True)
for i,(name,c) in enumerate(chan,1):
    # Square, two lines: the TV shows channel logos in square-ish tiles
    im=Image.new('RGB',(600,600),c); im=shapes(im,(255,255,255),5); d=ImageDraw.Draw(im); f=font(92)
    lines=name.split('\n'); total=len(lines)*105
    for k,l in enumerate(lines):
        w=d.textlength(l,font=f); d.text(((600-w)/2,(600-total)/2+k*105), l, font=f, fill='white', stroke_width=4, stroke_fill='black')
    im.save(f'logos/ch{i}.png')
print('art ok')
