"""Reads the event, date and time out of IPTV providers' pay-per-view channel names.

Providers name event channels in many styles, for example:

    "PPV 07 | EVENTS 02: DEMOOR VS. ARLOVSKI (12.18 8:00 PM ET)"
    "VIX+ 01 | LIGAMX | Cruz Azul vs. Guadalajara | 9.07 PM ET | 12.13"
    "Football Event 10ⓧ: Orleans vs. AS Monaco | Saturday, 10 January 2026 14:30"
    "NBA: Utah vs New York @ Dec 23 7:30 PM :Sportsnet+ 09"
    "PDC 14 | World Championships | Tue 29th Dec 7:00PM"
    "UFC event 02 : ZFN 05: INSU VS PEREIRA start:2026 12 19 10:55:00 stop:2026 12 19 16:00:00"

Times marked ET (or Sportsnet+) are US Eastern; "start:"/"stop:" and "(YYYY MM DD HH:MM:SS)" stamps are UTC;
anything else is in the zone the user sets (by default the UK's, where many such providers are).

Pure Python with no Dispatcharr imports, so it can be tested on its own. Ported from Stingray Server's PpvParser.
"""

from __future__ import annotations

import calendar
import re
from dataclasses import dataclass
from datetime import date, datetime, timedelta, timezone
from typing import List, Optional, Tuple
from zoneinfo import ZoneInfo

MONTHS = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"]
WEEKDAYS = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"]  # Python's weekday() order


@dataclass(frozen=True)
class Event:
    """What a channel's name says about its event."""

    title: str
    start: Optional[datetime]  # UTC, if the name says
    end: Optional[datetime]  # UTC: from the name if given, otherwise start plus the usual length


PLACEHOLDER = re.compile(r"no (live|scheduled|match|event)\b|\bno event\b|2098 12 31", re.I)
STAMP = re.compile(r"(?:start:|stop:|\()\s*(\d{4}) (\d{2}) (\d{2}) (\d{2}):(\d{2})(?::\d{2})?\)?")
EASTERN = re.compile(r"\bET\b")
TWELVE_HOUR = re.compile(r"(?<![\d.:])(?P<h>\d{1,2})(?:[:.](?P<mi>\d{2}))?\s*(?P<ap>AM|PM)\b(?:\s*ET\b)?", re.I)
# A bare 24-hour time anywhere: "20:00 Buckie Thistle vs Dundee United", "Celtic vs Hibernian 15.00", "16.15 ..."
LOOSE_TWENTY_FOUR_HOUR = re.compile(r"(?<![\d.:/])(?P<h>[01]?\d|2[0-3])(?P<sep>[:.])(?P<mi>[0-5]\d)(?![\d.:/])")
TWENTY_FOUR_HOUR = re.compile(r"(?:(?<=\d{4}\s)|(?<=\d{4},\s))(?P<h>[01]?\d|2[0-3]):(?P<mi>[0-5]\d)\b")
DAY_MONTH_YEAR = re.compile(r"(?P<d>\d{1,2})(?:st|nd|rd|th)?\s+(?P<mo>[A-Za-z]{3,9}),?\s+(?P<y>20\d{2})")
NUMERIC_DATE = re.compile(r"(?:\(|\|\s*)(?P<mo>1[0-2]|0?[1-9])\.(?P<d>[0-3]?\d)(?=\s+\d|\s*\)|\s*$|\s*\|)")
MONTH_DAY = re.compile(r"\b(?P<mo>Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?\s+(?P<d>\d{1,2})\b(?!:)", re.I)
DAY_MONTH = re.compile(r"\b(?P<d>\d{1,2})(?:st|nd|rd|th)\s+(?P<mo>Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\b", re.I)
# A leading label: "PPV 07 |", "PPV EVENT 01:", "Football Event 10ⓧ:", "US (UFC INT 05) |", "UFC event 02 :", "LMP 05 |"
CHANNEL_LABEL = re.compile(r"^\s*(?:US\s*\([^)]*\)|[^|:•]{1,30}?\s*\d{1,3}\s*ⓧ?)\s*[|:]\s*")
LEFTOVERS = re.compile(r":?\s*Sportsnet\+?\s*\d*\s*$|\bET\b|\bstart:|\bstop:", re.I)
WEEKDAY = re.compile(r"\b(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun)(?:day|sday|nesday|rsday|urday)?\b(?=,|\s+\d)\s*,?", re.I)
WEEKDAY_NAME = re.compile(r"\b(?P<w>Mon|Tue|Wed|Thu|Fri|Sat|Sun)(?:day|sday|nesday|rsday|urday)?\b(?=,|\s+\d)", re.I)
EMPTY_BRACKETS = re.compile(r"\(\s*\)")
SPACES = re.compile(r"\s{2,}")
SHORT_WORD = re.compile(r"\b(?!(?:Vs|V|Of|The|And|At|In|On)\b)[A-Za-z]{2,3}\b")
VERSUS = re.compile(r"\b(Vs\.?|V)\b")
WORD_START = re.compile(r"(?<![\w'’])[^\W\d_]")

