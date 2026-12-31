"""Stingray Line-up: a Dispatcharr plugin that builds a tidy line-up of US networks from the provider's streams.

One channel per network and feed (East, and West if chosen), every matching copy behind it best first, a number in
its category, and a guide entry. Channels that are already one of these networks get their missing copies, current
name and a guide. Everything it does is remembered in its data folder, so Undo can take it all back. The matching
itself is in lineup_core, which has no Dispatcharr imports and its own tests.
"""

from __future__ import annotations

import json
import logging
import os
import re
from datetime import datetime, timezone

try:
    from . import lineup_core as core
except ImportError:  # loaded as a bare module
    import lineup_core as core

LOGGER = logging.getLogger("plugins.stingray_lineup")
STATE_FILE = "state.json"
LOCK_KEY = "stingray_lineup_run_lock"
OWN_SOURCES = ("Stingray Events", "PPV (Stingray)", "Teamarr")

_MANIFEST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "plugin.json")
with open(_MANIFEST, encoding="utf-8") as _f:
    _META = json.load(_f)


def _list(settings, key):
    v = settings.get(key)
    if isinstance(v, list):
        return [str(x) for x in v if str(x).strip()]
    if isinstance(v, str) and v.strip():
        return [p.strip() for p in v.replace("\n", ",").split(",") if p.strip()]
    return []


def _bool(settings, key, default):
    v = settings.get(key, default)
    return v if isinstance(v, bool) else str(v).strip().lower() in ("1", "true", "yes", "on")



def _load_guides(epg_ids, logger):
    """Load programmes for guides Apply assigned. Dispatcharr queues a load as each guide is assigned,
    but that runs before Apply's batch is saved and can find nothing, so queue them again now."""
    if not epg_ids:
        return
    try:
        from apps.epg.models import EPGData
        from apps.epg.tasks import parse_programs_for_tvg_id
        from apps.epg.sd_tasks import fetch_sd_mapped_guide_batch
    except Exception as e:  # older Dispatcharr: leave it to the next scheduled refresh
        logger.warning("Stingray Line-up: couldn't queue guide loads: %s", e)
        return
    sd_sources = set()
    for epg in EPGData.objects.filter(id__in=set(epg_ids)).select_related("epg_source"):
        src = epg.epg_source
        if src is None or src.source_type == "dummy":
            continue
        if src.source_type == "schedules_direct":
            sd_sources.add(src.id)
        else:
            parse_programs_for_tvg_id.delay(epg.id)
    for sid in sd_sources:
        fetch_sd_mapped_guide_batch.delay(sid)

def _scanner_bad_sources(data_dir):
    """Source ids Stingray Scanner confirmed bad (its stream_health.json, beside this plugin's own data). Empty when
    the scanner isn't installed or hasn't marked anything."""
    path = os.path.join(os.path.dirname(os.path.abspath(data_dir)), "stingray_scanner", "stream_health.json")
    try:
        with open(path, "r", encoding="utf-8") as fh:
            bad = (json.load(fh) or {}).get("bad") or {}
        return {int(sid) for sid in bad if str(sid).isdigit()}
    except (OSError, ValueError, AttributeError):
        return set()


