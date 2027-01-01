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
import threading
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
REPORTS_FILE = "reports.json"          # viewer reports: sources that struggled while someone watched
STREAM_HEALTH_FILE = "stream_health.json"  # confirmed-bad sources, read by Stingray Line-up's sort
SENSOR_FILE = "sensor.json"            # viewer-watch heartbeat: when it last looked, how many channels

# A healthy stream's New-Client-Buffer runway swings between ~3.5 and 6 s (measured live); "starving"
# means almost none left, held for a while, or Dispatcharr's own buffering state.
STARVE_CUSHION = 1.0
_REPORT_LOCK = threading.Lock()
LAST_PASS_FILE = "last_pass.json"      # the background loop's latest pass, for Status
RUN_NOW_FILE = "run_now.flag"          # "Run pass" asks the background loop to start a pass now


class _reports_lock:
    """Lock the viewer-report ledger across threads AND processes (the background loop and Dispatcharr's web
    workers are different processes, so a thread lock alone let both check the same report at once)."""

    def __init__(self, data_dir):
        self.path = os.path.join(data_dir, "reports.lock")
        self.fh = None

    def __enter__(self):
        import fcntl
        _REPORT_LOCK.acquire()
        try:
            os.makedirs(os.path.dirname(self.path), exist_ok=True)
            self.fh = open(self.path, "a")
            fcntl.flock(self.fh, fcntl.LOCK_EX)
        except Exception:
            _REPORT_LOCK.release()
            raise
        return self

    def __exit__(self, *exc):
        import fcntl
        try:
            fcntl.flock(self.fh, fcntl.LOCK_UN)
            self.fh.close()
        finally:
            _REPORT_LOCK.release()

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


_STARTUP_STATES = ("initializing", "connecting", "waiting_for_clients")


def _sensor_step(prev, samples, now_ts, starve_seconds, starve_cushion=STARVE_CUSHION):
    """One poll of the live viewer data. Returns (new_state, events, systemic).

    samples: {channel_uuid: {"state", "stream_id", "cushion", "switch_time", "switch_reason"}} from
    Dispatcharr's live metadata. prev: what the last poll returned as new_state.
    Events are viewer reports {"uuid", "stream_id", "reason"}:
      - Dispatcharr switched source on its own (not a manual switch): the PREVIOUS source failed while
        being watched;
      - the current source has been starving (buffering state, or almost no cushion) for starve_seconds.
    systemic: every watched channel is starving at once -> it's the pipe, not the sources, so no events
    are raised and the starving clocks restart."""
    new, events, starving = {}, [], set()
    for uuid, s in samples.items():
        p = prev.get(uuid) or {}
        sid = s.get("stream_id")
        state = s.get("state")
        cushion = s.get("cushion")
        e = {"stream_id": sid, "switch_time": s.get("switch_time"), "starve_since": None, "reported": False}
        if (p and s.get("switch_time") and s.get("switch_time") != p.get("switch_time")
                and p.get("stream_id") and sid != p.get("stream_id")
                and (s.get("switch_reason") or "unknown") != "manual"):
            events.append({"uuid": uuid, "stream_id": p["stream_id"],
                           "reason": "failed while watched (%s)" % (s.get("switch_reason") or "unknown")})
        is_starving = state not in _STARTUP_STATES and (
            state == "buffering" or (cushion is not None and cushion <= starve_cushion))
        if is_starving:
            starving.add(uuid)
            same = bool(p) and p.get("stream_id") == sid
            since = p.get("starve_since") if same and p.get("starve_since") is not None else now_ts
            e["starve_since"] = since
            e["reported"] = bool(same and p.get("reported"))
            if not e["reported"] and now_ts - since >= starve_seconds:
                events.append({"uuid": uuid, "stream_id": sid, "reason": "starving while watched"})
                e["reported"] = True
        new[uuid] = e
    active = [u for u, s in samples.items() if s.get("state") in ("active", "buffering")]
    systemic = len(active) >= 2 and all(u in starving for u in active)
    if systemic:
        events = []
        for u in starving:
            new[u]["reported"] = False
            new[u]["starve_since"] = now_ts
    return new, events, systemic


def _note_report(reports, event, now_iso, name, channel_id):
    """Add one viewer report to the reports ledger (keyed by stream id). A source already confirmed bad
    just gets its report count bumped."""
    sid = str(event["stream_id"])
    e = dict(reports.get(sid) or {})
    e["reports"] = int(e.get("reports", 0)) + 1
    e["last_report"] = now_iso
    if e.get("state") != "bad":
        e["state"] = "reported"
        e.setdefault("first", now_iso)
        e.setdefault("confirms", 0)
        e["reason"] = event["reason"]
    if channel_id is not None:
        e["channel_id"] = channel_id
    if name:
        e["name"] = name
    reports[sid] = e
    return e


def _decide_report(entry, verdict, now, confirm_passes, dry_run):
    """Apply a back-end check of a reported source. verdict: True (bad: dead or stuttering, with the pipe
    ruled out), False (plays cleanly), None (couldn't tell: outage or nothing healthy to compare with).
    Returns (entry, action): none | demote (confirmed bad: move it to the end of its channel) |
    clear (a report that didn't reproduce) | restore (a bad source that recovered)."""
    e = dict(entry or {})
    e["last"] = now.isoformat()
    state = e.get("state", "reported")
    if verdict is None:
        return e, "none"
    if verdict is False:
        if state == "bad":
            e["state"] = "ok"
            return e, "restore"
        return e, "clear"
    e["confirms"] = int(e.get("confirms", 0)) + 1
    if state == "bad":
        return e, "none"
    if e["confirms"] >= confirm_passes:
        if dry_run:
            e["would_demote"] = True
            return e, "none"
        e["state"] = "bad"
        e["would_demote"] = False
        e["since"] = now.isoformat()
        return e, "demote"
    return e, "none"


def _demoted_order(ids, sid):
    """A channel's source ids with sid moved to the end (others keep their order)."""
    ids = list(ids)
    if sid not in ids or len(ids) < 2:
        return ids
    return [i for i in ids if i != sid] + [sid]


