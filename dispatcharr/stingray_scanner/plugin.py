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
import subprocess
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


# --------------------------------------------------------------------------- Django / probe side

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

    if not jobs:
        _save_json(path, ledger)
        return {"checked": 0, "free": sum(slots.values()), "moved": 0, "restored": 0,
                "suspects": len(suspects), "dry_run": dry_run}

    with ThreadPoolExecutor(max_workers=len(jobs)) as pool:
        alive_by = dict(zip([c for c, _ in jobs],
                            pool.map(lambda j: _probe_channel(j[1], timeout), jobs)))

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
    return {"checked": len(jobs), "free": sum(slots.values()), "moved": moved,
            "restored": restored, "suspects": len(suspects), "dry_run": dry_run}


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
    dry_run = _bool(settings, "dry_run", True)
    reserve = _reserve_now(settings, _local_hour())
    names = ", ".join(s["name"] for s in list(suspects.values())[:10])
    msg = (f"Free tuners now: {free} (reserving {reserve}). "
           f"Suspects from the checker: {len(suspects)}"
           + (f" ({names})" if suspects else "")
           + f". In Graveyard: {len(graveyard)}. "
           + ("DRY RUN on \u2014 would move: %d." % len(would) if dry_run else "Live (moving confirmed-dead)."))
    return {"status": "ok", "message": msg, "free_tuners": free, "reserve": reserve,
            "suspects": len(suspects), "in_graveyard": len(graveyard),
            "would_move": len(would), "dry_run": dry_run, "tracked": len(ledger)}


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
    return {"status": "ok", "message": f"Restored {len(restored)} channel(s) from the Graveyard.",
            "restored": restored}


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
                        "message": (f"Pass done: probed {r['checked']} on {r['free']} free tuner(s); "
                                    f"moved {r['moved']}, restored {r['restored']}. "
                                    f"{r['suspects']} suspect(s)."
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
