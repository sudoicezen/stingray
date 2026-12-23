"""End-to-end check against dev/compose.yml. Run on a fresh stack: python3 dev/e2e.py"""
import json, pathlib, time, urllib.error, urllib.request, uuid

IM, JF = "http://localhost:12283/api", "http://localhost:18080"  # Jellyfin through the proxy
MEDIA = pathlib.Path(__file__).parent.parent / ".dev/media"
PLUGIN = "7c0c6a1e-52a4-4d0b-9a43-6f3b0d6f5c1d"
AUTH = 'MediaBrowser Client="e2e", Device="e2e", DeviceId="e2e", Version="1"'
fails = 0

def call(method, url, body=None, headers=None, raw=False):
    h = dict(headers or {})
    if body is not None and not isinstance(body, bytes):
        body, h["Content-Type"] = json.dumps(body).encode(), "application/json"
    try:
        r = urllib.request.urlopen(urllib.request.Request(url, body, h, method=method), timeout=120)
    except urllib.error.HTTPError as e:
        if raw: return e.code, e.headers, e.read()
        raise SystemExit(f"{method} {url} -> {e.code} {e.read()[:400]}")
    data = r.read()
    if raw: return r.status, r.headers, data
    return json.loads(data) if data else None

def check(name, ok, detail=""):
    global fails
    fails += not ok
    print("PASS" if ok else "FAIL", name, detail)

# --- Immich: user, uploads, album, minimal key
call("POST", f"{IM}/auth/admin-sign-up", {"email": "t@example.com", "password": "test-only", "name": "t"})
tok = call("POST", f"{IM}/auth/login", {"email": "t@example.com", "password": "test-only"})["accessToken"]
ih = {"Authorization": f"Bearer {tok}"}
ids = {}
for f in sorted(MEDIA.iterdir()):
    b = uuid.uuid4().hex
    parts = "".join(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n' for k, v in {
        "deviceAssetId": f.name, "deviceId": "e2e",
        "fileCreatedAt": "2024-05-06T07:08:09.000Z", "fileModifiedAt": "2024-05-06T07:08:09.000Z"}.items())
    body = parts.encode() + f'--{b}\r\nContent-Disposition: form-data; name="assetData"; filename="{f.name}"\r\nContent-Type: application/octet-stream\r\n\r\n'.encode() + f.read_bytes() + f"\r\n--{b}--\r\n".encode()
    ids[f.name] = call("POST", f"{IM}/assets", body, {**ih, "Content-Type": f"multipart/form-data; boundary={b}"})["id"]
album = call("POST", f"{IM}/albums", {"albumName": "Trip: A/B", "assetIds": list(ids.values())}, ih)["id"]
other = call("POST", f"{IM}/albums", {"albumName": "Hidden info", "assetIds": [ids["IMG_2.jpg"]]}, ih)["id"]
def share(album, **opts):
    return call("POST", f"{IM}/shared-links", {"type": "ALBUM", "albumId": album, **opts}, ih)
main = share(album)
link = f"http://photos.test/share/{main['key']}"                    # public name, through the proxy
share(other, slug="our-trip", showMetadata=False)
slug_link = "http://photos.test/s/our-trip"
locked_link = f"http://photos.test/share/{share(other, password='x')['key']}"
single = call("POST", f"{IM}/shared-links", {"type": "INDIVIDUAL", "assetIds": [ids["IMG_1.jpg"]]}, ih)
for _ in range(60):
    if all(call("GET", f"{IM}/assets/{i}/thumbnail?size=preview", None, ih, raw=True)[0] == 200 for i in ids.values()): break
    time.sleep(2)

# --- Jellyfin: wizard, plugin config, library
call("GET", f"{JF}/Startup/User")
call("POST", f"{JF}/Startup/User", {"Name": "admin", "Password": "test-only"})
call("POST", f"{JF}/Startup/Complete")
login = call("POST", f"{JF}/Users/AuthenticateByName", {"Username": "admin", "Pw": "test-only"}, {"Authorization": AUTH})
jh, uid = {"Authorization": f'{AUTH}, Token="{login["AccessToken"]}"'}, login["User"]["Id"]
check("admin endpoints reject anonymous", call("GET", f"{JF}/ImmichSync/Links", raw=True)[0] == 401)
cfg = call("GET", f"{JF}/Plugins/{PLUGIN}/Configuration", headers=jh)
def save(*links, url=""):
    cfg.update(ShareLinks=list(links), ImmichUrl=url)
    call("POST", f"{JF}/Plugins/{PLUGIN}/Configuration", cfg, jh)
    return call("GET", f"{JF}/ImmichSync/Links", headers=jh)