def _restored_order(ids, sid, orig_index):
    """Put a recovered source back at the position it had before it was demoted, leaving every other
    source where it is now (so another source's demotion isn't undone)."""
    ids = list(ids)
    if sid not in ids:
        return ids
    rest = [i for i in ids if i != sid]
    try:
        at = max(0, int(orig_index))
    except (TypeError, ValueError):
        at = 0
    rest.insert(min(at, len(rest)), sid)
    return rest


# --------------------------------------------------------------------------- outage cards (pure)
#
# Providers fill a source that has nothing to send with a placeholder: "Channel temporarily unavailable" over a still
# picture, with a silent audio track (measured 2027-01-01: -91 dB, 4-5 kbps audio, ~630 kbps video, against -30 dB,
# 131 kbps and ~4,800 kbps on a working source). It plays smoothly, so nothing that watches for stalls notices it.
# A card is: digital silence AND a picture that doesn't change, both across the stretch looked at. No picture
# needs recognising, so it works for any provider's card (and black or frozen screens with silence).

CARD_SILENCE_DB = -80.0     # digital silence; a real programme's quiet moments sit around -60 dB or louder
CARD_STILL = 2.0            # mean change (0-255) between keyframes at 32x18; real programmes measured 25+
CARD_FRAME = 32 * 18


def _card_analysis(max_volume, frames):
    """Judge a stretch of stream. max_volume: the loudest audio level in dB (None: no audio track). frames: keyframes
    as 32x18 grey byte strings, in order. Returns {"silent", "still", "motion", "frames", "card"}."""
    silent = max_volume is None or max_volume <= CARD_SILENCE_DB
    frames = [f for f in frames if len(f) == CARD_FRAME]
    motion = None
    if len(frames) >= 2:
        motion = max(sum(abs(a - b) for a, b in zip(x, y)) / CARD_FRAME for x, y in zip(frames, frames[1:]))
    still = motion is not None and motion < CARD_STILL
    return {"silent": silent, "still": still, "motion": motion, "frames": len(frames), "card": bool(silent and still)}


def _card_step(prev, verdicts, now_ts, need=2):
    """One round of live card checks. verdicts: {uuid: {"stream_id", "card"}} for channels just checked.
    Returns (state, hits): hits are [(uuid, stream_id)] whose current source has shown a card on `need` checks in a
    row. A new source starts the count again."""
    state = dict(prev)
    hits = []
    for uuid, v in verdicts.items():
        p = prev.get(uuid) or {}
        same = p.get("stream_id") == v.get("stream_id")
        count = (int(p.get("count", 0)) if same else 0) + 1 if v.get("card") else 0
        state[uuid] = {"stream_id": v.get("stream_id"), "count": count, "checked": now_ts,
                       "switches": p.get("switches", []) if isinstance(p.get("switches"), list) else []}
        if count >= need:
            hits.append((uuid, v.get("stream_id")))
    return state, hits


def _next_source(ids, current, skip=()):
    """The source to switch to: the next after `current` in the channel's order, passing over ones that showed a
    card lately, wrapping round. None when every other source is skipped or there is no other."""
    ids = [int(i) for i in ids]
    try:
        cur = int(current)
    except (TypeError, ValueError):
        cur = None
    skip = {int(i) for i in skip if str(i).lstrip("-").isdigit()}
    start = ids.index(cur) + 1 if cur in ids else 0
    for k in range(len(ids)):
        sid = ids[(start + k) % len(ids)]
        if sid != cur and sid not in skip:
            return sid
    return None


def _cycle_exhausted(switches, now_ts, sources, window=600, most=6):
    """Whether card switching should stop for a channel: it has already switched past every other source (or `most`
    times) in the last `window` seconds. Then every source shows the card: the provider has the channel down."""
    recent = [t for t in switches if now_ts - t <= window]
    return len(recent) >= max(1, min(most, sources - 1))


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


class _Yield(Exception):
    """A test stepped aside: someone started tuning, or the provider's streams filled up. No verdict."""


SURF_QUIET_SECONDS = 120     # after someone changes channel, no tests start for this long
_PROFILES = []               # [(profile, max_streams)] from the latest _free_slots, for the yield check


def _last_tune_change():
    """When the set of channels being watched last changed (someone tuned in, changed channel or stopped), from the
    viewer watch's heartbeat; 0 when unknown."""
    sensor = _load_json(os.path.join(_data_dir(), SENSOR_FILE), {})
    try:
        return float(sensor.get("last_change") or 0) if isinstance(sensor, dict) else 0.0
    except (TypeError, ValueError):
        return 0.0


def _surfing(now_ts, quiet=SURF_QUIET_SECONDS):
    """Whether someone is changing channels (or did within `quiet` seconds)."""
    return now_ts - _last_tune_change() < quiet


def _should_yield(started_ts):
    """Whether a running test must stop: someone changed channel since it started, or Dispatcharr's own streams fill
    the provider's limit (the test's connection isn't in Dispatcharr's count, so it would be one too many)."""
    if _last_tune_change() > started_ts:
        return True
    try:
        from apps.m3u import connection_pool
        from core.utils import RedisClient
        r = RedisClient.get_client()
        for prof, most in list(_PROFILES):
            if connection_pool.get_profile_connection_count(prof, r) >= most:
                return True
    except Exception:
        return False
    return False


def _wait_yielding(p, seconds, started_ts, step=1.5):
    """Wait for process p up to `seconds`, checking every `step` seconds whether to step aside (then it is killed and
    _Yield raised). Returns True if p ended on its own, False when the time ran out (p still running)."""
    end = time.monotonic() + seconds
    while True:
        left = end - time.monotonic()
        if left <= 0:
            return False
        try:
            p.wait(timeout=min(step, left))
            return True
        except subprocess.TimeoutExpired:
            pass
        if _should_yield(started_ts):
            try:
                p.kill()
                p.wait(timeout=5)
            except Exception:
                pass
            raise _Yield()


