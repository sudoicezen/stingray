#!/usr/bin/env python3
"""Configures the Stingray demo Jellyfin by its API: first-run setup, libraries, made-up live TV, made-up users with
some viewing history, and Stingray Server from the catalogue. Run by setup-demo.sh."""
import datetime, json, os, secrets, sys, time, urllib.parse, urllib.request

J, IP = sys.argv[1], sys.argv[2]
AFTER = "--after-restart" in sys.argv
PWFILE = os.path.expanduser("~/stingray-demo/admin-password")
CATALOGUE = "https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json"
AUTH = 'MediaBrowser Client="stingray-demo", Device="setup", DeviceId="stingray-demo-setup", Version="1.0.0"'
token = None

def call(path, body=None, method=None, raw=False):
    headers = {"Content-Type": "application/json", "Authorization": AUTH + (f', Token="{token}"' if token else "")}
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(J + path, data=data, method=method or ("POST" if body is not None else "GET"), headers=headers)
    out = urllib.request.urlopen(req, timeout=60).read()
    return out if raw else (json.loads(out) if out else None)

if not os.path.exists(PWFILE):
    with open(PWFILE, "w") as f:
        f.write(secrets.token_urlsafe(12))
    os.chmod(PWFILE, 0o600)
password = open(PWFILE).read().strip()

if not call("/System/Info/Public").get("StartupWizardCompleted"):
    call("/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
    call("/Startup/User")
    call("/Startup/User", {"Name": "demo", "Password": password})
    call("/Startup/RemoteAccess", {"EnableRemoteAccess": True, "EnableAutomaticPortMapping": False})
    call("/Startup/Complete", method="POST")
    time.sleep(3)
token = call("/Users/AuthenticateByName", {"Username": "demo", "Pw": password})["AccessToken"]

if not AFTER:
    conf = call("/System/Configuration"); conf["ServerName"] = "Stingray Demo"; call("/System/Configuration", conf)
    names = [v["Name"] for v in call("/Library/VirtualFolders")]
    for name, kind, path in (("Movies", "movies", "/media/movies"), ("Shows", "tvshows", "/media/shows")):
        if name not in names:
            call(f"/Library/VirtualFolders?name={name}&collectionType={kind}&refreshLibrary=true", {"LibraryOptions": {"PathInfos": [{"Path": path}]}})
    if not any("8098" in (t.get("Url") or "") for t in call("/System/Configuration/livetv").get("TunerHosts", [])):
        call("/LiveTv/TunerHosts", {"Type": "m3u", "Url": f"http://{IP}:8098/channels.m3u", "FriendlyName": "Stingray demo TV", "AllowStreamSharing": True})
        call("/LiveTv/ListingProviders?validateListings=false&validateLogin=false", {"Type": "xmltv", "Path": f"http://{IP}:8098/guide.xml", "EnableAllTuners": True,
             "MovieCategories": ["Movie"], "SportsCategories": ["Sports", "Sports event"], "NewsCategories": ["News"], "KidsCategories": ["Kids", "Children"]})
    users = [u["Name"] for u in call("/Users")]
    for name in ("Alex", "Sam"):
        if name not in users:
            call("/Users/New", {"Name": name, "Password": ""})
    repos = [r for r in call("/Repositories") if "sudoicezen" not in r["Url"]] + [{"Name": "Stingray", "Url": CATALOGUE, "Enabled": True}]
    call("/Repositories", repos)
    call("/Packages/Installed/Stingray%20Server?assemblyGuid=7c0c6a1e52a44d0b9a436f3b0d6f5c1d&repositoryUrl=" + urllib.parse.quote(CATALOGUE, safe=""), method="POST")
    print("configured; restarting for the plugin")
    sys.exit(0)

# After the restart: scan, load the guide, made-up settings and Alex's viewing history
call("/Library/Refresh", method="POST")
task = [t["Id"] for t in call("/ScheduledTasks") if t["Key"] == "RefreshGuide"][0]
call(f"/ScheduledTasks/Running/{task}", method="POST")
guid = "7c0c6a1e52a44d0b9a436f3b0d6f5c1d"
c = call(f"/Plugins/{guid}/Configuration"); c.update({"RemotePhoneUrl": "https://jellyfin.example.com", "WebThemeEnabled": True, "WebTheme": "estuary"}); call(f"/Plugins/{guid}/Configuration", c)
time.sleep(90)
alex = {u["Name"]: u["Id"] for u in call("/Users")}["Alex"]
items = call(f"/Items?Recursive=true&IncludeItemTypes=Movie,Series,Episode&Fields=RunTimeTicks&userId={alex}")["Items"]
by = {((i.get("SeriesName"), i.get("IndexNumber")) if i["Type"] == "Episode" else i["Name"]): i for i in items}
now = datetime.datetime.now(datetime.timezone.utc)
def ud(item, played=False, pct=0, fav=False, ago=0):
    body = {"Played": played, "IsFavorite": fav}
    if pct: body["PlaybackPositionTicks"] = int(item.get("RunTimeTicks", 0) * pct)
    if played or pct: body["LastPlayedDate"] = (now - datetime.timedelta(hours=ago)).strftime("%Y-%m-%dT%H:%M:%S.0000000Z")
    call(f"/UserItems/{item['Id']}/UserData?userId={alex}", body)
for key, kw in ((("Big Buck Bunny"), dict(played=True, fav=True, ago=30)), ("Tears of Steel", dict(played=True, ago=20)), ("Sintel", dict(pct=0.32, ago=2)),
                (("Orbit Kitchen", 1), dict(played=True, ago=9)), (("Orbit Kitchen", 2), dict(played=True, ago=8)), (("Orbit Kitchen", 3), dict(pct=0.45, ago=1)),
                (("The Lighthouse Keepers", 1), dict(played=True, ago=26)), (("The Lighthouse Keepers", 2), dict(played=True, ago=25)), ("Paper Moons", dict(fav=True))):
    if key in by:
        ud(by[key], **kw)
print("demo ready")