class Plugin:
    name = _META["name"]
    version = _META["version"]
    description = _META["description"]
    author = _META.get("author")
    help_url = _META.get("help_url")
    fields = _META["fields"]
    actions = _META["actions"]

    def get_fields(self, context=None):
        """The settings form, with this server's categories, provider groups and channel profiles to pick from."""
        try:
            from apps.channels.models import ChannelGroup, ChannelProfile, Stream

            cat = core.load_catalogue()
            stream_groups = sorted({n for n in Stream.objects.values_list("channel_group__name", flat=True).distinct() if n
                                    and not core.ADULT_GROUP.search(n)}, key=str.casefold)
            profiles = sorted(ChannelProfile.objects.values_list("name", flat=True), key=str.casefold)
            out = []
            for f in self.fields:
                f = dict(f)
                if f["id"] == "categories":
                    f["options"] = [{"value": c["name"], "label": c["name"]} for c in cat.categories]
                elif f["id"] == "stream_groups":
                    f["options"] = [{"value": n, "label": n} for n in stream_groups]
                elif f["id"] == "profiles":
                    f["options"] = [{"value": n, "label": n} for n in profiles]
                out.append(f)
            return out
        except Exception as exc:  # never break discovery
            LOGGER.warning("Stingray Line-up: could not fill the settings form: %s", exc)
            return self.fields

    def run(self, action, params, context):
        settings = context.get("settings") or {}
        logger = context.get("logger") or LOGGER
        if action == "on_m3u_refresh" and not _bool(settings, "run_after_refresh", False):
            if _bool(settings, "sort_after_refresh", False):
                return self._locked("sort_copies", lambda: self._sort_copies(context, logger), logger)
            return {"status": "ok", "message": "Not run: 'Keep up after every provider refresh' is off."}
        if action == "sort_copies":
            return self._locked("sort_copies", lambda: self._sort_copies(context, logger), logger)
        if action in ("guide_candidates", "set_guide"):
            if not (params or {}).get("channel_uuid"):
                return {"status": "ok", "message": "Stingray Web's guide check uses this: open Stingray Web, then Guide check."}
            try:
                return self._candidates(params) if action == "guide_candidates" else self._set_guide(context, params, logger)
            except Exception as exc:
                logger.exception("Stingray Line-up: %s failed", action)
                return {"status": "error", "message": f"{action} failed: {exc}"}
        if action == "fix_logos":
            try:
                return self._fix_logos(context, logger)
            except Exception as exc:
                logger.exception("Stingray Line-up: fix_logos failed")
                return {"status": "error", "message": f"fix_logos failed: {exc}"}
        if action not in ("preview", "apply", "undo", "on_m3u_refresh"):
            return {"status": "error", "message": f"Unknown action {action}"}
        from django.core.cache import cache

        if action != "preview" and not cache.add(LOCK_KEY, "1", 600):
            return {"status": "ok", "message": "Already running; skipped."}
        try:
            if action == "undo":
                return self._undo(context, logger)
            result = self._run(context, settings, logger, apply=action != "preview")
            if action == "on_m3u_refresh" and _bool(settings, "sort_after_refresh", False):
                sort = self._sort_copies(context, logger)
                result["message"] = result.get("message", "") + "\n\n" + sort.get("message", "")
            return result
        except Exception as exc:
            logger.exception("Stingray Line-up: %s failed", action)
            return {"status": "error", "message": f"{action} failed: {exc}"}
        finally:
            if action != "preview":
                cache.delete(LOCK_KEY)

    def _locked(self, name, work, logger):
        from django.core.cache import cache

        if not cache.add(LOCK_KEY, "1", 600):
            return {"status": "ok", "message": "Already running; skipped."}
        try:
            return work()
        except Exception as exc:
            logger.exception("Stingray Line-up: %s failed", name)
            return {"status": "error", "message": f"{name} failed: {exc}"}
        finally:
            cache.delete(LOCK_KEY)

    # ---- sorting copies ---------------------------------------------------------------------------------------

    def _sort_copies(self, context, logger):
        """Orders each regular channel's copies by what's been measured (see lineup_core.sorted_copies). Event and
        adult channels are left alone. The order before is kept for Undo."""
        from django.db import transaction
        from apps.channels.models import Channel, ChannelStream

        data_dir = context["data_dir"]
        os.makedirs(data_dir, exist_ok=True)
        state = _load_state(data_dir)
        bad_sources = _scanner_bad_sources(data_dir)
        before = {}
        changed = tested = dead = 0
        with transaction.atomic():
            for ch in Channel.objects.select_related("channel_group").filter(channel_number__lt=2000):
                if core.ADULT_GROUP.search(ch.channel_group.name if ch.channel_group else ""):
                    continue
                rows = list(ChannelStream.objects.filter(channel=ch).select_related("stream").order_by("order", "id"))
                if len(rows) < 2:
                    continue
                copies = [(r.stream_id, r.stream.stream_stats) for r in rows]
                tested += sum(1 for _, st in copies if isinstance(st, dict))
                dead += sum(1 for _, st in copies if core.stats_dead(st))
                order = core.keep_bad_last(core.sorted_copies(copies), bad_sources)
                if order == [sid for sid, _ in copies]:
                    continue
                before[str(ch.id)] = [sid for sid, _ in copies]
                position = {sid: i for i, sid in enumerate(order)}
                for r in rows:
                    if r.order != position[r.stream_id]:
                        r.order = position[r.stream_id]
                        r.save(update_fields=["order"])
                changed += 1
        if before:
            orders = state.setdefault("orders", {})
            for cid, ids in before.items():
                orders.setdefault(cid, ids)  # the order before the first sort since the last Undo
            _save_state(data_dir, state)
        message = (f"Sorted copies: {changed} channels reordered. {tested} copies have measurements "
                   f"({dead} found dead, now last). Channels with untested copies only had dead copies moved.")
        logger.info("Stingray Line-up: %s", message)
        return {"status": "ok", "message": message}

    # ---- plan -------------------------------------------------------------------------------------------------

    def _plan(self, settings, data_dir=None):
        from apps.channels.models import Channel, Stream
        from apps.epg.models import EPGData

        cat = core.load_catalogue()
        groups = _list(settings, "stream_groups")
        qs = Stream.objects.select_related("channel_group").only("id", "name", "tvg_id", "channel_group__name")
        if groups:
            qs = qs.filter(channel_group__name__in=groups)
        streams = [core.Stream(s.id, s.name or "", s.tvg_id or "", s.channel_group.name if s.channel_group else "") for s in qs]
        matches = core.match_streams(streams, cat)

        existing = []
        for c in Channel.objects.select_related("channel_group").prefetch_related("streams"):
            gname = c.channel_group.name if c.channel_group else ""
            if core.ADULT_GROUP.search(gname):
                continue
            existing.append(core.Existing(c.id, c.name, c.channel_number, gname, [s.id for s in c.streams.all()], c.epg_data_id))

        entries = [core.GuideEntry(e.id, e.name or "", e.tvg_id or "", e.epg_source.name, e.epg_source.source_type)
                   for e in EPGData.objects.select_related("epg_source").filter(epg_source__is_active=True)
                   .exclude(epg_source__name__in=OWN_SOURCES).exclude(epg_source__source_type="dummy")]
        categories = _list(settings, "categories") or [c["name"] for c in cat.categories]
        west = settings.get("west_feeds") or "none"
        if west is True:
            west = "all"
        p = core.plan(cat, categories, str(west), _list(settings, "skip_networks"), matches, existing, entries,
                      update_existing=_bool(settings, "update_existing", True),
                      renumber_existing=_bool(settings, "renumber_existing", False),
                      replace_guides=_bool(settings, "replace_guides", False),
                      prefer_sd=_bool(settings, "prefer_sd", True),
                      pinned=_pinned(_load_state(data_dir)) if data_dir else set())
        return cat, p

    def _run(self, context, settings, logger, apply):
        cat, p = self._plan(settings, context.get("data_dir"))
        if not apply:
            return {"status": "ok", "message": "Preview (nothing changed)\n\n" + core.report(p)}
        if not p.changes:
            return {"status": "ok", "message": "Nothing to do: the line-up is up to date.\n\n" + core.report(p)}

        from django.db import transaction
        from django.db.models import Count
        from apps.channels.models import Channel, ChannelGroup, ChannelProfile, ChannelProfileMembership, ChannelStream
        from apps.epg.models import EPGData

        data_dir = context["data_dir"]
        os.makedirs(data_dir, exist_ok=True)
        state = _load_state(data_dir)
        created = state.setdefault("created", [])
        changed = state.setdefault("changed", {})
        chosen_profiles = list(ChannelProfile.objects.filter(name__in=_list(settings, "profiles")))
        group_cache = {}

        def group_for(name):
            if name not in group_cache:
                group_cache[name], _ = ChannelGroup.objects.get_or_create(name=name)
            return group_cache[name]

        def profiles_for(group):
            if chosen_profiles:
                return chosen_profiles
            near = list(ChannelProfile.objects.filter(channelprofilemembership__channel__channel_group=group,
                                                      channelprofilemembership__enabled=True).distinct())
            if near:
                return near
            busiest = ChannelProfile.objects.annotate(n=Count("channelprofilemembership")).order_by("-n").first()
            return [busiest] if busiest else []

        made = tidied = 0
        with transaction.atomic():
            for c in p.changes:
                epg = EPGData.objects.filter(id=c.guide.id).first() if (c.set_guide and c.guide) else None
                if c.is_new:
                    group = group_for(c.group)
                    ch = Channel.objects.create(name=c.name, channel_number=c.number, channel_group=group, epg_data=epg)
                    for prof in profiles_for(group):
                        ChannelProfileMembership.objects.update_or_create(channel_profile=prof, channel=ch, defaults={"enabled": True})
                    for order, sid in enumerate(c.add_streams):
                        ChannelStream.objects.create(channel=ch, stream_id=sid, order=order)
                    logo = _logo_for(ch, epg, c)
                    if logo is not None:
                        ch.logo = logo
                        ch.save(update_fields=["logo"])
                    created.append(ch.id)
                    made += 1
                    continue
                ch = Channel.objects.filter(id=c.channel_id).first()
                if ch is None:
                    continue
                record = changed.setdefault(str(ch.id), {"name": ch.name, "number": ch.channel_number,
                                                         "epg": ch.epg_data_id, "streams": []})
                dirty = []
                if c.rename_from:
                    ch.name = c.name
                    dirty.append("name")
                if c.renumber_from is not None:
                    ch.channel_number = c.number
                    dirty.append("channel_number")
                if epg is not None:
                    ch.epg_data = epg
                    dirty.append("epg_data")
                logo = _logo_for(ch, epg or ch.epg_data, c) if (ch.logo_id is None or (epg is not None and _stale_logo(ch, epg))) else None
                if logo is not None and logo.id != ch.logo_id:
                    record.setdefault("logo", ch.logo_id)
                    ch.logo = logo
                    dirty.append("logo")
                if dirty:
                    ch.save(update_fields=dirty)
                start = ChannelStream.objects.filter(channel=ch).count()
                for i, sid in enumerate(c.add_streams):
                    ChannelStream.objects.get_or_create(channel=ch, stream_id=sid, defaults={"order": start + i})
                    record["streams"].append(sid)
                tidied += 1
        _load_guides([c.guide.id for c in p.changes if c.set_guide and c.guide], logger)
        state["last_run"] = datetime.now(timezone.utc).isoformat()
        _save_state(data_dir, state)
        summary = f"Applied: {made} new channels, {tidied} tidied."
        logger.info("Stingray Line-up: %s", summary)
        return {"status": "ok", "message": summary + "\n\n" + core.report(p)}

    # ---- guide check ------------------------------------------------------------------------------------------

    def _candidates(self, params):
        """The guide entries that could fit a channel (its network's, East and West, in every US guide, and those the
        provider gives its streams), each with what it says is on now and next."""
        from apps.channels.models import Channel
        from apps.epg.models import EPGData

        ch = Channel.objects.filter(uuid=params["channel_uuid"]).select_related("epg_data", "epg_data__epg_source").first()
        if ch is None:
            return {"status": "error", "message": "No such channel in Dispatcharr."}
        cat = core.load_catalogue()
        streams = [core.Stream(s.id, s.name or "", s.tvg_id or "", "") for s in ch.streams.all()]
        m = core.match_streams(streams, cat)
        feed_of = {s.id: k for k, v in m.feeds.items() for s in v}
        nf = core.existing_network(core.Existing(ch.id, ch.name, ch.channel_number, "", [s.id for s in streams], None), cat, feed_of)
        net = next((n for n in cat.networks if nf and n.name == nf[0]), None)
        if net is not None:
            wanted = set(net.keys) | {core.fold(g) for g in net.guide_names}
        else:
            k, _, _ = core.read_name(ch.name)
            wanted = {k, core.loose(k)}
        tvgs = {s.tvg_id for s in streams if s.tvg_id}
        rows = []
        for e in EPGData.objects.select_related("epg_source").filter(epg_source__is_active=True).exclude(epg_source__name__in=OWN_SOURCES):
            entry = core.GuideEntry(e.id, e.name or "", e.tvg_id or "", e.epg_source.name, e.epg_source.source_type)
            # US guides, and Canada's (providers pass Canadian feeds off as US ones)
            if not (core.is_us_entry(entry) or entry.tvg_id.lower().endswith(".ca")) and e.id != ch.epg_data_id:
                continue
            key, _, _ = core.read_name(re.sub(r"\(pacific\)|\+3\b", " ", entry.name, flags=re.I))
            if e.id == ch.epg_data_id or entry.tvg_id in tvgs or key in wanted or core.loose(key) in wanted:
                rows.append((e, entry))
        rows.sort(key=lambda r: (r[0].id != ch.epg_data_id, r[1].source_type != "schedules_direct", r[1].name))
        rows = rows[:16]
        now_next = _now_and_next([r[0] for r in rows])
        out = [{"Id": e.id, "Name": e.name, "GuideId": e.tvg_id, "Source": e.epg_source.name,
                "Feed": core._entry_feed(entry), "Current": e.id == ch.epg_data_id,
                "Now": now_next.get(e.id, (None, None))[0], "Next": now_next.get(e.id, (None, None))[1]}
               for e, entry in rows]
        return {"status": "ok", "message": f"{len(out)} candidates", "Channel": ch.name,
                "Network": (net.name + (" (West)" if nf and nf[1] == "west" else "")) if net else None,
                "Candidates": out}

    def _set_guide(self, context, params, logger):
        from apps.channels.models import Channel, ChannelOverride
        from apps.epg.models import EPGData

        ch = Channel.objects.filter(uuid=params["channel_uuid"]).first()
        epg = EPGData.objects.filter(id=int(params.get("epg_data_id") or 0)).first()
        if ch is None or epg is None:
            return {"status": "error", "message": "No such channel or guide entry."}
        data_dir = context["data_dir"]
        os.makedirs(data_dir, exist_ok=True)
        state = _load_state(data_dir)
        guides = state.setdefault("guides", {})
        if getattr(ch, "auto_created", False):
            ov, _ = ChannelOverride.objects.get_or_create(channel_id=ch.id)
            guides.setdefault(str(ch.id), {"override": True, "epg": ov.epg_data_id})
            ov.epg_data = epg
            ov.save()
        else:
            guides.setdefault(str(ch.id), {"override": False, "epg": ch.epg_data_id})
            ch.epg_data = epg
            ch.save(update_fields=["epg_data"])
        logo = _logo_for(ch, epg, None) if (ch.logo_id is None or _stale_logo(ch, epg)) else None
        if logo is not None and logo.id != ch.logo_id:
            state.setdefault("logos", {}).setdefault(str(ch.id), ch.logo_id)
            Channel.objects.filter(id=ch.id).update(logo=logo)
        pins = _pinned(state)
        pins.add(ch.id)
        state["pinned"] = sorted(pins)
        _save_state(data_dir, state)
        logger.info("Stingray Line-up: %s now uses the guide %s (%s)", ch.name, epg.name, epg.tvg_id)
        return {"status": "ok", "message": f"{ch.name} now uses {epg.name}."}

    def _fix_logos(self, context, logger):
        from apps.channels.models import Channel

        data_dir = context["data_dir"]
        os.makedirs(data_dir, exist_ok=True)
        state = _load_state(data_dir)
        logos = state.setdefault("logos", {})
        filled = replaced = 0
        names = []
        for ch in Channel.objects.select_related("channel_group", "epg_data", "logo"):
            if ch.channel_group and core.ADULT_GROUP.search(ch.channel_group.name or ""):
                continue
            missing = ch.logo_id is None
            if not missing and not (ch.epg_data and _stale_logo(ch, ch.epg_data)):
                continue
            logo = _logo_for(ch, ch.epg_data, None)
            if logo is None or logo.id == ch.logo_id:
                continue
            logos.setdefault(str(ch.id), ch.logo_id)
            Channel.objects.filter(id=ch.id).update(logo=logo)
            filled += missing
            replaced += not missing
            names.append(ch.name)
        _save_state(data_dir, state)
        msg = f"Logos: {filled} filled in, {replaced} replaced." + ("\n\n" + ", ".join(names[:200]) if names else "")
        logger.info("Stingray Line-up: %s", msg.splitlines()[0])
        return {"status": "ok", "message": msg}

    def _undo(self, context, logger):
        from django.db import transaction
        from apps.channels.models import Channel, ChannelStream

        data_dir = context["data_dir"]
        state = _load_state(data_dir)
        with transaction.atomic():
            deleted = Channel.objects.filter(id__in=state.get("created", [])).delete()[0]
            restored = 0
            from apps.channels.models import ChannelOverride

            for cid, logo in state.get("logos", {}).items():
                Channel.objects.filter(id=int(cid)).update(logo_id=logo)
                restored += 1
            for cid, rec in state.get("guides", {}).items():
                if rec.get("override"):
                    ChannelOverride.objects.filter(channel_id=int(cid)).update(epg_data_id=rec.get("epg"))
                else:
                    Channel.objects.filter(id=int(cid)).update(epg_data_id=rec.get("epg"))
                restored += 1
            for cid, ids in state.get("orders", {}).items():
                for i, sid in enumerate(ids):
                    ChannelStream.objects.filter(channel_id=int(cid), stream_id=sid).update(order=i)
                restored += 1
            for cid, rec in state.get("changed", {}).items():
                ch = Channel.objects.filter(id=int(cid)).first()
                if ch is None:
                    continue
                ChannelStream.objects.filter(channel=ch, stream_id__in=rec.get("streams", [])).delete()
                ch.name, ch.channel_number, ch.epg_data_id = rec["name"], rec["number"], rec["epg"]
                fields = ["name", "channel_number", "epg_data"]
                if "logo" in rec:
                    ch.logo_id = rec["logo"]
                    fields.append("logo")
                ch.save(update_fields=fields)
                restored += 1
        try:
            os.remove(os.path.join(data_dir, STATE_FILE))
        except FileNotFoundError:
            pass
        msg = f"Undone: {deleted} channels removed, {restored} put back as they were."
        logger.info("Stingray Line-up: %s", msg)
        return {"status": "ok", "message": msg}