def _free_slots(settings):
    """Return ({profile_id: free_tuners}, {account_id: profile_id}) from Dispatcharr's own live
    connection counts, after subtracting the reserve for the current hour."""
    reserve = _reserve_now(settings, _local_hour())
    slots, prof_by_account, profiles = {}, {}, []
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
        profiles.append((prof, prof.max_streams))
    _PROFILES[:] = profiles
    # Someone is changing channels: every tuner may be wanted in the next moment, so no test starts now
    if _surfing(time.time()):
        slots = {k: 0 for k in slots}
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
    """True if ffmpeg decodes at least one frame from url within timeout seconds. Steps aside (_Yield) if someone
    starts tuning meanwhile."""
    started = time.time()
    try:
        p = subprocess.Popen(
            [FFMPEG, "-hide_banner", "-loglevel", "error",
             "-rw_timeout", str(int(timeout * 1_000_000)),
             "-i", url, "-frames:v", "1", "-f", "null", "-"],
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except Exception:
        return False
    if not _wait_yielding(p, timeout + 5, started):
        p.kill()
        p.wait(timeout=5)
        return False
    return p.returncode == 0


def _probe_channel(urls, timeout):
    """One channel = one tuner: probe its streams one at a time, stop at the first that works."""
    for u in urls[:6]:
        if _probe(u, timeout):
            return True
    return False


MEASURE_WARMUP = 3.0     # seconds: a live source bursts its backlog (19 s of HLN arrived in 0.5 s) before settling
FROZEN_SHARE = 0.8       # a picture frozen this share of the time is a placeholder/stalled, i.e. not working


def _judge_measure(samples, stderr_text, ended_early, ratio_percent, warmup=MEASURE_WARMUP):
    """Judge a timed watch of one source. Pure, so it can be tested on recorded ffmpeg output.

    samples: [(wall_seconds_since_start, media_seconds_received)] from ffmpeg's -progress, timestamped as they
    arrived. stderr_text: ffmpeg's log, scanned for freezedetect lines. ended_early: the process finished on its
    own before the watch was up (a live source never does: a clip, or a dropped connection).
    Returns (alive, flaky, frozen):
      - dead (False, False, False): nothing received, or it ended on its own;
      - frozen (False, False, True): the picture didn't change for most of the watch (what the deep checker
        calls "Frozen Video");
      - flaky (True, True, False): after the opening burst, video arrived sustainedly slower than
        ratio_percent of real time;
      - fine (True, False, False).
    ffmpeg's own speed= is a running average from the start, so the opening burst inflates it for the whole
    run: the rate here is measured after the burst instead."""
    got = [(t, m) for t, m in samples if m > 0]
    if not got or ended_early:
        return False, False, False
    media = got[-1][1]
    frozen_total, open_at = 0.0, None
    for line in (stderr_text or "").splitlines():
        if "freezedetect.freeze_start:" in line:
            try:
                open_at = float(line.rsplit(":", 1)[1])
            except ValueError:
                pass
        elif "freezedetect.freeze_end:" in line and open_at is not None:
            try:
                frozen_total += max(0.0, float(line.rsplit(":", 1)[1]) - open_at)
            except ValueError:
                pass
            open_at = None
    if open_at is not None:
        frozen_total += max(0.0, media - open_at)
    if media > 0 and frozen_total >= FROZEN_SHARE * media:
        return False, False, True
    after = [(t, m) for t, m in got if t >= warmup]
    if len(after) < 2 or after[-1][0] - after[0][0] < 5:
        return True, False, False  # too short to judge the rate
    rate = (after[-1][1] - after[0][1]) / (after[-1][0] - after[0][0])
    return True, rate < ratio_percent / 100.0, False


def _measure(url, seconds, ratio_percent):
    """Watch url for `seconds` of real time and judge it (see _judge_measure). Returns (alive, flaky); a frozen
    picture counts as not alive. Decodes the picture (for freezedetect) but encodes nothing."""
    import tempfile
    cmd = [FFMPEG, "-hide_banner", "-loglevel", "info", "-nostats", "-rw_timeout", "15000000", "-i", url,
           "-vf", "freezedetect=n=-60dB:d=2", "-f", "null", "-", "-progress", "pipe:1"]
    samples = []
    try:
        with tempfile.TemporaryFile(mode="w+") as err:
            p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=err, text=True)
            t0 = time.monotonic()

            def read():
                for line in p.stdout:
                    if line.startswith("out_time_us="):
                        try:
                            samples.append((time.monotonic() - t0, int(line.split("=", 1)[1]) / 1e6))
                        except ValueError:
                            pass

            reader = threading.Thread(target=read, daemon=True)
            reader.start()
            ended_early = _wait_yielding(p, seconds, time.time())
            if not ended_early:
                p.terminate()
                try:
                    p.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    p.kill()
                    p.wait(timeout=5)
            reader.join(timeout=5)
            err.seek(0)
            alive, flaky, frozen = _judge_measure(list(samples), err.read(), ended_early, ratio_percent)
    except _Yield:
        raise
    except Exception:
        LOGGER.debug("Stingray Scanner: measuring a source failed", exc_info=True)
        return False, False
    if frozen:
        LOGGER.info("Stingray Scanner: a source showed a frozen picture (counted as not working)")
    return alive, flaky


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
    seconds = _int(settings, "flaky_probe_seconds", 45, 15, 300)
    ratio = _int(settings, "flaky_ratio_percent", 70, 10, 100)
    passes = _int(settings, "flaky_confirm_passes", 3, 1, 50)
    max_number = _int(settings, "max_number", 2000, 1, 1000000)
    profile_name = str(settings.get("buffer_profile", "reservoarr-aac") or "reservoarr-aac")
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
                settings, data_dir, seconds, ratio, {cid})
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


# --------------------------------------------------------------------------- viewer reports (live sensor)

