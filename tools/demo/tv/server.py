"""Made-up live TV for the Stingray demo: an M3U playlist, an XMLTV guide and generated streams."""
import datetime, http.server, os, random, socketserver, subprocess, threading
HOST = os.environ.get("PUBLIC", "127.0.0.1:8098")  # set PUBLIC to this host's address:8098
FONT = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"
CHANNELS = [
    (1, "Harbor News 24", "0x8c141e", "News", ["Morning Report", "Harbor Today", "World Desk", "Business Hour", "Evening News", "Late Edition"]),
    (2, "Summit Sports", "0x145aaa", "Sports", ["Hawks vs Owls", "Lynx at Ravens", "Sports Desk", "Foxes vs Bears", "Highlights Hour"]),
    (3, "Summit Sports 2", "0x1478c8", "Sports", ["Tigers vs Wolves", "Racing Live", "Pelicans at Herons", "Golf Weekly"]),
    (4, "Cinema Gold", "0x966e14", "Movie", ["Tears of Steel", "Sintel", "Big Buck Bunny", "Elephants Dream"]),
    (5, "Kid Rocket", "0xe67814", "Kids", ["Paper Moons", "Robot Recess", "The Muddle Pups", "Space Scouts"]),
    (6, "Wild Planet", "0x1e783c", "Documentary", ["Ocean Giants", "Desert Nights", "The Living Forest", "Mountain Kings"]),
    (7, "Metro Comedy", "0x82289a", "Series", ["Orbit Kitchen", "Night Shift Diner", "Stand-Up Tonight", "The Flatmates"]),
    (8, "Weather Now", "0x2896be", "News", ["Weather Now", "Weekend Outlook", "Storm Watch"]),
]
MOVIES = {"Tears of Steel": "/media/movies/Tears of Steel (2012)/Tears of Steel (2012).mov"}
random.seed(42)

def schedule(now):
    """48 hours from 4 hours ago, in 30, 60 or 120 minute programmes, for each channel."""
    start = now.replace(minute=0, second=0, microsecond=0) - datetime.timedelta(hours=4)
    out = []
    for number, name, _, category, titles in CHANNELS:
        t = start; i = number
        while t < start + datetime.timedelta(hours=48):
            title = titles[i % len(titles)]; i += 1
            length = 120 if category in ("Sports", "Movie") else random.choice([30, 60, 60])
            end = t + datetime.timedelta(minutes=length)
            out.append((number, title, category, t, end))
            t = end
    return out

def xmltv():
    now = datetime.datetime.now(datetime.timezone.utc)
    fmt = lambda d: d.strftime("%Y%m%d%H%M%S +0000")
    lines = ['<?xml version="1.0" encoding="UTF-8"?>', '<tv generator-info-name="stingray-demo">']
    for number, name, *_ in CHANNELS:
        lines.append(f'  <channel id="demo{number}"><display-name>{name}</display-name><icon src="http://{HOST}/logos/ch{number}.png"/></channel>')
    for number, title, category, s, e in schedule(now):
        desc = {"Sports": "Live coverage, made up for the Stingray demo.", "News": "The day's made-up headlines.", "Kids": "Made-up fun for younger viewers.",
                "Movie": "A free Blender open movie.", "Documentary": "A made-up look at the natural world."}.get(category, "Made-up comedy.")
        cat = f"<category>{category}</category>" + ("<category>Sports event</category>" if category == "Sports" else "")
        lines.append(f'  <programme start="{fmt(s)}" stop="{fmt(e)}" channel="demo{number}"><title>{title}</title><desc>{desc}</desc>{cat}</programme>')
    lines.append("</tv>")
    return "\n".join(lines).encode()

def m3u():
    lines = ["#EXTM3U"]
    for number, name, *_ in CHANNELS:
        lines.append(f'#EXTINF:-1 tvg-id="demo{number}" tvg-name="{name}" tvg-chno="{number}" tvg-logo="http://{HOST}/logos/ch{number}.png",{name}')
        lines.append(f"http://{HOST}/live/{number}.ts")
    return ("\n".join(lines) + "\n").encode()

def stream_args(number):
    _, name, colour, category, _ = CHANNELS[number - 1]
    if category == "Movie" and os.path.exists(MOVIES["Tears of Steel"]):
        return ["ffmpeg", "-nostdin", "-loglevel", "error", "-re", "-stream_loop", "-1", "-i", MOVIES["Tears of Steel"],
                "-c:v", "libx264", "-preset", "veryfast", "-b:v", "2500k", "-g", "48", "-c:a", "aac", "-b:a", "128k", "-f", "mpegts", "pipe:1"]
    extra = {"Sports": "drawtext=fontfile=%s:text='HAWKS 21   OWLS 17   Q3 8\\:42':fontsize=40:fontcolor=white:box=1:boxcolor=black@0.5:x=(w-tw)/2:y=h/2+120," % FONT,
             "News": "drawtext=fontfile=%s:text='BREAKING  Made-up headlines all day':fontsize=34:fontcolor=white:box=1:boxcolor=0x8c141e@0.9:x=w-mod(t*160\\,w+tw):y=h/2+130," % FONT}.get(category, "")
    vf = (f"{extra}drawtext=fontfile={FONT}:text='{name}':fontsize=72:fontcolor=white:x=(w-tw)/2:y=h/2-80,"
          f"drawtext=fontfile={FONT}:text='%{{localtime\\:%H\\\\\\:%M\\\\\\:%S}}':fontsize=40:fontcolor=0xdddddd:x=(w-tw)/2:y=h/2+20,"
          f"drawbox=x='mod(t*200\\,w)':y=h/2+200:w=200:h=10:color=white@0.5:t=fill")
    return ["ffmpeg", "-nostdin", "-loglevel", "error", "-re", "-f", "lavfi", "-i", f"color=c={colour}:s=1280x720:r=30",
            "-f", "lavfi", "-i", "sine=f=262:sample_rate=48000", "-vf", vf, "-af", "volume=0.03",
            "-c:v", "libx264", "-preset", "veryfast", "-b:v", "2000k", "-g", "60", "-c:a", "aac", "-b:a", "96k", "-f", "mpegts", "pipe:1"]

class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass
    def do_GET(self):
        p = self.path.split("?")[0]
        if p == "/channels.m3u":
            return self.send(m3u(), "audio/x-mpegurl")
        if p == "/guide.xml":
            return self.send(xmltv(), "application/xml")
        if p.startswith("/logos/") and p.endswith(".png") and "/" not in p[7:]:
            path = "/logos/" + p[7:]
            if os.path.exists(path):
                return self.send(open(path, "rb").read(), "image/png")
        if p.startswith("/live/") and p.endswith(".ts"):
            try:
                number = int(p[6:-3])
                args = stream_args(number)
            except (ValueError, IndexError):
                return self.send_error(404)
            self.send_response(200); self.send_header("Content-Type", "video/mp2t"); self.end_headers()
            proc = subprocess.Popen(args, stdout=subprocess.PIPE)
            try:
                while True:
                    chunk = proc.stdout.read(65536)
                    if not chunk:
                        break
                    self.wfile.write(chunk)
            except (BrokenPipeError, ConnectionResetError):
                pass
            finally:
                proc.kill()
            return
        self.send_error(404)
    def send(self, body, kind):
        self.send_response(200); self.send_header("Content-Type", kind); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)

class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True

Server(("0.0.0.0", 8098), Handler).serve_forever()
