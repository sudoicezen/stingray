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
            return {"status": "ok", "message": "Not run: 'Keep up after every provider refresh' is off."}
        if action not in ("preview", "apply", "undo", "on_m3u_refresh"):
            return {"status": "error", "message": f"Unknown action {action}"}
        from django.core.cache import cache

        if action != "preview" and not cache.add(LOCK_KEY, "1", 600):
            return {"status": "ok", "message": "Already running; skipped."}
        try:
            if action == "undo":
                return self._undo(context, logger)
            return self._run(context, settings, logger, apply=action != "preview")
        except Exception as exc:
            logger.exception("Stingray Line-up: %s failed", action)
            return {"status": "error", "message": f"{action} failed: {exc}"}
        finally:
            if action != "preview":
                cache.delete(LOCK_KEY)

    # ---- plan -------------------------------------------------------------------------------------------------

    def _plan(self, settings):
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
                      replace_guides=_bool(settings, "replace_guides", False))
        return cat, p

    def _run(self, context, settings, logger, apply):
        cat, p = self._plan(settings)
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
                if dirty:
                    ch.save(update_fields=dirty)
                start = ChannelStream.objects.filter(channel=ch).count()
                for i, sid in enumerate(c.add_streams):
                    ChannelStream.objects.get_or_create(channel=ch, stream_id=sid, defaults={"order": start + i})
                    record["streams"].append(sid)
                tidied += 1
        state["last_run"] = datetime.now(timezone.utc).isoformat()
        _save_state(data_dir, state)
        summary = f"Applied: {made} new channels, {tidied} tidied."
        logger.info("Stingray Line-up: %s", summary)
        return {"status": "ok", "message": summary + "\n\n" + core.report(p)}

    def _undo(self, context, logger):
        from django.db import transaction
        from apps.channels.models import Channel, ChannelStream

        data_dir = context["data_dir"]
        state = _load_state(data_dir)
        with transaction.atomic():
            deleted = Channel.objects.filter(id__in=state.get("created", [])).delete()[0]
            restored = 0
            for cid, rec in state.get("changed", {}).items():
                ch = Channel.objects.filter(id=int(cid)).first()
                if ch is None:
                    continue
                ChannelStream.objects.filter(channel=ch, stream_id__in=rec.get("streams", [])).delete()
                ch.name, ch.channel_number, ch.epg_data_id = rec["name"], rec["number"], rec["epg"]
                ch.save(update_fields=["name", "channel_number", "epg_data"])
                restored += 1
        try:
            os.remove(os.path.join(data_dir, STATE_FILE))
        except FileNotFoundError:
            pass
        msg = f"Undone: {deleted} channels removed, {restored} put back as they were."
        logger.info("Stingray Line-up: %s", msg)
        return {"status": "ok", "message": msg}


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