def _live_samples():
    """{channel_uuid: sample} for every channel Dispatcharr is playing right now, from the live metadata
    it publishes to Redis about once a second. Read-only, zero cost: no tuner, no extra connection."""
    from core.utils import RedisClient
    r = RedisClient.get_client()

    def d(v):
        return v.decode() if isinstance(v, bytes) else v

    out = {}
    for k in r.scan_iter("live:channel:*:metadata", count=500):
        parts = d(k).split(":")
        if len(parts) < 4:
            continue
        h = {d(a): d(b) for a, b in r.hgetall(k).items()}

        def num(field):
            v = h.get(field)
            try:
                return float(v) if v not in (None, "") else None
            except ValueError:
                return None

        out[parts[2]] = {"state": h.get("state"), "stream_id": h.get("stream_id"), "cushion": num("cushion_remaining"),
                         "switch_time": h.get("stream_switch_time"), "switch_reason": h.get("stream_switch_reason")}
    return out


def _record_events(events, data_dir, logger):
    """Store viewer reports, naming the channel and source so the admin can read them."""
    from apps.channels.models import Channel, Stream
    by_uuid = {str(c["uuid"]): c for c in Channel.objects.filter(uuid__in=[e["uuid"] for e in events])
               .values("id", "uuid", "name")}
    sids = [int(e["stream_id"]) for e in events if str(e.get("stream_id") or "").isdigit()]
    snames = dict(Stream.objects.filter(id__in=sids).values_list("id", "name"))
    path = os.path.join(data_dir, REPORTS_FILE)
    now_iso = _now().isoformat()
    with _reports_lock(data_dir):
        reports = _load_json(path, {})
        if not isinstance(reports, dict):
            reports = {}
        for ev in events:
            if not str(ev.get("stream_id") or "").isdigit():
                continue
            ch = by_uuid.get(str(ev["uuid"])) or {}
            name = "%s \u2014 %s" % (ch.get("name") or "?", snames.get(int(ev["stream_id"])) or "source %s" % ev["stream_id"])
            _note_report(reports, ev, now_iso, name, ch.get("id"))
            logger.info("Stingray Scanner: viewer report on %s: %s", name, ev["reason"])
        _save_json(path, reports)


_RAW_REDIS = []


def _redis():
    """A Redis connection like Dispatcharr's own, but returning bytes: its shared client decodes replies as text,
    which breaks on the video in the buffer."""
    if not _RAW_REDIS:
        import redis
        from core.utils import RedisClient
        kwargs = dict(RedisClient.get_client().connection_pool.connection_kwargs)
        kwargs["decode_responses"] = False
        _RAW_REDIS.append(redis.Redis(connection_pool=redis.ConnectionPool(connection_class=RedisClient.get_client().connection_pool.connection_class, **kwargs)))
    return _RAW_REDIS[0]


def _buffer_tail(uuid, chunks=15):
    """The last few chunks (about 10-20 s) of a playing channel from Dispatcharr's own buffer: no tuner, no extra
    connection to the provider."""
    r = _redis()
    key = "live:channel:%s:input:buffer" % uuid
    try:
        idx = int(r.get(key + ":index") or 0)
    except (TypeError, ValueError):
        return b""
    return b"".join((r.get("%s:chunk:%d" % (key, i)) or b"") for i in range(max(1, idx - chunks + 1), idx + 1))


def _analyse_ts(data, timeout=25):
    """Audio level and keyframes of a stretch of MPEG-TS, in one ffmpeg run that decodes keyframes only."""
    import re
    if not data:
        return None
    cmd = [FFMPEG, "-hide_banner", "-nostats", "-loglevel", "info", "-f", "mpegts", "-skip_frame", "nokey",
           "-i", "pipe:0",
           "-map", "0:v:0", "-fps_mode", "passthrough", "-vf", "scale=32:18,format=gray", "-f", "rawvideo", "pipe:1",
           "-map", "0:a:0?", "-af", "volumedetect", "-f", "null", "-"]
    try:
        p = subprocess.run(cmd, input=data, capture_output=True, timeout=timeout)
    except (subprocess.TimeoutExpired, OSError):
        return None
    err = p.stderr.decode("utf-8", "replace")
    m = re.search(r"max_volume:\s*(-?[\d.]+|-inf) dB", err)
    vol = None
    if m:
        vol = -200.0 if m.group(1) == "-inf" else float(m.group(1))
    elif "Audio:" in err:
        vol = -200.0  # an audio track that never produced a level: treat as silence
    raw = p.stdout or b""
    frames = [raw[i:i + CARD_FRAME] for i in range(0, len(raw) - CARD_FRAME + 1, CARD_FRAME)]
    return _card_analysis(vol, frames)


def _card_probe(url, seconds=20, timeout=60):
    """Back-end: record a short stretch of a source on a free tuner and judge it. True = card, False = real
    programme, None = couldn't read it."""
    import tempfile
    started = time.time()
    with tempfile.TemporaryFile() as out:
        try:
            p = subprocess.Popen([FFMPEG, "-hide_banner", "-loglevel", "error", "-rw_timeout", str(int(timeout * 1e6)),
                                  "-i", url, "-t", str(seconds), "-map", "0:v:0", "-map", "0:a:0?", "-c", "copy",
                                  "-f", "mpegts", "pipe:1"], stdout=out, stderr=subprocess.DEVNULL)
        except OSError:
            return None
        if not _wait_yielding(p, seconds + timeout, started):
            p.kill()
            p.wait(timeout=5)
            return None
        out.seek(0)
        data = out.read()
    a = _analyse_ts(data)
    if not a or a["frames"] < 2:
        return None
    return a["card"]


def _switch_channel(uuid, to_stream_id):
    """Switch a playing channel to another of its sources, the way Dispatcharr's own "next stream" does."""
    from apps.proxy.live_proxy.url_utils import get_stream_info_for_switch
    from apps.proxy.live_proxy.services.channel_service import ChannelService
    info = get_stream_info_for_switch(uuid, to_stream_id)
    if "error" in info:
        return False, info["error"]
    result = ChannelService.change_stream_url(uuid, info["url"], info["user_agent"], to_stream_id,
                                              info.get("m3u_profile_id"), stream_name=info.get("stream_name"))
    if result.get("status") == "error" or result.get("success") is False:
        return False, result.get("message") or result.get("error") or "switch failed"
    return True, None


CARD_FILE = "cards.json"


