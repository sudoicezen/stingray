"""Stingray Events: a Dispatcharr plugin for pay-per-view and live event channels.

Reads each event channel's name for the event, date and time; writes an XMLTV guide that Dispatcharr imports as the
source "Stingray Events" and assigns through each channel's override (so provider refreshes don't undo it); and hides
placeholder, finished and duplicate channels with Dispatcharr's own "hidden from output" flag. It remembers what it
changed, in its data folder, so Undo can put everything back and so it never shows a channel you hid yourself.
"""

from __future__ import annotations

import hashlib
import json
import logging
import os
from datetime import datetime, timezone

try:
    from . import stingray_events_core as core
except ImportError:  # loaded as a bare module
    import stingray_events_core as core

LOGGER = logging.getLogger("plugins.stingray_events")
SOURCE_NAME = "Stingray Events"
GUIDE_FILE = "stingray-events.xml"
STATE_FILE = "state.json"
LOCK_KEY = "stingray_events_run_lock"

_MANIFEST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "plugin.json")
with open(_MANIFEST, encoding="utf-8") as _f:
    _META = json.load(_f)


class Plugin:
    name = _META["name"]
    version = _META["version"]
    description = _META["description"]
    author = _META.get("author")
    help_url = _META.get("help_url")
    fields = _META["fields"]
    actions = _META["actions"]

    # ---- settings form -------------------------------------------------------------------------------------------

    def get_fields(self, context=None):
        """The settings form, with the event channel groups as a pick list of this server's groups."""
        try:
            from apps.channels.models import ChannelGroup

            names = sorted(ChannelGroup.objects.values_list("name", flat=True), key=str.casefold)
            saved = core.setting_list((context or {}).get("settings") or {}, "channel_groups")
            fields = []
            for f in self.fields:
                f = dict(f)
                if f["id"] == "channel_groups":
                    f["options"] = [{"value": n, "label": n} for n in names]
                    f["default"] = [n for n in saved if n in names] or [n for n in names if n.strip().upper() == "PPV"]
                fields.append(f)
            return fields
        except Exception as exc:  # never break discovery
            LOGGER.warning("Stingray Events: could not list channel groups: %s", exc)
            return self.fields

    # ---- actions -------------------------------------------------------------------------------------------------

    def run(self, action, params, context):
        settings = context.get("settings") or {}
        logger = context.get("logger") or LOGGER
        if action == "on_m3u_refresh" and not core.setting_bool(settings, "run_after_refresh", True):
            return {"status": "ok", "message": "Not run: 'Run after every provider refresh' is off."}
        if action not in ("preview", "apply", "on_m3u_refresh", "undo"):
            return {"status": "error", "message": f"Unknown action {action}"}

        from django.core.cache import cache

        if action != "preview" and not cache.add(LOCK_KEY, "1", 300):
            return {"status": "ok", "message": "Already running; skipped."}
        try:
            if action == "undo":
                return self._undo(context, logger)
            return self._run(context, settings, logger, apply=action != "preview")
        except Exception as exc:
            logger.exception("Stingray Events: %s failed", action)
            return {"status": "error", "message": f"{action} failed: {exc}"}
        finally:
            if action != "preview":
                cache.delete(LOCK_KEY)

    def _run(self, context, settings, logger, apply):
        from django.db import transaction
        from django.db.models import Q
        from apps.channels.models import Channel

        groups = core.setting_list(settings, "channel_groups")
        if not groups:
            return {"status": "error", "message": "Choose your event channel groups in the settings first, then Save."}

        qs = (Channel.objects.filter(Q(channel_group__name__in=groups) | Q(override__channel_group__name__in=groups))
              .distinct().order_by("channel_number"))
        channels = [{"id": c.id, "number": c.channel_number, "name": c.name, "uuid": str(c.uuid), "hidden": c.hidden_from_output}
                    for c in qs]
        now = datetime.now(timezone.utc)
        rows = core.plan(channels, now, settings)
        if not apply:
            return {"status": "ok", "message": "Preview (nothing changed)\n\n" + core.report(rows)}

        data_dir = context["data_dir"]
        os.makedirs(data_dir, exist_ok=True)
        state = _load_state(data_dir)
        hidden_by_us = set(int(i) for i in state.get("hidden_by_us", []))
        overrides = {int(k): v for k, v in state.get("overrides", {}).items()}
        current = {c["id"]: c for c in channels}
        changes = {}

        write_guide = core.setting_bool(settings, "write_guide", True)
        tidy = core.setting_bool(settings, "tidy_names", False)
        source, guide_changed = (None, False)
        if write_guide:
            source, guide_changed = self._write_guide(rows, now, data_dir, state)

        with transaction.atomic():
            for r in rows:
                was_hidden = current[r.id]["hidden"]
                if r.hide and not was_hidden:
                    Channel.objects.filter(id=r.id).update(hidden_from_output=True)
                    hidden_by_us.add(r.id)
                    changes[r.id] = "hidden"
                elif not r.hide and was_hidden and r.id in hidden_by_us:
                    Channel.objects.filter(id=r.id).update(hidden_from_output=False)
                    hidden_by_us.discard(r.id)
                    changes[r.id] = "shown"
                self._override(r, source if write_guide else None, tidy, overrides, changes)
            # Forget channels that no longer exist; keep ones that left the groups, so Undo still reaches them
            alive = set(Channel.objects.filter(id__in=hidden_by_us | set(overrides)).values_list("id", flat=True))
            hidden_by_us &= alive
            overrides = {k: v for k, v in overrides.items() if k in alive}

        state.update({"hidden_by_us": sorted(hidden_by_us), "overrides": {str(k): v for k, v in overrides.items()},
                      "groups": groups, "last_run": now.isoformat()})
        _save_state(data_dir, state)

        if source is not None and guide_changed:
            self._refresh_guide(context, source.id, logger)
        summary = f"Applied: {sum(1 for v in changes.values() if v == 'hidden')} hidden, " \
                  f"{sum(1 for v in changes.values() if v == 'shown')} shown again" + \
                  (", guide updated" if guide_changed else "") + "."
        logger.info("Stingray Events: %s", summary)
        return {"status": "ok", "message": summary + "\n\n" + core.report(rows, changes)}

    def _write_guide(self, rows, now, data_dir, state):
        """Writes the XMLTV file, makes sure Dispatcharr has a source for it and a guide entry for every channel."""
        from apps.epg.models import EPGData, EPGSource

        path = os.path.join(data_dir, GUIDE_FILE)
        xml = core.build_xmltv(rows, now)
        digest = hashlib.sha256(xml.encode("utf-8")).hexdigest()
        changed = digest != state.get("guide_hash") or not os.path.exists(path)
        if changed:
            tmp = path + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                f.write(xml)
            os.replace(tmp, path)
            state["guide_hash"] = digest

        source = EPGSource.objects.filter(id=state.get("source_id")).first() if state.get("source_id") else None
        if source is None:
            source = EPGSource.objects.filter(name=SOURCE_NAME).first()
        if source is None:
            source = EPGSource.objects.create(name=SOURCE_NAME, source_type="xmltv", file_path=path, is_active=True)
            changed = True
        elif source.file_path != path or not source.is_active or source.url:
            source.file_path, source.is_active, source.url = path, True, None
            source.save(update_fields=["file_path", "is_active", "url"])
            changed = True
        state["source_id"] = source.id

        for r in rows:
            name = (r.event.title if r.event else r.name)[:512]
            entry, created = EPGData.objects.get_or_create(tvg_id=r.guide_id, epg_source=source, defaults={"name": name})
            if not created and entry.name != name:
                EPGData.objects.filter(id=entry.id).update(name=name)
            r.guide_entry_id = entry.id
        return source, changed

    def _override(self, r, source, tidy, overrides, changes):
        """Points the channel's override at its guide entry, and its name at the event when tidy names is on."""
        from apps.channels.models import ChannelOverride

        want_epg = getattr(r, "guide_entry_id", None) if source is not None else None
        want_name = (r.event.title[:512] if (tidy and r.event) else None)
        record = overrides.get(r.id)
        ov = ChannelOverride.objects.filter(channel_id=r.id).first()
        if want_epg is None and want_name is None and record is None:
            return
        if ov is None:
            ov = ChannelOverride(channel_id=r.id)
        if record is None:
            record = {"created": ov.pk is None, "prev_epg": ov.epg_data_id, "prev_name": ov.name,
                      "set_epg": False, "set_name": False}
        dirty = []
        if want_epg is not None and ov.epg_data_id != want_epg:
            ov.epg_data_id, record["set_epg"] = want_epg, True
            dirty.append("epg_data")
        elif want_epg is None and record.get("set_epg"):
            ov.epg_data_id, record["set_epg"] = record.get("prev_epg"), False
            dirty.append("epg_data")
        if want_name is not None and ov.name != want_name:
            ov.name, record["set_name"] = want_name, True
            dirty.append("name")
        elif want_name is None and record.get("set_name"):
            ov.name, record["set_name"] = record.get("prev_name"), False
            dirty.append("name")
        if dirty:
            ov.save()
        overrides[r.id] = record

    def _refresh_guide(self, context, source_id, logger):
        """Asks Dispatcharr to read the guide file again."""
        helper = context.get("dispatch_internal_task")
        try:
            if helper:
                helper("apps.epg.tasks.refresh_epg_data", args=[source_id])
            else:
                from apps.epg.tasks import refresh_epg_data

                refresh_epg_data.delay(source_id)
        except Exception as exc:
            logger.warning("Stingray Events: could not start the guide refresh: %s", exc)

    def _undo(self, context, logger):
        from django.db import transaction
        from apps.channels.models import Channel, ChannelOverride
        from apps.epg.models import EPGSource

        data_dir = context["data_dir"]
        state = _load_state(data_dir)
        shown = restored = 0
        with transaction.atomic():
            ids = [int(i) for i in state.get("hidden_by_us", [])]
            shown = Channel.objects.filter(id__in=ids, hidden_from_output=True).update(hidden_from_output=False)
            for cid, rec in state.get("overrides", {}).items():
                ov = ChannelOverride.objects.filter(channel_id=int(cid)).first()
                if ov is None:
                    continue
                if rec.get("set_epg"):
                    ov.epg_data_id = rec.get("prev_epg")
                if rec.get("set_name"):
                    ov.name = rec.get("prev_name")
                if rec.get("created") and not ov.has_any_override():
                    ov.delete()
                else:
                    ov.save()
                restored += 1
            source_id = state.get("source_id")
            removed = EPGSource.objects.filter(id=source_id, name=SOURCE_NAME).delete()[0] if source_id else 0
        for name in (GUIDE_FILE, STATE_FILE):
            try:
                os.remove(os.path.join(data_dir, name))
            except FileNotFoundError:
                pass
        msg = f"Undone: {shown} channels shown again, {restored} channels put back" + \
              (", guide source removed." if removed else ".")
        logger.info("Stingray Events: %s", msg)
        return {"status": "ok", "message": msg}

    # ---- the timer -----------------------------------------------------------------------------------------------

    def on_leader_acquired(self, context):
        """Runs Apply every few minutes (Also run every), in one process only."""
        get_settings = context["get_settings"]
        dispatch = context["dispatch_scheduled_task"]
        logger = context.get("logger") or LOGGER

        def timer(stop_event):
            stop_event.wait(120)
            while not stop_event.is_set():
                try:
                    settings = get_settings() or {}
                    minutes = core.setting_number(settings, "run_every_minutes", 15)
                except Exception:
                    minutes = 0
                if minutes > 0 and core.setting_list(settings, "channel_groups"):
                    try:
                        dispatch("apply", {"scheduled": True})
                    except Exception as exc:
                        logger.warning("Stingray Events: scheduled run not started: %s", exc)
                    stop_event.wait(max(5.0, minutes) * 60)
                else:
                    stop_event.wait(300)

        context["start_service"](timer, name="stingray-events-timer")

    def on_leader_lost(self, context):
        pass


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
