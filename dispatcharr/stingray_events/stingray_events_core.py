"""Decides what Stingray Events does with each event channel, and writes the guide. No Dispatcharr imports."""

from __future__ import annotations

from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Dict, List, Optional
from xml.sax.saxutils import escape, quoteattr

try:
    from . import stingray_events_parser as parser
except ImportError:  # loaded on its own, as the tests do
    import stingray_events_parser as parser

GUIDE_ID_PREFIX = "stingray-events."


@dataclass
class Row:
    """One channel and what to do with it."""

    id: int
    number: Optional[float]
    name: str
    guide_id: str
    event: Optional[parser.Event]
    state: str  # live, upcoming, ended, unknown or none
    hide: bool
    reason: str


def setting_bool(settings: dict, key: str, default: bool) -> bool:
    value = settings.get(key, default)
    if isinstance(value, str):
        return value.strip().lower() in ("1", "true", "yes", "on")
    return bool(value) if value is not None else default


def setting_number(settings: dict, key: str, default: float) -> float:
    try:
        value = settings.get(key, default)
        return float(default if value in (None, "") else value)
    except (TypeError, ValueError):
        return float(default)


def setting_list(settings: dict, key: str) -> List[str]:
    value = settings.get(key) or []
    if isinstance(value, str):
        value = value.split(",")
    return [str(v).strip() for v in value if str(v).strip()]


def plan(channels: List[dict], now: datetime, settings: dict) -> List[Row]:
    """channels: dicts with id, number, name and uuid. Returns one Row per channel, lowest number first."""
    zone = str(settings.get("default_timezone") or "Europe/London").strip()
    hours = setting_number(settings, "event_hours", 3) or 3
    hide_placeholders = setting_bool(settings, "hide_placeholders", True)
    grace = setting_number(settings, "hide_ended_after_hours", 2)
    ahead = setting_number(settings, "show_before_hours", 24)
    hide_unknown = setting_bool(settings, "hide_unknown", False)
    hide_duplicates = setting_bool(settings, "hide_duplicates", True)

    rows: List[Row] = []
    seen: Dict[tuple, int] = {}
    for ch in sorted(channels, key=lambda c: (c.get("number") is None, c.get("number") or 0, c["id"])):
        event = parser.parse(ch.get("name") or "", now, zone, hours)
        state = parser.status(event, now) if event else "none"
        hide, reason = False, ""
        if event is None:
            hide, reason = hide_placeholders, "no event"
        elif state == "ended" and grace >= 0 and event.end and now >= event.end + timedelta(hours=grace):
            hide, reason = True, "finished"
        elif state == "upcoming" and ahead >= 0 and event.start and event.start - now > timedelta(hours=ahead):
            hide, reason = True, "later"
        elif state == "unknown" and hide_unknown:
            hide, reason = True, "no time given"
        if event is not None and not hide and hide_duplicates:
            key = (event.title.casefold(), event.start)
            if key in seen:
                hide, reason = True, f"same as channel {seen[key]}"
            else:
                seen[key] = _number_text(ch.get("number"), ch["id"])
        rows.append(Row(ch["id"], ch.get("number"), ch.get("name") or "", GUIDE_ID_PREFIX + str(ch.get("uuid") or ch["id"]),
                        event, state, hide, reason))
    return rows


def _number_text(number, fallback):
    if number is None:
        return fallback
    return int(number) if float(number).is_integer() else number


def window(now: datetime):
    """The span the guide covers: from up to twelve hours ago to three days ahead, on six-hour steps, so the file
    only changes when an event does or every six hours."""
    now = now.astimezone(timezone.utc)
    start = now.replace(minute=0, second=0, microsecond=0, hour=now.hour - now.hour % 6) - timedelta(hours=6)
    return start, start + timedelta(days=3)