def _card_round(state, samples, settings, logger, now_ts):
    """Look at every channel being watched for an outage card (at most every card_check_seconds each) and switch a
    confirmed one to its next source. Returns the new state."""
    from apps.channels.models import Channel
    every = _int(settings, "card_check_seconds", 20, 10, 600)
    due = {u: s for u, s in samples.items() if s.get("state") == "active" and s.get("stream_id")
           and now_ts - float((state.get(u) or {}).get("checked") or 0) >= every}
    if not due:
        return state
    verdicts = {}
    for uuid, s in due.items():
        a = _analyse_ts(_buffer_tail(uuid))
        if a and a["frames"] >= 2:
            verdicts[uuid] = {"stream_id": s["stream_id"], "card": a["card"], "motion": a["motion"]}
    if not verdicts:
        return state
    # Every watched channel on a card at once: the provider is down (or the account lapsed), not the sources
    active = [u for u, s in samples.items() if s.get("state") == "active"]
    if len(active) >= 2 and all(verdicts.get(u, {}).get("card") for u in active):
        logger.info("Stingray Scanner: every watched channel shows an outage card \u2014 provider outage, not switching")
        for u in verdicts:
            verdicts[u]["card"] = False
    state, hits = _card_step(state, verdicts, now_ts)
    for uuid, sid in hits:
        ch = Channel.objects.filter(uuid=uuid).first()
        if not ch:
            continue
        ids = list(ch.streams.all().order_by("channelstream__order").values_list("id", flat=True))
        e = state[uuid]
        e["cards"] = sorted(set(int(x) for x in e.get("cards", []) if str(x).isdigit()) | {int(sid)})
        e["cards_at"] = now_ts
        _record_events([{"uuid": uuid, "stream_id": sid, "reason": "outage card while watched"}], _data_dir(), logger)
        if _cycle_exhausted(e["switches"], now_ts, len(ids)):
            if not e.get("gave_up"):
                logger.info("Stingray Scanner: %s shows an outage card on every source \u2014 the provider has it down; "
                            "leaving it", ch.name)
            e["gave_up"] = True
            continue
        if not _bool(settings, "card_switch", True):
            logger.info("Stingray Scanner: outage card on %s (source %s) \u2014 switching is off", ch.name, sid)
            continue
        to = _next_source(ids, sid, e["cards"])
        if to is None:
            logger.info("Stingray Scanner: outage card on %s \u2014 no other source left to try", ch.name)
            e["gave_up"] = True
            continue
        ok, why = _switch_channel(uuid, to)
        if ok:
            e["switches"] = [t for t in e["switches"] if now_ts - t <= 600] + [now_ts]
            e["count"] = 0
            logger.info("Stingray Scanner: outage card on %s (source %s) \u2014 switched to source %s", ch.name, sid, to)
        else:
            logger.warning("Stingray Scanner: outage card on %s \u2014 couldn't switch: %s", ch.name, why)
    # Forget channels nobody watches, and cards older than an hour
    for uuid in list(state):
        if uuid not in samples:
            state.pop(uuid, None)
        elif now_ts - float(state[uuid].get("cards_at") or now_ts) > 3600:
            state[uuid]["cards"] = []
            state[uuid]["gave_up"] = False
            state[uuid].pop("cards_at", None)
    return state


def _sensor_loop(stop_event, logger):
    """Watch live playback every few seconds and turn sources that struggle in front of a viewer into
    reports for the back-end check. Runs beside the scan loop, stops with it."""
    from django.db import close_old_connections
    prev = {}
    cards = {}
    last_shape, last_change = None, 0.0
    stop_event.wait(20)
    while not stop_event.is_set():
        try:
            close_old_connections()
            settings, enabled = _settings_from_db()
            if enabled and _bool(settings, "viewer_enabled", True):
                samples = _live_samples()
                shape = sorted(samples)
                if shape != last_shape:
                    last_shape, last_change = shape, time.time()
                prev, events, systemic = _sensor_step(
                    prev, samples, time.time(), _int(settings, "viewer_starve_seconds", 20, 5, 600))
                _save_json(os.path.join(_data_dir(), SENSOR_FILE),
                           {"last": _now().isoformat(), "watching": len(samples), "systemic": systemic,
                            "last_change": last_change,
                            "starving": sum(1 for e in prev.values() if e.get("starve_since") is not None)})
                if systemic:
                    logger.info("Stingray Scanner: every watched channel is starving at once \u2014 "
                                "treating it as the connection, not the sources")
                if events and _bool(settings, "health_gate_enabled", True) and not _wan_ok():
                    logger.info("Stingray Scanner: %d viewer report(s) dropped \u2014 server internet is down", len(events))
                    events = []
                if events:
                    _record_events(events, _data_dir(), logger)
                if _bool(settings, "card_enabled", True) and samples:
                    if _bool(settings, "health_gate_enabled", True) and not _wan_ok():
                        cards = {}
                    else:
                        cards = _card_round(cards, samples, settings, logger, time.time())
                    _save_json(os.path.join(_data_dir(), CARD_FILE),
                               {"last": _now().isoformat(),
                                "channels": {u: {k: v for k, v in e.items() if k != "checked"} for u, e in cards.items()}})
            else:
                prev = {}
                cards = {}
        except Exception:
            logger.exception("Stingray Scanner: viewer sensor poll failed")
        stop_event.wait(2)


def _stream_verdict(settings, data_dir, url, seconds, ratio, timeout, gate_enabled, st_degraded, exclude_ids):
    """Re-test one reported source on a free tuner. True = bad (dead or stuttering, with the pipe ruled
    out), False = plays cleanly, None = can't tell (provider/internet trouble or nothing to compare)."""
    alive, flaky = _measure(url, seconds, ratio)
    if alive and not flaky:
        return False
    if not gate_enabled:
        return True
    if not alive:
        # Dead on its own, or is everything dead? Only blame the source if a healthy channel plays.
        return True if _canary_alive(settings, data_dir, exclude_ids, timeout) else None
    if st_degraded:
        return None  # a bad recent speedtest: a slow line fakes stutter
    return True if _reference_clean(settings, data_dir, seconds, ratio, exclude_ids) is True else None