_SD_LOGO = re.compile(r"schedulesdirect\.org/.*/s(\d+)_", re.I)


def _stale_logo(ch, epg):
    """Whether the channel's logo was left by a guide it no longer uses: a Schedules Direct station logo for another
    station than the guide's, when the guide has a logo of its own."""
    if ch.logo is None or epg is None or not epg.icon_url or ch.logo.url == epg.icon_url:
        return False
    m = _SD_LOGO.search(ch.logo.url or "")
    if not m:
        return False
    g = _SD_LOGO.search(epg.icon_url)
    return not (g and g.group(1) == m.group(1))


def _logo_for(ch, epg, change):
    """The logo a channel should have: its guide's; for a West feed without one, its East channel's; else the first
    of its streams that has one."""
    from apps.channels.models import Channel, Logo

    url = epg.icon_url if epg is not None and epg.icon_url else None
    if url is None and ch.name.endswith(" (West)"):
        east = Channel.objects.filter(name=ch.name[: -len(" (West)")]).select_related("logo").first()
        if east is not None and east.logo is not None:
            return east.logo
    if url is None:
        s = ch.streams.exclude(logo_url__isnull=True).exclude(logo_url="").first()
        url = s.logo_url if s is not None else None
    if not url:
        return None
    logo = Logo.objects.filter(url=url).first()
    return logo or Logo.objects.create(name=ch.name, url=url)