def error(text, *links, url=""):
    r = save(*links, url=url)
    check(f"explained: {text}", text in (r[0]["Error"] or ""), str(r[0]["Error"]))

error("private address", f"http://photos.test/albums/{album}")
error("not an Immich share link", "http://photos.test/")
error("has a password", locked_link)
error("may have expired or been deleted", "http://photos.test/share/" + "A" * 67)
error("single photos", f"http://photos.test/share/{single['key']}")
error("could not reach", f"http://immich-server:1/share/{main['key']}")
error("not like Immich", link, url="http://proxy/web/index.html?")  # any web page, such as a login page
r = save(f"http://nowhere.test/share/{main['key']}", url="http://immich-server:2283")
check("internal address overrides the link's", r[0]["AlbumName"] == "Trip: A/B", str(r))
r = save(link, slug_link)
check("both links resolve through the proxy", [x["AlbumName"] for x in r] == ["Trip: A/B", "Hidden info"], str(r))
folder = call("GET", f"{JF}/ImmichSync/Info", headers=jh)["Folder"]

def sync(expect="Completed"):
    t = next(t for t in call("GET", f"{JF}/ScheduledTasks", headers=jh) if t["Key"] == "ImmichSyncAlbums")
    call("POST", f"{JF}/ScheduledTasks/Running/{t['Id']}", headers=jh)
    while True:
        time.sleep(2)
        t = call("GET", f"{JF}/ScheduledTasks/{t['Id']}", headers=jh)
        if t["State"] == "Idle": break
    check(f"sync task {expect}", t["LastExecutionResult"]["Status"] == expect, t["LastExecutionResult"].get("ErrorMessage") or "")

def items(types, want):
    for _ in range(45):
        r = call("GET", f"{JF}/Items?userId={uid}&recursive=true&includeItemTypes={types}&fields=Path,MediaSources&sortBy=SortName", headers=jh)["Items"]
        if len(r) == want: break
        time.sleep(2)
    return r

sync()
call("POST", f"{JF}/Library/VirtualFolders?name=Immich&collectionType=homevideos&refreshLibrary=true",
     {"LibraryOptions": {"EnablePhotos": True, "PathInfos": [{"Path": folder}]}}, jh)
photos, videos, pa = items("Photo", 4), items("Video", 1), items("PhotoAlbum", 2)
check("3 + 1 real Photo items (poster hidden)", len(photos) == 4, str([p["Name"] for p in photos]))
check("1 Video item", len(videos) == 1, str([v["Name"] for v in videos]))
check("2 PhotoAlbums", len(pa) == 2, str([a["Name"] for a in pa]))

for _ in range(20):  # Jellyfin attaches images shortly after creating the items
    if all("Primary" in p["ImageTags"] for p in photos): break
    time.sleep(1); photos = items("Photo", 4)
check("every photo has an image", all("Primary" in p["ImageTags"] for p in photos))
if photos:
    s, h, d = call("GET", f"{JF}/Items/{photos[0]['Id']}/Download", headers=jh, raw=True)
    check("web slideshow URL returns an image", s == 200 and h["Content-Type"].startswith("image/"), f"{s} {h['Content-Type']} {len(d)}")
    s, h, d = call("GET", f"{JF}/Items/{photos[0]['Id']}/Images/Primary?maxHeight=1080&maxWidth=1920", raw=True)
    check("Roku slideshow URL returns an image", s == 200 and h["Content-Type"].startswith("image/"), f"{s} {h['Content-Type']} {len(d)}")

if videos:
    v = videos[0]["Id"]
    for _ in range(20):  # metadata refresh runs after the item appears
        if "Primary" in videos[0]["ImageTags"]: break
        time.sleep(1); videos = items("Video", 1)
    check("video has a poster", "Primary" in videos[0]["ImageTags"])
    src = call("POST", f"{JF}/Items/{v}/PlaybackInfo?userId={uid}", {}, jh)["MediaSources"][0]
    check("video was probed", any(m["Type"] == "Video" for m in src["MediaStreams"]), f"container={src.get('Container')} ticks={src.get('RunTimeTicks')} {src['Protocol']}")
    print("     link:", src["Path"])
    path = "/" + src["Path"].split("/", 3)[3]
    s, h, d = call("GET", JF + path, headers={"Range": "bytes=100-199"}, raw=True)   # what Roku does
    check("range request via proxy", s == 206 and len(d) == 100, f"{s} {h['Content-Range']}")
    s, h, d = call("HEAD", JF + path, raw=True)
    check("HEAD", s == 200 and not d, f"{s} {h['Content-Length']}")
    parts = path.split("/"); parts[-2] = "0" * 32
    check("forged signature rejected", call("GET", JF + "/".join(parts), raw=True)[0] == 404)
    s, h, d = call("GET", f"{JF}/Videos/{v}/stream?static=true&mediaSourceId={src['Id']}", headers=jh, raw=True)   # Swiftfin, web
    check("server-side stream", s == 200 and len(d) > 1_000_000, f"{s} {len(d)}")
    s, h, d = call("GET", f"{JF}/Videos/{v}/stream.ts?videoCodec=h264&audioCodec=aac&videoBitRate=500000&maxHeight=240&mediaSourceId={src['Id']}", headers=jh, raw=True)
    check("transcode", s == 200 and len(d) > 100_000, f"{s} {len(d)}")