def _channel_order(channel_id):
    from apps.channels.models import ChannelStream
    rows = list(ChannelStream.objects.filter(channel_id=channel_id).order_by("order", "id"))
    return rows, [r.stream_id for r in rows]


def _save_order(rows, new_ids):
    from django.db import transaction
    position = {sid: i for i, sid in enumerate(new_ids)}
    with transaction.atomic():
        for r in rows:
            if r.order != position[r.stream_id]:
                r.order = position[r.stream_id]
                r.save(update_fields=["order"])


def _write_stream_health(data_dir, reports):
    """Publish the confirmed-bad sources for Stingray Line-up, whose quality sort keeps them last."""
    bad = {sid: {"channel_id": e.get("channel_id"), "name": e.get("name"), "since": e.get("since"),
                 "reason": e.get("reason")}
           for sid, e in reports.items() if e.get("state") == "bad"}
    _save_json(os.path.join(data_dir, STREAM_HEALTH_FILE), {"updated": _now().isoformat(), "bad": bad})


def _report_phase(settings, data_dir, budget, prof_by_account, now, logger, gate_enabled, st_degraded):
    """Back-end check of viewer-reported sources on free tuners, ahead of the blind flaky rotation.
    Returns (checked, demoted, cleared, restored)."""
    if not _bool(settings, "viewer_enabled", True):
        return 0, 0, 0, 0
    passes = _int(settings, "report_confirm_passes", 2, 1, 20)
    interval = _int(settings, "report_interval_minutes", 15, 1, 1440) * 60
    bad_recheck = _int(settings, "bad_recheck_hours", 6, 1, 24 * 30) * 3600
    seconds = _int(settings, "flaky_probe_seconds", 45, 15, 300)
    ratio = _int(settings, "flaky_ratio_percent", 70, 10, 100)
    timeout = _int(settings, "probe_timeout", 60, 2, 600)
    per_tick = _int(settings, "report_per_tick", 1, 0, 10)
    dry_run = _bool(settings, "dry_run", True)
    demote_on = _bool(settings, "demote_enabled", True)

    path = os.path.join(data_dir, REPORTS_FILE)

    def due(e):
        if not e.get("last"):
            return True
        try:
            age = (now - datetime.datetime.fromisoformat(e["last"])).total_seconds()
        except (TypeError, ValueError):
            return True
        return age >= (bad_recheck if e.get("state") == "bad" else interval)

    from apps.channels.models import Channel, Stream
    checked = demoted = cleared = restored = 0
    results, claimed = {}, []
    # Pick and CLAIM under the lock: stamping "last" before measuring means no other pass (or process) can
    # check the same report until its interval is up, so confirmations really are spaced out in time.
    with _reports_lock(data_dir):
        reports = _load_json(path, {})
        if not isinstance(reports, dict) or not reports:
            return 0, 0, 0, 0
        todo = [sid for sid, e in reports.items() if e.get("state") in ("reported", "bad") and due(e)]
        todo.sort(key=lambda s: (reports[s].get("state") == "bad", reports[s].get("last") or ""))  # fresh first
        for sid in todo:
            if len(claimed) >= per_tick:
                break
            stream = Stream.objects.filter(id=int(sid)).first() if str(sid).isdigit() else None
            if not stream or not getattr(stream, "url", None):
                results[sid] = (None, "drop")
                continue
            pid = prof_by_account.get(getattr(stream, "m3u_account_id", None))
            if pid is None or budget.get(pid, 0) <= 0:
                pid = next((p for p, b in budget.items() if b > 0), None)
            if pid is None:
                break  # no free tuner left this tick
            budget[pid] -= 1
            reports[sid]["last"] = now.isoformat()
            claimed.append((sid, stream.url, reports[sid].get("channel_id"), reports[sid].get("reason") or ""))
        if claimed:
            _save_json(path, reports)

    for sid, url, cid, reason in claimed:
        checked += 1
        if reason.startswith("outage card"):
            # A card plays smoothly, so the stutter test would pass it: look for the card itself. If no healthy
            # channel plays either, it's an outage, so no verdict.
            verdict = _card_probe(url, timeout=timeout)
            if verdict is True and gate_enabled and not _canary_alive(settings, data_dir, {cid} if cid else set(), timeout):
                verdict = None
        else:
            verdict = _stream_verdict(settings, data_dir, url, seconds, ratio, timeout,
                                      gate_enabled, st_degraded, {cid} if cid else set())
        results[sid] = (verdict, None)

    with _reports_lock(data_dir):  # re-read: the sensor may have added reports while we measured
        reports = _load_json(path, {})
        if not isinstance(reports, dict):
            reports = {}
        # A report we could never verify (always an outage, or no tuner) expires after 3 days.
        for sid in [s for s, e in reports.items() if e.get("state") == "reported" and e.get("first")]:
            try:
                if (now - datetime.datetime.fromisoformat(reports[sid]["first"])).total_seconds() > 3 * 86400:
                    reports.pop(sid, None)
            except (TypeError, ValueError):
                reports.pop(sid, None)
        for sid, (verdict, special) in results.items():
            if special == "drop":
                reports.pop(sid, None)
                continue
            if sid not in reports:
                continue
            entry, action = _decide_report(reports[sid], verdict, now, passes, dry_run)
            reports[sid] = entry
            cid = entry.get("channel_id")
            try:
                if action == "clear":
                    reports.pop(sid, None)
                    cleared += 1
                    logger.info("Stingray Scanner: report on %s didn't reproduce \u2014 cleared", entry.get("name"))
                elif action == "demote":
                    logger.info("Stingray Scanner: confirmed bad source %s (%s)", entry.get("name"), entry.get("reason"))
                    if demote_on and cid and Channel.objects.filter(id=cid).exists():
                        rows, ids = _channel_order(cid)
                        if int(sid) in ids and len(ids) >= 2:
                            entry["orig_index"] = ids.index(int(sid))
                            _save_order(rows, _demoted_order(ids, int(sid)))
                            entry["demoted"] = True
                            demoted += 1
                        else:
                            entry["note"] = "only source on its channel \u2014 nothing to move it behind"
                elif action == "restore":
                    if entry.get("demoted") and cid:
                        rows, ids = _channel_order(cid)
                        _save_order(rows, _restored_order(ids, int(sid), entry.get("orig_index", 0)))
                    reports.pop(sid, None)
                    restored += 1
                    logger.info("Stingray Scanner: source %s recovered \u2014 put back", entry.get("name"))
            except Exception:
                logger.exception("Stingray Scanner: acting on reported source %s failed", sid)
        _save_json(path, reports)
        _write_stream_health(data_dir, reports)
    return checked, demoted, cleared, restored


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
    """One pass (see _scan_pass), ending early and without verdicts when a test has to step aside."""
    try:
        return _scan_pass(settings, data_dir, logger)
    except _Yield:
        logger.info("Stingray Scanner: someone is changing channels \u2014 stopped testing so every tuner is theirs")
        return {"checked": 0, "free": 0, "moved": 0, "restored": 0, "suspects": 0, "yielded": True}