def _now_and_next(entries):
    """What each guide entry says is on now and next: from Dispatcharr's programmes where it has them (entries a
    channel uses), otherwise read from the XMLTV file Dispatcharr downloaded for that guide."""
    from datetime import timedelta
    from apps.epg.models import ProgramData

    now = datetime.now(timezone.utc)
    out = {}
    missing = {}
    for e in entries:
        progs = list(ProgramData.objects.filter(epg=e, end_time__gt=now).order_by("start_time")[:2])
        if progs:
            first = progs[0]
            cur = first.title if first.start_time <= now else None
            nxt = (progs[1].title if cur and len(progs) > 1 else (first.title if not cur else None))
            out[e.id] = (cur, nxt)
        elif e.epg_source.file_path and e.tvg_id:
            missing.setdefault(e.epg_source.file_path, {})[e.tvg_id] = e.id
    for path, ids in missing.items():
        found = _scan_xmltv(path, set(ids), now, now + timedelta(hours=6))
        for tvg, pair in found.items():
            out[ids[tvg]] = pair
    return out


_PROG = re.compile(r'<programme\b[^>]*?start="([^"]+)"[^>]*?stop="([^"]+)"[^>]*?channel="([^"]+)"')
_PROG_ALT = re.compile(r'<programme\b[^>]*?channel="([^"]+)"[^>]*?start="([^"]+)"[^>]*?stop="([^"]+)"')
_TITLE = re.compile(r"<title[^>]*>([^<]*)</title>")


