"""Stingray Scanner: confirm the deep checker's dead channels using only free tuners.

The deep stream-checker (IPTV Checker) finds channels that look dead. This plugin is the
confirmer: in a background loop it re-probes each suspected-dead channel on the tuners nobody
is watching, reading Dispatcharr's own live connection counts so it never exceeds the
provider's stream limit and backs off the moment a viewer tunes in. A channel is moved to a
reversible "Graveyard" group (and hidden from the guide) only after it fails several spaced-out
confirmation passes; anything that comes back alive is cleared, and a channel that recovers
after being moved is put back exactly where it was.

Pure helpers (prime-time window, reserve math, suspect parsing, confirmation decisions) are
kept free of Django and ffmpeg so they can be unit-tested directly.
"""
from __future__ import annotations

import datetime
import json
import logging
import os
import shutil
import socket
import subprocess
import time
from concurrent.futures import ThreadPoolExecutor

PLUGIN_KEY = "stingray_scanner"
LOGGER = logging.getLogger("plugins.stingray_scanner")

_HERE = os.path.dirname(os.path.abspath(__file__))
with open(os.path.join(_HERE, "plugin.json"), encoding="utf-8") as _f:
    _META = json.load(_f)
FIELDS = _META["fields"]

FFMPEG = shutil.which("ffmpeg") or "/usr/bin/ffmpeg"
CHECKER_DIR = "/data/plugins/_data/iptv-checker"
CONFIRM_FILE = "confirm.json"
FLAKY_FILE = "flaky.json"
HEALTH_FILE = "health.json"

# Stable public anchors used to tell "this server's own internet is down" apart from a dead stream.
# We only need raw TCP reachability, so these are probed by IP:port (no DNS, no payload).
WAN_ANCHORS = [("1.1.1.1", 443), ("8.8.8.8", 443), ("9.9.9.9", 443)]


# --------------------------------------------------------------------------- small utilities

def _now():
    return datetime.datetime.now(datetime.timezone.utc)


def _int(settings, key, default, lo, hi):
    try:
        return max(lo, min(hi, int(settings.get(key, default))))
    except (TypeError, ValueError):
        return default


def _bool(settings, key, default):
    v = settings.get(key, default)
    if isinstance(v, bool):
        return v
    return str(v).strip().lower() in ("1", "true", "yes", "on")


def _load_json(path, default):
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return json.load(fh)
    except Exception:
        return default