def _scan_pass(settings, data_dir, logger=LOGGER):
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
    # Phase 2: sources viewers reported struggling, checked on the back end (stronger evidence than a
    # blind rotation, so it goes first).
    rep = (0, 0, 0, 0)
    try:
        rep = _report_phase(settings, data_dir, budget, prof_by_account, now, logger, gate_enabled, st_degraded)
    except Exception:
        logger.exception("Stingray Scanner: viewer-report phase failed")

    # Phase 3: flaky rotation on whatever tuners are still free.
    flaky_checked = buffered = unbuffered = 0
    try:
        flaky_checked, buffered, unbuffered = _flaky_phase(
            settings, data_dir, budget, now, logger, gate_enabled, st_degraded)
    except Exception:
        logger.exception("Stingray Scanner: flaky phase failed")

    return {"checked": len(jobs), "free": sum(slots.values()), "moved": moved,
            "restored": restored, "suspects": len(suspects), "dry_run": dry_run,
            "flaky_checked": flaky_checked, "buffered": buffered, "unbuffered": unbuffered,
            "reports_checked": rep[0], "demoted": rep[1], "reports_cleared": rep[2],
            "sources_restored": rep[3], "degraded": st_degraded, "skipped": None}


# --------------------------------------------------------------------------- actions

def _pass_summary(r):
    """One line describing a scan pass's result dict."""
    return (f"{r.get('free', 0)} free tuner(s): dead-probed {r.get('checked', 0)} "
            f"(moved {r.get('moved', 0)}, restored {r.get('restored', 0)}), "
            f"viewer reports checked {r.get('reports_checked', 0)} "
            f"(moved back {r.get('demoted', 0)}, cleared {r.get('reports_cleared', 0)}, "
            f"recovered {r.get('sources_restored', 0)}), "
            f"flaky-measured {r.get('flaky_checked', 0)} "
            f"(buffered {r.get('buffered', 0)}, un-buffered {r.get('unbuffered', 0)})."
            + (f" Skipped: {r['skipped']} looked down." if r.get("skipped") else "")
            + (" Stepped aside: someone was changing channels." if r.get("yielded") else "")
            + (" (dry run)" if r.get("dry_run") else ""))


def _loop_alive(data_dir):
    """The background loop (with its viewer watch) has looked within the last two minutes."""
    try:
        last = _load_json(os.path.join(data_dir, SENSOR_FILE), {}).get("last")
        return (_now() - datetime.datetime.fromisoformat(last)).total_seconds() < 120
    except (AttributeError, TypeError, ValueError):
        return False


def _queue_pass(settings, data_dir, logger):
    """Run pass: hand it to the background loop (one process does all scanning, so passes can't overlap and a
    long pass doesn't hang the button). Falls back to running here only if the loop isn't running."""
    if _loop_alive(data_dir):
        with open(os.path.join(data_dir, RUN_NOW_FILE), "w") as fh:
            fh.write(_now().isoformat())
        return {"status": "ok", "message": ("Queued: the background scanner starts a pass within a few seconds. "
                                            "It can take a few minutes on free tuners — press Status to see the result.")}
    r = _scan_tick(settings, data_dir, logger)
    return {"status": "ok", "message": "The background scanner isn't running, so the pass ran here: " + _pass_summary(r),
            "result": r}