Span = Tuple[int, int]


def parse(name: str, now: datetime, default_zone: str = "Europe/London", hours: float = 3) -> Optional[Event]:
    """Reads one channel name. Returns None when the name holds no event (a placeholder such as "No Event")."""
    if not name or not name.strip() or PLACEHOLDER.search(name):
        return None
    now = now.astimezone(timezone.utc)
    start: Optional[datetime] = None
    end: Optional[datetime] = None
    used: List[Span] = []

    stamps = list(STAMP.finditer(name))
    if stamps:
        start = _stamp_time(stamps[0])
        used.append(stamps[0].span())
        if len(stamps) > 1:
            end = _stamp_time(stamps[1])
            used.append(stamps[1].span())
    else:
        eastern = bool(EASTERN.search(name)) or "sportsnet" in name.lower()
        zone = _zone("America/New_York") if eastern else None
        zone = zone or _zone(default_zone) or timezone.utc
        day, date_span = _calendar_date(name, now)
        clock, time_span = _clock_time(name, date_span)
        if time_span:
            used.append(time_span)
        if date_span:
            used.append(date_span)

        # A weekday but no date ("SAT 5:45 PM ET"): the next such day, today included
        if day is None:
            wd = WEEKDAY_NAME.search(name)
            if wd:
                today = now.astimezone(zone).date()
                target = WEEKDAYS.index(wd.group("w")[:3].lower())
                day = today + timedelta(days=(target - today.weekday()) % 7)

        if clock is not None:
            d = day or now.astimezone(zone).date()
            start = datetime(d.year, d.month, d.day, clock[0], clock[1], tzinfo=zone).astimezone(timezone.utc)
        elif day is not None:
            # A day but no time: the whole day
            start = datetime(day.year, day.month, day.day, tzinfo=zone).astimezone(timezone.utc)
            end = start + timedelta(days=1)

    # Weekdays that belong to a date or time ("SAT 5:45 PM", "Tue 29th Dec", "Thursday, 24 December") go too
    for w in WEEKDAY.finditer(name):
        if not any(w.start() < u[1] and u[0] < w.end() for u in used):
            used.append(w.span())

    title = _clean_title(name, used)
    if not title:
        return None
    if start is not None and end is None:
        end = start + timedelta(hours=hours)
    return Event(title, start, end)


def status(event: Event, now: datetime) -> str:
    """live, upcoming, ended, or unknown when the name gives no time."""
    if event.start is None:
        return "unknown"
    if now < event.start:
        return "upcoming"
    if event.end is not None and now >= event.end:
        return "ended"
    return "live"


def _zone(name: str):
    try:
        return ZoneInfo(name)
    except Exception:
        return None


def _stamp_time(m: re.Match) -> Optional[datetime]:
    try:
        y, mo, d, h, mi = (int(g) for g in m.groups())
        return datetime(y, mo, d, h, mi, tzinfo=timezone.utc)
    except ValueError:
        return None