# --- browsing API for Stingray (plugin 0.3)
check("browse list rejects anonymous", call("GET", f"{JF}/ImmichSync/Browse/Albums", raw=True)[0] == 401)
albums = call("GET", f"{JF}/ImmichSync/Browse/Albums", headers=jh)
check("browse lists both albums", [a["AlbumName"] for a in albums] == ["Trip: A/B", "Hidden info"], str(albums))
check("album counts photos and videos", albums[0]["Photos"] == 3 and albums[0]["Videos"] == 1, str(albums[0]))
def local(u):   # links are relative to the server
    check(f"link is relative: {u[:40]}", u.startswith("/ImmichSync/"))
    return JF + u
s, h, d = call("GET", local(albums[0]["Cover"]), raw=True)
check("album cover loads without a login", s == 200 and h["Content-Type"].startswith("image/"), f"{s}")
browse = call("GET", f"{JF}/ImmichSync/Browse/Albums/{albums[0]['LinkId']}/Assets", headers=jh)
dates = [i["Date"] for i in browse["Items"]]
check("assets newest first", dates == sorted(dates, reverse=True), str(dates))
check("4 items, live-photo video part hidden", len(browse["Items"]) == 4, str([i["Type"] for i in browse["Items"]]))
vid = next(i for i in browse["Items"] if i["Type"] == "VIDEO")
img = next(i for i in browse["Items"] if i["Type"] == "IMAGE")
s, h, d = call("GET", local(img["Thumbnail"]), raw=True)
check("thumbnail loads", s == 200 and h["Content-Type"].startswith("image/") and len(d) > 1000, f"{s} {len(d)}")
s, h, d = call("GET", local(img["Preview"]), raw=True)
check("preview loads and is bigger", s == 200 and len(d) > 1000, f"{s} {len(d)}")
forged = local(img["Thumbnail"]).split("/"); forged[-2] = "0" * 32
check("forged image signature rejected", call("GET", "/".join(forged), raw=True)[0] == 404)
s, h, d = call("GET", local(vid["Video"]), headers={"Range": "bytes=0-99"}, raw=True)
check("video link from the list plays", s == 206 and len(d) == 100, f"{s}")
check("unknown album is 404", call("GET", f"{JF}/ImmichSync/Browse/Albums/nope/Assets", headers=jh, raw=True)[0] == 404)

# --- a second sync must not copy anything again, including for the link without metadata
import subprocess
def listing():
    return subprocess.run(["docker", "compose", "-f", str(pathlib.Path(__file__).parent / "compose.yml"), "exec", "-T", "jellyfin",
        "sh", "-c", f"cd '{folder}' && find . -type f -exec stat -c '%n %i %Y' {{}} + | sort"], capture_output=True, text=True, check=True).stdout
before = "\n".join(l for l in listing().splitlines() if ".immich-link" not in l)
sync()
check("nothing copied twice", before == "\n".join(l for l in listing().splitlines() if ".immich-link" not in l))

# --- removal from the album must remove the photo, and nothing else
call("DELETE", f"{IM}/albums/{album}/assets", {"ids": [ids["IMG_3.jpg"]]}, ih)
sync()
check("removed photo disappears", len(items("Photo", 3)) == 3)

# --- a link that stops working keeps its photos, and does not block removing another link
call("DELETE", f"{IM}/shared-links/{main['id']}", None, ih)
sync("Failed")
time.sleep(5)
check("dead link keeps its photos", len(items("Photo", 3)) == 3)
save(link)
sync("Failed")
check("removed link takes its photos along", len(items("Photo", 2)) == 2, listing())
if videos:
    check("video of a dead link is refused", call("GET", JF + path, raw=True)[0] == 401)
save()
sync()
check("no links, no files", listing().startswith("./README.txt") and listing().count("\n") == 1, listing())
check("no links, nothing left in Jellyfin", not items("Photo,Video,PhotoAlbum", 0))
fresh = share(album)
save(f"http://photos.test/share/{fresh['key']}", slug_link)
sync()
check("new link works again", len(items("Photo", 3)) == 3)
raise SystemExit(f"{fails} FAILED" if fails else print("ALL PASSED"))