def _speedtest_line(settings):
    """One sentence on the last speedtest, for Status."""
    latest = _speedtest_latest(settings)
    data = (latest or {}).get("data") if isinstance((latest or {}).get("data"), dict) else latest
    if not isinstance(data, dict):
        return " Speedtest link: set, but the last result couldn't be read."
    try:
        dl = float(data.get("download") or 0)
        mbps = dl / 125000.0 if dl > 10000 else dl
    except (TypeError, ValueError):
        mbps = 0
    ping = data.get("ping")
    when = str(data.get("created_at") or "?")[11:16]
    bad = _speedtest_degraded(latest, _now(), 90, 10, 250)
    return (f" Last speedtest {when} UTC: {mbps:.0f} Mbps down"
            + (f", {float(ping):.0f} ms" if ping is not None else "")
            + (" — degraded." if bad else "."))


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
    reports = _load_json(os.path.join(data_dir, REPORTS_FILE), {})
    if not isinstance(reports, dict):
        reports = {}
    pending = [e for e in reports.values() if e.get("state") == "reported"]
    bad = [e for e in reports.values() if e.get("state") == "bad"]
    would_demote = [e for e in pending if e.get("would_demote")]
    rmsg = ""
    sensor = _load_json(os.path.join(data_dir, SENSOR_FILE), {})
    if not isinstance(sensor, dict):
        sensor = {}
    sensor_age = None
    try:
        sensor_age = int((_now() - datetime.datetime.fromisoformat(sensor["last"])).total_seconds())
    except (KeyError, TypeError, ValueError):
        pass
    if _bool(settings, "viewer_enabled", True):
        rmsg = ((f" Viewer watch: {sensor.get('watching', 0)} channel(s) playing, last look {sensor_age}s ago."
                 if sensor_age is not None and sensor_age < 120
                 else " Viewer watch: NOT RUNNING (no recent look) — check the plugin is enabled and Dispatcharr was restarted.")
                + f" Viewer reports: {len(pending)} waiting for a back-end check"
                + (" (" + "; ".join(e.get("name", "?") for e in pending[:5]) + ")" if pending else "")
                + f", {len(bad)} source(s) confirmed bad"
                + (" (" + "; ".join(e.get("name", "?") for e in bad[:5]) + ")" if bad else "")
                + (f", would move {len(would_demote)} to the back" if dry_run and would_demote else "")
                + ".")
        if _bool(settings, "card_enabled", True):
            cardinfo = _load_json(os.path.join(data_dir, CARD_FILE), {})
            chans = (cardinfo.get("channels") if isinstance(cardinfo, dict) else None) or {}
            on_card = sum(1 for e in chans.values() if int(e.get("count", 0) or 0) > 0)
            switched = sum(len(e.get("switches") or []) for e in chans.values())
            gave_up = sum(1 for e in chans.values() if e.get("gave_up"))
            rmsg += (f" Outage-card check: {len(chans)} watched channel(s) looked at"
                     + (f", {on_card} showing a card now" if on_card else "")
                     + (f", {switched} switch(es) away from a card in the last 10 min" if switched else "")
                     + (f", {gave_up} down at the provider (card on every source)" if gave_up else "")
                     + ("" if _bool(settings, "card_switch", True) else " (switching off: reports only)")
                     + ".")
    names = ", ".join(s["name"] for s in list(suspects.values())[:10])
    bnames = ", ".join(e.get("name", "?") for e in buffered[:8])
    lp = _load_json(os.path.join(data_dir, LAST_PASS_FILE), {})
    lp_line = ""
    if isinstance(lp, dict) and isinstance(lp.get("result"), dict):
        lp_line = f" Last pass {str(lp.get('at', '?'))[11:19]} UTC on " + _pass_summary(lp["result"])
    msg = (hmsg
           + f"Free tuners now: {free} (reserving {reserve}). "
           f"Suspects from the checker: {len(suspects)}"
           + (f" ({names})" if suspects else "")
           + f". In Graveyard: {len(graveyard)}. Buffered (flaky): {len(buffered)}"
           + (f" ({bnames})" if buffered else "")
           + ". "
           + ("DRY RUN on \u2014 would move: %d, would buffer: %d." % (len(would), len(would_buffer))
              if dry_run else "Live (acting on confirmed dead/flaky).")
           + rmsg
           + lp_line
           + (_speedtest_line(settings) if st_on else ""))
    return {"status": "ok", "message": msg, "free_tuners": free, "reserve": reserve,
            "suspects": len(suspects), "in_graveyard": len(graveyard),
            "would_move": len(would), "buffered": len(buffered), "would_buffer": len(would_buffer),
            "dry_run": dry_run, "tracked": len(ledger), "flaky_tracked": len(fled),
            "health": hstate, "health_since": health.get("since"), "speedtest_linked": st_on,
            "reports_pending": len(pending), "sources_bad": len(bad), "would_demote": len(would_demote),
            "sensor_age_s": sensor_age, "sensor_watching": sensor.get("watching")}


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

    # And put every source moved to the back of its channel where it was, and forget all viewer reports.
    put_back = []
    rpath = os.path.join(data_dir, REPORTS_FILE)
    with _reports_lock(data_dir):
        reports = _load_json(rpath, {})
        if not isinstance(reports, dict):
            reports = {}
        for sid, e in reports.items():
            if e.get("demoted") and e.get("channel_id") and str(sid).isdigit():
                try:
                    rows, ids = _channel_order(e["channel_id"])
                    _save_order(rows, _restored_order(ids, int(sid), e.get("orig_index", 0)))
                    put_back.append(e.get("name") or sid)
                except Exception:
                    logger.exception("Stingray Scanner: putting back source %s failed", sid)
        _save_json(rpath, {})
        _write_stream_health(data_dir, {})

    return {"status": "ok",
            "message": (f"Restored {len(restored)} channel(s) from the Graveyard,"
                        f" un-buffered {len(unbuffered)} flaky channel(s)"
                        f" and put back {len(put_back)} demoted source(s)."),
            "restored": restored, "unbuffered": unbuffered, "sources_put_back": put_back}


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
                return _queue_pass(settings, data_dir, logger)
        except Exception as exc:
            logger.exception("Stingray Scanner: %s failed", action)
            return {"status": "error", "message": f"{action} failed: {exc}"}
        return {"status": "error", "message": f"Unknown action: {action}"}

    # ---- background loop ----------------------------------------------------------------------

    def on_leader_acquired(self, context):
        """Run a confirmation pass every few seconds, in one process only."""
        logger = context.get("logger") or LOGGER

        def loop(stop_event):
            # The live viewer sensor runs beside the scan loop and stops with it (one service per plugin).
            threading.Thread(target=_sensor_loop, args=(stop_event, logger),
                             name="stingray-viewer-sensor", daemon=True).start()
            stop_event.wait(60)  # let the container settle after a restart
            while not stop_event.is_set():
                settings, enabled = _settings_from_db()
                data_dir = _data_dir()
                flag = os.path.join(data_dir, RUN_NOW_FILE)
                if os.path.exists(flag):
                    try:
                        os.remove(flag)
                    except OSError:
                        pass
                if enabled:
                    try:
                        r = _scan_tick(settings, data_dir, logger)
                        _save_json(os.path.join(data_dir, LAST_PASS_FILE), {"at": _now().isoformat(), "result": r})
                    except Exception:
                        logger.exception("Stingray Scanner: tick failed")
                    tick = _int(settings, "tick_seconds", 30, 5, 3600)
                else:
                    tick = 60
                waited = 0  # wake early when "Run pass" asks for one
                while waited < tick and not stop_event.is_set() and not os.path.exists(flag):
                    stop_event.wait(2)
                    waited += 2

        context["start_service"](loop, name="stingray-scanner")

    def on_leader_lost(self, context):
        pass