def build_xmltv(rows: List[Row], now: datetime) -> str:
    """An XMLTV guide for every channel: 'Coming up: …', the event, 'Ended: …'; channels with no event get
    'No event scheduled', and events with no time fill the guide in four-hour blocks.

    Only the event itself is marked Sports and Pay-per-view (apps such as Stingray build a row from that
    category). The 'Coming up', 'Ended' and 'No event scheduled' slots are marked 'Event placeholder', so apps
    can leave them out of "on now" lists. An event with no time is marked Sports only, because its time is a guess."""
    begin, finish = window(now)
    out = ['<?xml version="1.0" encoding="UTF-8"?>', '<tv generator-info-name="Stingray Events">']
    for r in rows:
        name = r.event.title if r.event else r.name
        out.append(f"  <channel id={quoteattr(r.guide_id)}><display-name>{escape(name)}</display-name></channel>")
    for r in rows:
        for start, stop, title, categories in _programmes(r, begin, finish):
            out.append(f"  <programme start=\"{_stamp(start)}\" stop=\"{_stamp(stop)}\" channel={quoteattr(r.guide_id)}>")
            out.append(f"    <title>{escape(title)}</title>")
            out.append(f"    <desc>{escape(r.name)}</desc>")
            for category in categories:
                out.append(f"    <category>{escape(category)}</category>")
            out.append("  </programme>")
    out.append("</tv>")
    return "\n".join(out) + "\n"


EVENT_CATEGORIES = ("Sports", "Pay-per-view")
PLACEHOLDER = ("Event placeholder",)


def _programmes(r: Row, begin: datetime, finish: datetime):
    ev = r.event
    if ev is None:
        yield from _blocks(begin, finish, "No event scheduled", PLACEHOLDER)
        return
    if ev.start is None:
        # The name gives no time, so nobody can say when it's on: listed as such, never as on now
        yield from _blocks(begin, finish, f"Time not listed: {ev.title}", PLACEHOLDER)
        return
    start, end = ev.start, ev.end or ev.start + timedelta(hours=3)
    if start > begin:
        yield begin, min(start, finish), f"Coming up: {ev.title}", PLACEHOLDER
    if end > begin and start < finish:
        yield max(start, begin), min(end, finish), ev.title, EVENT_CATEGORIES
    if end < finish:
        yield max(end, begin), finish, f"Ended: {ev.title}", PLACEHOLDER


def _blocks(begin: datetime, finish: datetime, title: str, categories):
    t = begin
    while t < finish:
        yield t, min(t + timedelta(hours=4), finish), title, categories
        t += timedelta(hours=4)


def _stamp(t: datetime) -> str:
    return t.astimezone(timezone.utc).strftime("%Y%m%d%H%M%S +0000")


def report(rows: List[Row], changes: Optional[Dict[int, str]] = None, limit: int = 120) -> str:
    """A readable list for the Preview and Apply results."""
    counts: Dict[str, int] = {}
    for r in rows:
        counts[r.state] = counts.get(r.state, 0) + 1
    hidden = sum(1 for r in rows if r.hide)
    head = (f"{len(rows)} channels: {counts.get('live', 0)} live, {counts.get('upcoming', 0)} coming up, "
            f"{counts.get('ended', 0)} finished, {counts.get('unknown', 0)} with no time, {counts.get('none', 0)} with no event. "
            f"{len(rows) - hidden} to show, {hidden} to hide.")
    lines = [head, ""]
    for r in rows[:limit]:
        num = _number_text(r.number, "-")
        when = r.event.start.strftime("%d %b %H:%M UTC") if r.event and r.event.start else ""
        title = r.event.title if r.event else ""
        action = f"HIDE ({r.reason})" if r.hide else "show"
        extra = f" [{changes[r.id]}]" if changes and r.id in changes else ""
        lines.append(f"{num}: {action} · {r.state} · {title} {('· ' + when) if when else ''}{extra}".rstrip())
    if len(rows) > limit:
        lines.append(f"… and {len(rows) - limit} more")
    return "\n".join(lines)