def _xmltv_time(text):
    try:
        return datetime.strptime(text.strip()[:20], "%Y%m%d%H%M%S %z")
    except ValueError:
        return None


def _scan_xmltv(path, wanted, now, until):
    """One pass over an XMLTV file for a few channels: the titles on now and next. Gives up after a minute."""
    import html
    import time

    found = {}
    started = time.monotonic()
    current = None
    try:
        with open(path, encoding="utf-8", errors="ignore") as f:
            for line in f:
                if current is None:
                    if "<programme" not in line:
                        continue
                    m = _PROG.search(line)
                    if m:
                        start, stop, chan = m.group(1), m.group(2), m.group(3)
                    else:
                        m = _PROG_ALT.search(line)
                        if not m:
                            continue
                        chan, start, stop = m.group(1), m.group(2), m.group(3)
                    if chan not in wanted:
                        continue
                    a, b = _xmltv_time(start), _xmltv_time(stop)
                    if a is None or b is None or b <= now or a > until:
                        continue
                    current = (chan, a, b)
                    line = line[m.end():]
                if current is not None:
                    t = _TITLE.search(line)
                    if t:
                        chan, a, b = current
                        title = html.unescape(t.group(1)).strip()
                        cur, nxt = found.get(chan, (None, None))
                        if a <= now < b:
                            cur = title
                        elif a >= now and nxt is None:
                            nxt = title
                        found[chan] = (cur, nxt)
                        current = None
                    elif "</programme>" in line:
                        current = None
                if time.monotonic() - started > 60:
                    break
    except OSError:
        pass
    return found


def _pinned(state):
    """Channel ids whose guide was chosen by hand (Guide check); Line-up never changes their guides.
    Older state files only have the undo record of hand-chosen guides, so those count too."""
    pins = state.get("pinned")
    if pins is None:
        pins = list(state.get("guides", {}).keys())
    return {int(x) for x in pins}


def _load_state(data_dir):
    try:
        with open(os.path.join(data_dir, STATE_FILE), encoding="utf-8") as f:
            return json.load(f)
    except (FileNotFoundError, ValueError):
        return {}


def _save_state(data_dir, state):
    path = os.path.join(data_dir, STATE_FILE)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(state, f, indent=1)
    os.replace(tmp, path)