def _save_json(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(data, fh, separators=(",", ":"))
    os.replace(tmp, path)


def _data_dir():
    try:
        from apps.plugins.loader import PluginManager
        plugin = PluginManager.get().get_plugin(PLUGIN_KEY)
        if plugin and plugin.data_dir:
            return plugin.data_dir
    except Exception:
        LOGGER.debug("Could not look up Dispatcharr plugin storage", exc_info=True)
    from apps.plugins.models import PluginConfig
    cfg = PluginConfig.objects.filter(key=PLUGIN_KEY).first()
    slug = cfg.slug if cfg else None
    if not isinstance(slug, str) or slug in ("", ".", "..") or os.path.basename(slug) != slug:
        slug = PLUGIN_KEY
    plugins_dir = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    return os.path.join(plugins_dir, "_data", slug)


def _settings_from_db():
    from apps.plugins.models import PluginConfig
    cfg = PluginConfig.objects.filter(key=PLUGIN_KEY).first()
    merged = {f["id"]: f.get("default") for f in FIELDS if f.get("type") != "info"}
    if cfg and cfg.settings:
        merged.update(cfg.settings)
    return merged, bool(cfg and cfg.enabled)


# --------------------------------------------------------------------------- pure logic (unit-tested)

def _in_prime(hour, start, end):
    """Is `hour` within the prime-time window [start, end)? end=24 means up to midnight; a window
    whose end is at or before its start wraps past midnight."""
    start %= 24
    if end >= 24:
        end = 24
    if end == start:
        return True  # whole day
    if start < end:
        return start <= hour < end
    return hour >= start or hour < end


def _reserve_now(settings, hour):
    """How many tuners to keep free right now, given the reserve mode and the current hour."""
    mode = str(settings.get("reserve_mode", "prime_time") or "prime_time")
    n = _int(settings, "reserve_tuners", 1, 0, 100)
    if mode == "never" or n <= 0:
        return 0
    if mode == "all_day":
        return n
    start = _int(settings, "prime_start_hour", 17, 0, 23)
    end = _int(settings, "prime_end_hour", 24, 1, 24)
    return n if _in_prime(hour, start, end) else 0


def _suspects_from_rows(rows):
    """From the checker's per-stream result rows, return {channel_id: {"name", "dead"}} for every
    channel whose streams were all checked dead (at least one checked, none Alive). Newest row per
    stream wins, so callers must feed rows oldest-first."""
    status = {}  # stream_id -> (channel_id, name, status)
    for r in rows:
        sid = r.get("stream_id")
        if sid is None:
            continue
        status[sid] = (r.get("channel_id"), r.get("channel_name"), r.get("status"))
    agg = {}
    for _sid, (cid, name, st) in status.items():
        if cid is None:
            continue
        a = agg.setdefault(cid, {"name": name, "alive": 0, "dead": 0})
        if name:
            a["name"] = name
        if st == "Alive":
            a["alive"] += 1
        else:
            a["dead"] += 1
    return {cid: {"name": v["name"], "dead": v["dead"]}
            for cid, v in agg.items() if v["alive"] == 0 and v["dead"] > 0}


def _due(entry, now, interval_seconds):
    """Is a suspect due for a confirmation pass? New suspects are always due."""
    if not entry or not entry.get("last"):
        return True
    try:
        last = datetime.datetime.fromisoformat(entry["last"])
    except (TypeError, ValueError):
        return True
    return (now - last).total_seconds() >= interval_seconds


def _decide(entry, alive, now, confirm_passes, dry_run):
    """Apply a probe result to a ledger entry. Returns (new_entry, action) where action is one of
    'none', 'move' (confirmed dead, move to Graveyard) or 'restore' (recovered, bring back)."""
    e = dict(entry or {})
    e["last"] = now.isoformat()
    state = e.get("state", "pending")
    if alive:
        e["fails"] = 0
        e["would_move"] = False
        if state == "graveyard":
            e["state"] = "pending"
            return e, "restore"
        return e, "none"
    # dead
    e["fails"] = int(e.get("fails", 0)) + 1
    if state == "graveyard":
        return e, "none"  # already moved; keep counting but nothing to do
    if e["fails"] >= confirm_passes:
        if dry_run:
            e["would_move"] = True
            return e, "none"
        e["state"] = "graveyard"
        e["would_move"] = False
        return e, "move"
    return e, "none"


def _decide_flaky(entry, flaky, now, confirm_passes, dry_run):
    """Apply a flaky measurement to a flaky-ledger entry. Returns (new_entry, action) where action is
    'none', 'buffer' (confirmed chronically flaky, switch to the delay-buffer profile) or 'unbuffer'
    (runs clean again, switch back)."""
    e = dict(entry or {})
    e["last"] = now.isoformat()
    state = e.get("state", "ok")
    if not flaky:
        e["flakes"] = 0
        e["would_buffer"] = False
        if state == "buffered":
            e["state"] = "ok"
            return e, "unbuffer"
        return e, "none"
    e["flakes"] = int(e.get("flakes", 0)) + 1
    if state == "buffered":
        return e, "none"
    if e["flakes"] >= confirm_passes:
        if dry_run:
            e["would_buffer"] = True
            return e, "none"
        e["state"] = "buffered"
        e["would_buffer"] = False
        return e, "buffer"
    return e, "none"


def _provider_down(candidate_alive, canary_alive):
    """Decide, from one tick's probe results, whether the provider/internet is down so we must NOT
    act on any "dead" verdict (a lapsed subscription or an outage makes every stream fail at once).

    candidate_alive: bools for the suspect/graveyard channels probed this tick.
    canary_alive:    bools for known-good reference channels, probed only when every candidate failed.

    Returns True only when we probed something, nothing we tried worked, and no reference worked
    either -- i.e. the failure is systemic, not channel-specific. Fail safe: when unsure, treat as
    an outage and change nothing."""
    if not candidate_alive:
        return False  # nothing probed; nothing to decide or risk
    if any(candidate_alive):
        return False  # at least one suspect works -> provider is clearly up
    if any(canary_alive):
        return False  # a healthy reference works -> these channels really are dead
    return True       # everything we tried is dead -> systemic outage, don't graveyard anything


def _healthy_from_rows(rows):
    """Channel ids the deep checker last saw with at least one Alive stream -- candidates to use as
    'known-good' references. Newest row per stream wins, so feed rows oldest-first."""
    status = {}
    for r in rows:
        sid = r.get("stream_id")
        if sid is None:
            continue
        status[sid] = (r.get("channel_id"), r.get("status"))
    agg = {}
    for cid, st in status.values():
        if cid is None:
            continue
        a = agg.setdefault(cid, [0, 0])
        if st == "Alive":
            a[0] += 1
        else:
            a[1] += 1
    return [cid for cid, (al, _de) in agg.items() if al > 0]


def _speedtest_degraded(latest, now, max_age_min, min_mbps, max_ping_ms):
    """Judge a speedtest-tracker 'latest result' payload. Returns True (line was recently failing or
    badly degraded), False (recent and fine), or None (no usable/recent reading -> ignore this
    signal). Only recent results count, so a stale nightly result never gates daytime scanning."""
    if not isinstance(latest, dict):
        return None
    data = latest.get("data") if isinstance(latest.get("data"), dict) else latest
    # freshness
    ts = data.get("created_at") or data.get("updated_at")
    if ts:
        try:
            t = datetime.datetime.fromisoformat(str(ts).replace("Z", "+00:00"))
            if t.tzinfo is None:
                t = t.replace(tzinfo=datetime.timezone.utc)
            if (now - t).total_seconds() > max_age_min * 60:
                return None  # too old to trust as a 'right now' signal
        except (TypeError, ValueError):
            pass
    # outright failure flags
    healthy = data.get("healthy")
    status = str(data.get("status") or "").lower()
    if healthy is False or status in ("failed", "error"):
        return True
    # degraded thresholds (download may be bytes/s or Mbps depending on version; normalise generously)
    dl = data.get("download")
    try:
        dl = float(dl)
        mbps = dl / 125000.0 if dl > 10000 else dl  # bytes/s -> Mbps, else assume already Mbps
        if mbps and mbps < min_mbps:
            return True
    except (TypeError, ValueError):
        pass
    ping = data.get("ping")
    try:
        if ping is not None and float(ping) > max_ping_ms:
            return True
    except (TypeError, ValueError):
        pass
    return False


# --------------------------------------------------------------------------- Django / probe side

def _tcp_ok(host, port, timeout):
    try:
        with socket.create_connection((host, int(port)), timeout=timeout):
            return True
    except Exception:
        return False


def _wan_reachable(connect, anchors, timeout, need):
    ok = 0
    for host, port in anchors:
        if connect(host, port, timeout):
            ok += 1
            if ok >= need:
                return True
    return False


def _wan_ok(connect=None, anchors=WAN_ANCHORS, timeout=4, need=2, attempts=2, retry_delay=1.5):
    """True if this server's own internet is up right now: a quick TCP reach to stable public anchors
    (by IP, no DNS). Real-time, so it catches a live dropout that a scheduled speedtest would miss.
    A failed sweep is retried once after a short pause, so a momentary blip (or the first second after
    a restart) never trips a false 'internet down' -- a real outage still fails every sweep."""
    connect = connect or _tcp_ok
    for i in range(max(1, attempts)):
        if _wan_reachable(connect, anchors, timeout, need):
            return True
        if i + 1 < attempts and retry_delay:
            time.sleep(retry_delay)
    return False


def _speedtest_latest(settings, timeout=8):
    """Read speedtest-tracker's latest result via its API, if a URL+token are configured. Returns the
    parsed JSON (dict) or None. Read-only; never raises."""
    url = str(settings.get("speedtest_url", "") or "").strip().rstrip("/")
    token = str(settings.get("speedtest_token", "") or "").strip()
    if not url or not token:
        return None
    try:
        import urllib.request
        req = urllib.request.Request(
            url + "/api/v1/results/latest",
            headers={"Authorization": "Bearer " + token, "Accept": "application/json"})
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            return json.loads(resp.read().decode("utf-8", "replace"))
    except Exception:
        LOGGER.debug("Stingray Scanner: speedtest-tracker read failed", exc_info=True)
        return None


def _set_health(data_dir, state, detail=""):
    """Record the scanner's current health-gate state for `status` to report (ok|internet|provider|
    degraded). Stamps 'since' on a change so we can say how long an outage has lasted."""
    p = os.path.join(data_dir, HEALTH_FILE)
    cur = _load_json(p, {})
    if not isinstance(cur, dict):
        cur = {}
    now = _now().isoformat()
    if cur.get("state") != state:
        cur = {"state": state, "since": now}
    cur["last"] = now
    if detail:
        cur["detail"] = detail
    _save_json(p, cur)
    return cur

def _tz():
    name = "UTC"
    try:
        from core.models import CoreSettings
        name = CoreSettings.get_system_settings().get("time_zone") or "UTC"
    except Exception:
        pass
    try:
        from zoneinfo import ZoneInfo
        return ZoneInfo(name)
    except Exception:
        return datetime.timezone.utc


def _local_hour():
    return datetime.datetime.now(_tz()).hour


def _free_slots(settings):
    """Return ({profile_id: free_tuners}, {account_id: profile_id}) from Dispatcharr's own live
    connection counts, after subtracting the reserve for the current hour."""
    reserve = _reserve_now(settings, _local_hour())
    slots, prof_by_account = {}, {}
    try:
        from apps.m3u.models import M3UAccount
        from apps.m3u import connection_pool
        from core.utils import RedisClient
        r = RedisClient.get_client()
    except Exception:
        LOGGER.debug("Stingray Scanner: connection-pool imports failed", exc_info=True)
        return slots, prof_by_account
    for acc in M3UAccount.objects.filter(is_active=True):
        prof = acc.profiles.filter(is_active=True, max_streams__gt=0).order_by("id").first()
        if not prof:
            continue
        try:
            used = connection_pool.get_profile_connection_count(prof, r)
        except Exception:
            used = 0
        slots[prof.id] = max(0, prof.max_streams - used - reserve)
        prof_by_account[acc.id] = prof.id
    return slots, prof_by_account


def _read_checker_rows():
    """Read the deep checker's latest result rows, oldest file first so newest status wins."""
    rows = []
    # results.json is a bare list; results_window.json is {"rows": [...]}; partial is JSONL of {"row": {...}}
    data = _load_json(os.path.join(CHECKER_DIR, "results.json"), None)
    if isinstance(data, list):
        rows.extend(data)
    elif isinstance(data, dict):
        rows.extend(data.get("rows") or [])
    win = _load_json(os.path.join(CHECKER_DIR, "results_window.json"), None)
    if isinstance(win, dict):
        rows.extend(win.get("rows") or [])
    partial = os.path.join(CHECKER_DIR, "results_partial.jsonl")
    try:
        with open(partial, "r", encoding="utf-8") as fh:
            for line in fh:
                line = line.strip()
                if not line:
                    continue
                try:
                    o = json.loads(line)
                except ValueError:
                    continue
                if isinstance(o, dict) and isinstance(o.get("row"), dict):
                    rows.append(o["row"])
    except OSError:
        pass
    return rows


def _current_suspects(settings):
    """{channel_id: {"name","number","urls":[...],"account_id"}} for suspects that still exist,
    are below max_number, and are not already in the Graveyard group."""
    from apps.channels.models import Channel
    max_number = _int(settings, "max_number", 2000, 1, 1000000)
    group_name = str(settings.get("move_to_group", "Graveyard") or "Graveyard")
    flagged = _suspects_from_rows(_read_checker_rows())
    ids = [cid for cid in flagged if isinstance(cid, int)]
    out = {}
    if not ids:
        return out
    channels = (Channel.objects
                .filter(id__in=ids, channel_number__lt=max_number, channel_number__isnull=False)
                .select_related("channel_group")
                .prefetch_related("streams"))
    for ch in channels:
        if ch.channel_group and ch.channel_group.name == group_name:
            continue  # already parked
        streams = list(ch.streams.all())
        urls = [s.url for s in streams if getattr(s, "url", None)]
        acct = None
        for s in streams:
            acct = getattr(s, "m3u_account_id", None)
            if acct:
                break
        out[str(ch.id)] = {"name": ch.name, "number": ch.channel_number, "urls": urls, "account_id": acct}
    return out


def _probe(url, timeout):
    """True if ffmpeg decodes at least one frame from url within timeout seconds."""
    try:
        res = subprocess.run(
            [FFMPEG, "-hide_banner", "-loglevel", "error",
             "-rw_timeout", str(int(timeout * 1_000_000)),
             "-i", url, "-frames:v", "1", "-f", "null", "-"],
            timeout=timeout + 5, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        return res.returncode == 0
    except Exception:
        return False


def _probe_channel(urls, timeout):
    """One channel = one tuner: probe its streams one at a time, stop at the first that works."""
    for u in urls[:6]:
        if _probe(u, timeout):
            return True
    return False


def _measure(url, seconds, ratio_percent):
    """Watch url for `seconds` and judge it. Returns (alive, flaky): flaky means it played but content
    arrived sustainedly below ratio_percent of real time (starving/stuttering). Reads ffmpeg's own
    speed= readout, the same content-rate-vs-realtime signal the delay buffer logs."""
    try:
        p = subprocess.run(
            [FFMPEG, "-hide_banner", "-loglevel", "error", "-i", url, "-t", str(int(seconds)),
             "-f", "null", "-", "-progress", "pipe:1", "-nostats"],
            timeout=seconds + 15, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True)
    except Exception:
        return False, False
    speeds = []
    for line in (p.stdout or "").splitlines():
        if line.startswith("speed="):
            v = line.split("=", 1)[1].strip().rstrip("x")
            try:
                speeds.append(float(v))
            except ValueError:
                pass
    if p.returncode != 0 and not speeds:
        return False, False  # produced nothing: dead, not flaky (the dead track handles it)
    if not speeds:
        return True, False
    tail = speeds[2:] or speeds  # drop warm-up samples
    tail.sort()
    median = tail[len(tail) // 2]
    return True, median < (ratio_percent / 100.0)


def _measure_channel(urls, seconds, ratio_percent):
    """Measure a channel on its first working stream. Returns (alive, flaky)."""
    for u in urls[:3]:
        alive, flaky = _measure(u, seconds, ratio_percent)
        if alive:
            return True, flaky
    return False, False


def _reference_channels(settings, data_dir, limit, exclude_ids):
    """URL lists for a few channels we have recent reason to believe are healthy, to tell a
    provider/internet outage apart from a genuinely dead channel. Prefers channels our flaky ledger
    last saw clean, then channels the deep checker last marked Alive. Excludes exclude_ids."""
    from apps.channels.models import Channel
    ordered = []
    fled = _load_json(os.path.join(data_dir, FLAKY_FILE), {})
    if isinstance(fled, dict):
        oks = [((e.get("last") or ""), int(cid)) for cid, e in fled.items()
               if e.get("state") == "ok" and str(cid).lstrip("-").isdigit()]
        oks.sort(reverse=True)  # most recently seen clean first
        ordered += [cid for _l, cid in oks]
    try:
        ordered += _healthy_from_rows(_read_checker_rows())
    except Exception:
        LOGGER.debug("Stingray Scanner: reference lookup from checker failed", exc_info=True)
    seen, picked = set(exclude_ids or ()), []
    for cid in ordered:
        if cid in seen:
            continue
        seen.add(cid)
        picked.append(cid)
        if len(picked) >= max(1, limit) * 4:
            break
    out = []
    if not picked:
        return out
    for ch in Channel.objects.filter(id__in=picked).prefetch_related("streams"):
        urls = [s.url for s in ch.streams.all() if getattr(s, "url", None)]
        if urls:
            out.append(urls)
        if len(out) >= limit:
            break
    return out


def _canary_alive(settings, data_dir, exclude_ids, timeout, limit=3):
    """True if any known-good reference channel plays right now -- i.e. the provider is up, so an
    all-dead batch of suspects is really dead and not a subscription lapse/outage."""
    for urls in _reference_channels(settings, data_dir, limit, exclude_ids):
        if _probe_channel(urls, timeout):
            return True
    return False


def _reference_clean(settings, data_dir, seconds, ratio_percent, exclude_ids, limit=2):
    """Measure a known-good reference channel at the same moment we're about to buffer a 'flaky' one.
    Returns True (a reference plays smoothly -> the slowness is the channel's own fault, safe to
    buffer), False (a reference is also stuttering -> blame the pipe, don't buffer), or None (couldn't
    measure any reference -> unknown, caller should hold)."""
    for urls in _reference_channels(settings, data_dir, limit, exclude_ids):
        alive, flaky = _measure_channel(urls, seconds, ratio_percent)
        if alive:
            return not flaky
    return None


def _apply_buffer_profile(ch, profile_name):
    """Switch a channel to the delay-buffer stream profile. Returns (orig_profile_id, ok)."""
    from core.models import StreamProfile
    prof = StreamProfile.objects.filter(name__iexact=profile_name).first()
    if not prof:
        return None, False
    orig = ch.stream_profile_id
    ch.stream_profile = prof
    ch.save(update_fields=["stream_profile"])
    return orig, True


def _clear_buffer_profile(ch, orig_profile_id):
    """Put a channel's stream profile back to what it was (None falls back to the instance default)."""
    ch.stream_profile_id = orig_profile_id
    ch.save(update_fields=["stream_profile"])


def _flaky_phase(settings, data_dir, budget, now, logger, gate_enabled=True, st_degraded=False):
    """Measure a few channels in rotation for stutter on tuners left free after dead-channel work, and
    buffer/un-buffer accordingly. Keeps its own ledger (flaky.json). Returns (checked, buffered, unbuffered).

    Before buffering a channel for being 'flaky', confirm the slowness is the channel's own: a recent
    bad speedtest, or a reference channel stuttering at the same moment, means the pipe is to blame
    and we hold off (never buffer a good channel because the internet or provider hiccuped)."""
    if not _bool(settings, "flaky_enabled", True):
        return 0, 0, 0
    remaining = sum(max(0, b) for b in budget.values())
    cap = min(remaining, _int(settings, "flaky_per_tick", 1, 0, 20))
    if cap <= 0:
        return 0, 0, 0

    recheck = _int(settings, "flaky_recheck_hours", 6, 1, 24 * 30) * 3600
    seconds = _int(settings, "flaky_probe_seconds", 30, 5, 300)
    ratio = _int(settings, "flaky_ratio_percent", 70, 10, 100)
    passes = _int(settings, "flaky_confirm_passes", 3, 1, 50)
    max_number = _int(settings, "max_number", 2000, 1, 1000000)
    profile_name = str(settings.get("buffer_profile", "reservoarr") or "reservoarr")
    dry_run = _bool(settings, "dry_run", True)

    from apps.channels.models import Channel
    fpath = os.path.join(data_dir, FLAKY_FILE)
    fled = _load_json(fpath, {})
    if not isinstance(fled, dict):
        fled = {}

    def due(cid):
        e = fled.get(str(cid))
        if not e or not e.get("last"):
            return True
        try:
            last = datetime.datetime.fromisoformat(e["last"])
        except (TypeError, ValueError):
            return True
        return (now - last).total_seconds() >= recheck

    chans = list(Channel.objects.filter(channel_number__lt=max_number, channel_number__isnull=False)
                 .values("id", "name", "channel_number"))
    candidates = [c for c in chans if due(c["id"])]
    candidates.sort(key=lambda c: (fled.get(str(c["id"])) or {}).get("last") or "")  # never-checked first
    picked = candidates[:cap]
    if not picked:
        return 0, 0, 0

    name_by = {c["id"]: (c["name"], c["channel_number"]) for c in picked}
    url_by = {}
    for ch in Channel.objects.filter(id__in=[c["id"] for c in picked]).prefetch_related("streams"):
        url_by[ch.id] = [s.url for s in ch.streams.all() if getattr(s, "url", None)]

    jobs = [(c["id"], url_by.get(c["id"], [])) for c in picked]
    with ThreadPoolExecutor(max_workers=max(1, len(jobs))) as pool:
        results = list(pool.map(lambda j: (j[0], _measure_channel(j[1], seconds, ratio)), jobs))

    checked = buffered = unbuffered = 0
    for cid, (alive, flaky) in results:
        scid = str(cid)
        checked += 1
        if not alive:
            # dead is the other track's job; just stamp so the rotation moves on
            e = fled.setdefault(scid, {"flakes": 0, "state": "ok"})
            e["last"] = now.isoformat()
            e["name"], e["number"] = name_by[cid]
            continue
        entry, action = _decide_flaky(fled.get(scid), flaky, now, passes, dry_run)
        entry["name"], entry["number"] = name_by[cid]
        if action == "buffer" and gate_enabled:
            ref = None if st_degraded else _reference_clean(
                settings, data_dir, min(seconds, 20), ratio, {cid})
            if st_degraded or ref is not True:
                # The pipe is (or might be) the culprit, not this channel -> hold off, don't buffer.
                entry["state"] = "ok"
                entry["flakes"] = max(0, int(entry.get("flakes", 0)) - 1)
                entry["would_buffer"] = False
                why = ("recent speedtest degraded" if st_degraded
                       else "a reference channel is also stuttering" if ref is False
                       else "no healthy reference to compare against")
                logger.info("Stingray Scanner: held buffering '%s' \u2014 %s", entry["name"], why)
                action = "none"
        fled[scid] = entry
        try:
            if action == "buffer":
                ch = Channel.objects.filter(id=cid).first()
                if ch:
                    orig, ok = _apply_buffer_profile(ch, profile_name)
                    if ok:
                        entry["orig_profile"] = orig
                        buffered += 1
                        logger.info("Stingray Scanner: buffered '%s' (flaky x%d) via %s",
                                    entry["name"], entry.get("flakes"), profile_name)
                    else:
                        entry["state"] = "ok"
                        logger.warning("Stingray Scanner: buffer profile %r not found; left '%s' as-is",
                                       profile_name, entry["name"])
            elif action == "unbuffer":
                ch = Channel.objects.filter(id=cid).first()
                if ch:
                    _clear_buffer_profile(ch, entry.get("orig_profile"))
                    unbuffered += 1
                    logger.info("Stingray Scanner: un-buffered '%s' (recovered)", entry["name"])
                entry.pop("orig_profile", None)
        except Exception:
            logger.exception("Stingray Scanner: flaky action on %s failed", cid)

    _save_json(fpath, fled)
    return checked, buffered, unbuffered


def _graveyard_group(name):
    from apps.channels.models import ChannelGroup
    grp, _ = ChannelGroup.objects.get_or_create(name=name)
    return grp


def _urls_for(cid):
    from apps.channels.models import Channel
    ch = Channel.objects.filter(id=int(cid)).prefetch_related("streams").first()
    if not ch:
        return None, []
    return ch, [s.url for s in ch.streams.all() if getattr(s, "url", None)]


def _scan_tick(settings, data_dir, logger=LOGGER):
    """One confirmation pass: probe due suspects on free tuners, update the ledger, act on results."""
    from django.db import close_old_connections
    close_old_connections()

    dry_run = _bool(settings, "dry_run", True)
    group_name = str(settings.get("move_to_group", "Graveyard") or "Graveyard")
    confirm_passes = _int(settings, "confirm_passes", 3, 1, 50)
    interval = _int(settings, "confirm_interval_minutes", 20, 1, 1440) * 60
    timeout = _int(settings, "probe_timeout", 60, 2, 600)
    now = _now()
    gate_enabled = _bool(settings, "health_gate_enabled", True)

    # Safety gate 1 (real-time, free): is THIS server's internet up right now? A live dropout makes
    # every stream look dead/flaky, so if the pipe is down we probe nothing and reach no verdicts.
    if gate_enabled and not _wan_ok():
        _set_health(data_dir, "internet", "public anchors unreachable")
        logger.warning("Stingray Scanner: server internet looks down \u2014 skipping pass (no verdicts)")
        return {"checked": 0, "free": 0, "moved": 0, "restored": 0, "suspects": 0,
                "dry_run": dry_run, "flaky_checked": 0, "buffered": 0, "unbuffered": 0,
                "skipped": "internet"}

    # Secondary signal: was the last scheduled speedtest recently failing/degraded? Used to hold off
    # buffering (not to graveyard), since a slow line fakes "flaky". Inert until a token is set.
    st_degraded = False
    if gate_enabled:
        st = _speedtest_latest(settings)
        if st is not None:
            st_degraded = bool(_speedtest_degraded(
                st, now,
                _int(settings, "speedtest_max_age_min", 90, 5, 1440),
                _int(settings, "speedtest_min_mbps", 10, 0, 100000),
                _int(settings, "speedtest_max_ping_ms", 250, 1, 100000)))

    path = os.path.join(data_dir, CONFIRM_FILE)
    ledger = _load_json(path, {})
    if not isinstance(ledger, dict):
        ledger = {}

    suspects = _current_suspects(settings)

    # Keep probing channels we already moved (so they can be restored); drop cleared pendings.
    graveyard_ids = {cid for cid, e in ledger.items() if e.get("state") == "graveyard"}
    for cid in list(ledger.keys()):
        if ledger[cid].get("state") != "graveyard" and cid not in suspects:
            ledger.pop(cid, None)
    for cid, s in suspects.items():
        e = ledger.setdefault(cid, {"fails": 0, "state": "pending"})
        e["name"] = s["name"]
        e["number"] = s["number"]
        e["account_id"] = s["account_id"]

    # What to check this tick: due suspects + due graveyarded (for recovery), oldest check first.
    candidates = [cid for cid in ledger if (cid in suspects or cid in graveyard_ids)
                  and _due(ledger[cid], now, interval)]
    candidates.sort(key=lambda c: ledger[c].get("last") or "")

    slots, prof_by_account = _free_slots(settings)
    budget = dict(slots)
    jobs = []  # (cid, urls)
    for cid in candidates:
        if cid in suspects:
            urls = suspects[cid]["urls"]
            acct = suspects[cid]["account_id"]
        else:
            _ch, urls = _urls_for(cid)
            acct = ledger[cid].get("account_id")
        pid = prof_by_account.get(acct)
        if pid is None or budget.get(pid, 0) <= 0:
            pid = next((p for p, b in budget.items() if b > 0), None)
        if pid is None:
            break  # no free tuners left this tick
        if not urls:
            continue
        budget[pid] -= 1
        jobs.append((cid, urls))

    alive_by = {}
    if jobs:
        with ThreadPoolExecutor(max_workers=len(jobs)) as pool:
            alive_by = dict(zip([c for c, _ in jobs],
                                pool.map(lambda j: _probe_channel(j[1], timeout), jobs)))

    # Safety gate 2 (provider/subscription): if every suspect we probed is dead, that is ambiguous
    # (all genuinely dead, OR a lapsed subscription / provider outage). Disambiguate against a known-
    # good reference; only when the reference is dead too do we treat it as an outage and reach NO
    # verdicts this tick -- no fail counts incremented, nothing moved, so recovery is automatic.
    if gate_enabled and alive_by:
        probed = list(alive_by.values())
        canary = []
        if not any(probed):
            canary = [_canary_alive(settings, data_dir, {int(c) for c in alive_by}, timeout)]
        if _provider_down(probed, canary):
            _set_health(data_dir, "provider", "all %d probed dead; reference dead" % len(probed))
            logger.warning("Stingray Scanner: provider/subscription appears down (%d probed, all dead; "
                           "reference dead) \u2014 no verdicts this pass", len(probed))
            _save_json(path, ledger)  # persist name/number updates only; no state changes
            return {"checked": len(jobs), "free": sum(slots.values()), "moved": 0, "restored": 0,
                    "suspects": len(suspects), "dry_run": dry_run, "flaky_checked": 0,
                    "buffered": 0, "unbuffered": 0, "skipped": "provider"}
        _set_health(data_dir, "degraded" if st_degraded else "ok")
    elif gate_enabled:
        _set_health(data_dir, "degraded" if st_degraded else "ok")

    moved = restored = 0
    for cid, alive in alive_by.items():
        entry, action = _decide(ledger.get(cid), alive, now, confirm_passes, dry_run)
        ledger[cid] = entry
        try:
            if action == "move":
                ch, _urls = _urls_for(cid)
                if ch:
                    entry["orig_group"] = ch.channel_group_id
                    entry["orig_hidden"] = bool(getattr(ch, "hidden_from_output", False))
                    ch.channel_group = _graveyard_group(group_name)
                    if hasattr(ch, "hidden_from_output"):
                        ch.hidden_from_output = True
                        ch.save(update_fields=["channel_group", "hidden_from_output"])
                    else:
                        ch.save(update_fields=["channel_group"])
                    moved += 1
                    logger.info("Stingray Scanner: moved '%s' to %s after %d confirmations",
                                entry.get("name"), group_name, entry.get("fails"))
            elif action == "restore":
                ch, _urls = _urls_for(cid)
                if ch:
                    ch.channel_group_id = entry.get("orig_group")
                    if hasattr(ch, "hidden_from_output"):
                        ch.hidden_from_output = bool(entry.get("orig_hidden", False))
                        ch.save(update_fields=["channel_group", "hidden_from_output"])
                    else:
                        ch.save(update_fields=["channel_group"])
                    restored += 1
                    logger.info("Stingray Scanner: restored '%s' (recovered)", entry.get("name"))
                ledger.pop(cid, None)
        except Exception:
            logger.exception("Stingray Scanner: acting on channel %s failed", cid)

    _save_json(path, ledger)

    # Phase 2: flaky rotation on tuners left free after dead-channel work.
    flaky_checked = buffered = unbuffered = 0
    try:
        flaky_checked, buffered, unbuffered = _flaky_phase(
            settings, data_dir, budget, now, logger, gate_enabled, st_degraded)
    except Exception:
        logger.exception("Stingray Scanner: flaky phase failed")

    return {"checked": len(jobs), "free": sum(slots.values()), "moved": moved,
            "restored": restored, "suspects": len(suspects), "dry_run": dry_run,
            "flaky_checked": flaky_checked, "buffered": buffered, "unbuffered": unbuffered,
            "degraded": st_degraded, "skipped": None}


# --------------------------------------------------------------------------- actions

def _status(settings, data_dir):
    ledger = _load_json(os.path.join(data_dir, CONFIRM_FILE), {})
    if not isinstance(ledger, dict):
        ledger = {}
    slots, _pa = _free_slots(settings)
    free = sum(slots.values())
    try:
        suspects = _current_suspects(settings)
    except Exception:
        suspects = {}
    graveyard = [e for e in ledger.values() if e.get("state") == "graveyard"]
    would = [e for e in ledger.values() if e.get("would_move")]
    fled = _load_json(os.path.join(data_dir, FLAKY_FILE), {})
    if not isinstance(fled, dict):
        fled = {}
    buffered = [e for e in fled.values() if e.get("state") == "buffered"]
    would_buffer = [e for e in fled.values() if e.get("would_buffer")]
    dry_run = _bool(settings, "dry_run", True)
    reserve = _reserve_now(settings, _local_hour())
    health = _load_json(os.path.join(data_dir, HEALTH_FILE), {})
    if not isinstance(health, dict):
        health = {}
    hstate = health.get("state", "ok")
    hmsg = ""
    if hstate == "internet":
        hmsg = "\u26a0\ufe0f Paused: this server's internet looks down \u2014 reaching no verdicts until it's back. "
    elif hstate == "provider":
        hmsg = "\u26a0\ufe0f Paused: the IPTV provider/subscription looks down (every stream failing) \u2014 not marking anything dead until it recovers. "
    elif hstate == "degraded":
        hmsg = "\u26a0\ufe0f Line degraded (recent speedtest) \u2014 still checking, but holding off on buffering channels. "
    st_on = bool(str(settings.get("speedtest_token", "") or "").strip())
    names = ", ".join(s["name"] for s in list(suspects.values())[:10])
    bnames = ", ".join(e.get("name", "?") for e in buffered[:8])
    msg = (hmsg
           + f"Free tuners now: {free} (reserving {reserve}). "
           f"Suspects from the checker: {len(suspects)}"
           + (f" ({names})" if suspects else "")
           + f". In Graveyard: {len(graveyard)}. Buffered (flaky): {len(buffered)}"
           + (f" ({bnames})" if buffered else "")
           + ". "
           + ("DRY RUN on \u2014 would move: %d, would buffer: %d." % (len(would), len(would_buffer))
              if dry_run else "Live (acting on confirmed dead/flaky).")
           + (" Speedtest link: on." if st_on else ""))
    return {"status": "ok", "message": msg, "free_tuners": free, "reserve": reserve,
            "suspects": len(suspects), "in_graveyard": len(graveyard),
            "would_move": len(would), "buffered": len(buffered), "would_buffer": len(would_buffer),
            "dry_run": dry_run, "tracked": len(ledger), "flaky_tracked": len(fled),
            "health": hstate, "health_since": health.get("since"), "speedtest_linked": st_on}


def _rescan(settings):
    try:
        suspects = _current_suspects(settings)
    except Exception as exc:
        return {"status": "error", "message": f"Could not read the checker's results: {exc}"}
    rows = [{"id": cid, "name": s["name"], "number": s["number"], "streams": len(s["urls"])}
            for cid, s in suspects.items()]
    rows.sort(key=lambda r: r["number"] if r["number"] is not None else 1e9)
    names = ", ".join(r["name"] for r in rows[:15])
    msg = (f"{len(rows)} channel(s) currently flagged dead by the deep checker"
           + (f": {names}" if rows else " \u2014 nothing to confirm.")) 
    return {"status": "ok", "message": msg, "suspects": rows}


def _restore_all(settings, data_dir, logger=LOGGER):
    from django.db import close_old_connections
    close_old_connections()
    path = os.path.join(data_dir, CONFIRM_FILE)
    ledger = _load_json(path, {})
    if not isinstance(ledger, dict):
        ledger = {}
    restored = []
    for cid, e in list(ledger.items()):
        if e.get("state") != "graveyard":
            continue
        try:
            ch, _urls = _urls_for(cid)
            if ch:
                ch.channel_group_id = e.get("orig_group")
                if hasattr(ch, "hidden_from_output"):
                    ch.hidden_from_output = bool(e.get("orig_hidden", False))
                    ch.save(update_fields=["channel_group", "hidden_from_output"])
                else:
                    ch.save(update_fields=["channel_group"])
                restored.append(e.get("name") or cid)
        except Exception:
            logger.exception("Stingray Scanner: restore of %s failed", cid)
        ledger.pop(cid, None)
    _save_json(path, ledger)

    # Also un-buffer every channel the flaky track switched to the delay-buffer profile.
    fpath = os.path.join(data_dir, FLAKY_FILE)
    fled = _load_json(fpath, {})
    if not isinstance(fled, dict):
        fled = {}
    unbuffered = []
    for cid, e in list(fled.items()):
        if e.get("state") != "buffered":
            continue
        try:
            from apps.channels.models import Channel
            ch = Channel.objects.filter(id=int(cid)).first()
            if ch:
                _clear_buffer_profile(ch, e.get("orig_profile"))
                unbuffered.append(e.get("name") or cid)
        except Exception:
            logger.exception("Stingray Scanner: un-buffer of %s failed", cid)
        e["state"] = "ok"
        e["flakes"] = 0
        e.pop("orig_profile", None)
    _save_json(fpath, fled)

    return {"status": "ok",
            "message": (f"Restored {len(restored)} channel(s) from the Graveyard"
                        f" and un-buffered {len(unbuffered)} flaky channel(s)."),
            "restored": restored, "unbuffered": unbuffered}


class Plugin:
    name = _META["name"]
    version = _META["version"]
    description = _META["description"]
    author = _META.get("author")
    help_url = _META.get("help_url")
    fields = FIELDS
    actions = _META["actions"]

    def run(self, action, params, context):
        settings = context.get("settings") or {}
        data_dir = context.get("data_dir") or _data_dir()
        logger = context.get("logger") or LOGGER
        try:
            if action == "status":
                return _status(settings, data_dir)
            if action == "rescan_suspects":
                return _rescan(settings)
            if action == "restore_all":
                return _restore_all(settings, data_dir, logger)
            if action == "confirm_now":
                r = _scan_tick(settings, data_dir, logger)
                return {"status": "ok",
                        "message": (f"Pass done on {r['free']} free tuner(s): dead-probed {r['checked']} "
                                    f"(moved {r['moved']}, restored {r['restored']}), "
                                    f"flaky-measured {r.get('flaky_checked', 0)} "
                                    f"(buffered {r.get('buffered', 0)}, un-buffered {r.get('unbuffered', 0)}). "
                                    f"{r['suspects']} dead suspect(s)."
                                    + (" (dry run)" if r["dry_run"] else "")),
                        "result": r}
        except Exception as exc:
            logger.exception("Stingray Scanner: %s failed", action)
            return {"status": "error", "message": f"{action} failed: {exc}"}
        return {"status": "error", "message": f"Unknown action: {action}"}

    # ---- background loop ----------------------------------------------------------------------

    def on_leader_acquired(self, context):
        """Run a confirmation pass every few seconds, in one process only."""
        logger = context.get("logger") or LOGGER

        def loop(stop_event):
            stop_event.wait(60)  # let the container settle after a restart
            while not stop_event.is_set():
                settings, enabled = _settings_from_db()
                if enabled:
                    try:
                        _scan_tick(settings, _data_dir(), logger)
                    except Exception:
                        logger.exception("Stingray Scanner: tick failed")
                    tick = _int(settings, "tick_seconds", 30, 5, 3600)
                else:
                    tick = 60
                stop_event.wait(tick)

        context["start_service"](loop, name="stingray-scanner")

    def on_leader_lost(self, context):
        pass