def _clock_time(name: str, date_span: Optional[Span] = None) -> Tuple[Optional[Tuple[int, int]], Optional[Span]]:
    """"8:00 PM", "8:00PM", "9.07 PM", "6 PM", "07:30AM", "16:15 pm"; 24-hour "14:30" after a year; or a bare
    24-hour "20:00" or "15.00" that isn't part of the date."""
    m = TWELVE_HOUR.search(name)
    if m:
        hour = int(m.group("h"))
        minute = int(m.group("mi")) if m.group("mi") else 0
        if minute > 59 or not 1 <= hour <= 23:
            return None, None
        # "16:15 pm": a 24-hour time with a needless am/pm
        if hour > 12:
            return (hour, minute), m.span()
        hour = hour % 12 + (12 if m.group("ap").upper() == "PM" else 0)
        return (hour, minute), m.span()
    m = TWENTY_FOUR_HOUR.search(name)
    if m:
        return (int(m.group("h")), int(m.group("mi"))), m.span()
    for m in LOOSE_TWENTY_FOUR_HOUR.finditer(name):
        if date_span and m.start() < date_span[1] and date_span[0] < m.end():
            continue
        minute = int(m.group("mi"))
        # "12.29" is more likely a date than a time: with a dot, only times on the five minutes count
        if m.group("sep") == "." and minute % 5:
            continue
        return (int(m.group("h")), minute), m.span()
    return None, None


def _month(text: str) -> Optional[int]:
    if len(text) < 3:
        return None
    try:
        return MONTHS.index(text[:3].lower()) + 1
    except ValueError:
        return None


def _calendar_date(name: str, now: datetime) -> Tuple[Optional[date], Optional[Span]]:
    """"12.18" (after "(" or "|", not a time), "Dec 23", "(DEC 24)", "29th Dec", "10 January 2026"."""
    year = None
    m = DAY_MONTH_YEAR.search(name)
    if m and _month(m.group("mo")):
        day, month, year = int(m.group("d")), _month(m.group("mo")), int(m.group("y"))
    else:
        m = NUMERIC_DATE.search(name)
        if m:
            month, day = int(m.group("mo")), int(m.group("d"))
        else:
            m = MONTH_DAY.search(name)
            if not (m and _month(m.group("mo"))):
                m = DAY_MONTH.search(name)
                if not (m and _month(m.group("mo"))):
                    return None, None
            month, day = _month(m.group("mo")), int(m.group("d"))

    if not 1 <= month <= 12 or not 1 <= day <= 31:
        return None, None

    # No year: this year, unless that's more than two months ahead (a stale name from earlier in the year,
    # which providers leave up for months) or more than ten months past (early next year's fixture)
    y = year or now.year
    if year is None:
        safe = date(y, month, min(day, calendar.monthrange(y, month)[1]))
        days = (safe - now.date()).days
        if days > 60:
            y -= 1
        elif days < -300:
            y += 1
    if day > calendar.monthrange(y, month)[1]:
        return None, None
    return date(y, month, day), m.span()


def _clean_title(name: str, used: List[Span]) -> str:
    """The event alone: no channel label ("PPV 07 |"), no time, date, zone or "start:" stamps."""
    text = name
    for a, b in sorted(used, reverse=True):
        text = text[:a] + " " + text[b:]
    text = CHANNEL_LABEL.sub("", text, count=1)
    text = LEFTOVERS.sub(" ", text)
    text = EMPTY_BRACKETS.sub(" ", text)
    parts = [SPACES.sub(" ", p.strip()).strip(" :-@,") for p in re.split(r"[|•]", text)]
    title = _unpaired(" · ".join(p for p in parts if p))
    # ALL CAPITALS reads as shouting: give it ordinary capitals ("DEMOOR VS. ARLOVSKI" -> "Demoor vs. Arlovski")
    if any(c.isalpha() for c in title) and not any(c.islower() for c in title):
        original = title
        title = WORD_START.sub(lambda m: m.group().upper(), title.lower())
        # Short words were abbreviations (UFC, BJJ, WWE, FC): put their capitals back
        title = SHORT_WORD.sub(lambda m: original[m.start():m.end()], title)
        title = VERSUS.sub(lambda m: m.group().lower(), title)
    return title.strip()


def _unpaired(text: str) -> str:
    """Drops brackets left without a partner once the time and date are taken out: "(12.18 8:00 PM ET)" leaves ")"."""
    keep = [True] * len(text)
    stack: List[int] = []
    for i, c in enumerate(text):
        if c == "(":
            stack.append(i)
        elif c == ")":
            if stack:
                stack.pop()
            else:
                keep[i] = False
    for i in stack:
        keep[i] = False
    result = "".join(c for i, c in enumerate(text) if keep[i])
    return SPACES.sub(" ", result).strip(" :-·")
