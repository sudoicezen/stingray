"""Stingray Line-up's matching: which provider streams are which network and feed (East or West), which guide entry
fits each, and what to create or change. Pure Python with no Dispatcharr imports, so it can be tested on its own.

Matching is exact on a folded name ("US: HBO 2 (East) (H)" and "hbo2.us" both fold to "hbo2", an alias of HBO Hits),
never fuzzy, so a channel is never filled with the wrong network. A stream whose name and the provider's own guide id
disagree (one says HBO, the other Cinemax; one says East, the other West) is left out and listed as doubtful.
"""

from __future__ import annotations

import json
import os
import re
import unicodedata
from dataclasses import dataclass, field
from typing import Dict, Iterable, List, Optional, Tuple

CATALOGUE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "catalogue.json")

# Tags providers put in names: quality, source letters, feed markers, country prefixes
_PAREN = re.compile(r"[\(\[]\s*([^\)\]]{0,24})\s*[\)\]]")
_PREFIX = re.compile(r"^\s*(?:\(?\s*(?:USA|U\.S\.|US)\b\s*\)?\s*[:|\-]?\s*)+", re.I)
_QUALITY = re.compile(r"\b(?:FHD|UHD|4K|HD|SD|HEVC|H265|1080P?|720P?|60FPS|50FPS|BACKUP|ALT|VIP|RAW)\b", re.I)
_WEST = re.compile(r"\b(?:WEST|PACIFIC|PAC)\b", re.I)
_EAST = re.compile(r"\bEAST\b", re.I)
_LOOSE_TAIL = re.compile(r"(?:channel|network|television|tv)$")
ADULT_GROUP = re.compile(r"xxx|adult|porn|18\+", re.I)


def fold(text: str) -> str:
    """A name reduced to letters and digits: accents dropped, "+" as "plus", "&" as "and". "MGM+ Hits" -> "mgmplushits"."""
    text = unicodedata.normalize("NFKD", text or "").encode("ascii", "ignore").decode("ascii").lower()
    text = text.replace("+", "plus").replace("&", "and")
    return re.sub(r"[^a-z0-9]", "", text)


def loose(key: str) -> str:
    """The folded name without a trailing "channel", "network" or "tv" ("discoverychannel" -> "discovery")."""
    shorter = _LOOSE_TAIL.sub("", key)
    return shorter if len(shorter) >= 3 else key


def read_name(name: str) -> Tuple[str, str, str]:
    """A stream name's network key, feed ("east", "west"), and key with any "West" left in (for networks named after
    a place, such as FanDuel Sports West). "(US) (H) HBO West" -> ("hbo", "west", "hbowest")."""
    text = name or ""
    feed = "east"
    tags = [t.strip() for t in _PAREN.findall(text)]
    if _WEST.search(text) or any(t.upper() in ("W", "WEST", "PACIFIC") for t in tags):
        feed = "west"
    # Drop bracketed tags (quality, source letters, feeds) but keep bracketed words that belong to the name, such as
    # "(TMC)" in "The Movie Channel (TMC)": a tag is short or a known marker
    def keep(m: re.Match) -> str:
        inner = m.group(1).strip()
        if len(inner) <= 3 or _QUALITY.fullmatch(inner) or _WEST.fullmatch(inner) or _EAST.fullmatch(inner) or inner.upper() in ("US", "USA"):
            return " "
        return " " + inner + " "

    text = _PREFIX.sub("", text)
    text = _PAREN.sub(keep, text)
    text = _PREFIX.sub("", text)
    whole = fold(_QUALITY.sub(" ", _EAST.sub(" ", text)))
    text = _WEST.sub(" ", text)
    text = _EAST.sub(" ", text)
    text = _QUALITY.sub(" ", text)
    return fold(text), feed, whole


def read_guide_id(tvg_id: str) -> Tuple[str, str, str]:
    """A provider guide id's network key and feed. "hbowest.us" -> ("hbo", "west"); "HBO.West.us2@es_all" -> ("hbo",
    "west"); "showtime.us+3h" -> ("showtime", "west"); "starzkids&family.us+3h" -> ("starzkidsandfamily", "west").
    Ids that don't name a network (numbers, "I548.20622...") give ("", "")."""
    t = (tvg_id or "").strip()
    if not t or re.fullmatch(r"[\d.]+", t) or "schedulesdirect" in t.lower():
        return "", "", ""
    low = t.lower()
    feed = "west" if re.search(r"\+3h|west|pacific", low.replace("westerns", "").replace("western", "")) else "east"
    low = re.sub(r"^git-iptv-", "", low)
    low = low.split("@", 1)[0]
    low = re.sub(r"\+\d+h$", "", low)
    low = re.sub(r"\.(us\d?|usa)$", "", low)
    low = re.sub(r"\((pacific|west|east)\)", "", low)
    key = fold(low)
    key = re.sub(r"(hd)$", "", key)
    whole = re.sub(r"east$", "", key)
    if feed == "west":
        key = re.sub(r"(west|pacific)$", "", key)
    key = re.sub(r"east$", "", key)
    return key, feed, whole


@dataclass
class Network:
    name: str
    category: str
    number: int
    keys: List[str]
    guide_names: List[str]
    west: bool


@dataclass
class Catalogue:
    networks: List[Network]
    categories: List[dict]
    west_offset: Dict[str, int]
    by_key: Dict[str, Network] = field(default_factory=dict)

    def find(self, key: str) -> Optional[Network]:
        if not key:
            return None
        return self.by_key.get(key) or self.by_key.get(loose(key))


def load_catalogue(path: str = CATALOGUE) -> Catalogue:
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    networks = []
    by_key: Dict[str, Network] = {}
    for n in data["networks"]:
        names = [n["name"]] + list(n.get("aliases", []))
        # Regional sports networks go by several forms: "FanDuel Sports Network Florida", "FanDuel Florida", the
        # earlier "Bally Sports Florida"
        if n["name"].startswith("FanDuel Sports ") and n["category"] == "Regional Sports":
            place = n["name"][len("FanDuel Sports "):]
            names += [f"FanDuel Sports Network {place}", f"FanDuel {place}", f"FDSN {place}", f"Bally Sports {place}"]
        keys = []
        for nm in names:
            for k in (fold(nm), loose(fold(nm))):
                if k and k not in keys:
                    keys.append(k)
        net = Network(n["name"], n["category"], int(n["number"]), keys, list(n.get("guide", [])) or [n["name"]], bool(n.get("west")))
        networks.append(net)
        for k in keys:
            by_key.setdefault(k, net)
    offset = data.get("west_offset", 500)
    offsets = {k: int(v) for k, v in offset.items()} if isinstance(offset, dict) else {"default": int(offset)}
    return Catalogue(networks, data["categories"], offsets, by_key)


def west_offset(cat: Catalogue, category: str) -> int:
    return cat.west_offset.get(category, cat.west_offset.get("default", 500))


@dataclass
class Stream:
    id: int
    name: str
    tvg_id: str = ""
    group: str = ""


@dataclass
class Matches:
    feeds: Dict[Tuple[str, str], List[Stream]] = field(default_factory=dict)  # (network name, feed) -> streams
    doubtful: List[Tuple[Stream, str]] = field(default_factory=list)


def _quality_rank(name: str) -> int:
    n = name.upper()
    if re.search(r"\b(FHD|UHD|4K|1080)", n):
        return 0
    if re.search(r"\bHD\b|\(H\)|720", n):
        return 1
    if re.search(r"\bSD\b|\(S\)", n):
        return 3
    return 2


def match_streams(streams: Iterable[Stream], cat: Catalogue) -> Matches:
    """Every stream that is a catalogue network, by feed; streams whose name and guide id disagree are doubtful."""
    out = Matches()
    for s in streams:
        if ADULT_GROUP.search(s.group or ""):
            continue
        name_key, name_feed, name_whole = read_name(s.name)
        id_key, id_feed, id_whole = read_guide_id(s.tvg_id)
        # A network named after a place ("FanDuel Sports West", "...Southwest"): the whole name first
        placed = cat.find(name_whole)
        if placed is not None and "west" in fold(placed.name):
            name_key, name_feed = name_whole, "east"
        placed = cat.find(id_whole)
        if placed is not None and "west" in fold(placed.name):
            id_key, id_feed = id_whole, "east"
        by_name = cat.find(name_key)
        by_id = cat.find(id_key)
        net = by_name or by_id
        if net is None:
            continue
        if by_name and by_id and by_name is not by_id:
            out.doubtful.append((s, f"its name says {by_name.name}, its guide id says {by_id.name}"))
            continue
        feed = name_feed if by_name else id_feed
        if by_name and id_key and by_id is by_name and name_feed != id_feed:
            out.doubtful.append((s, f"its name says the {name_feed} feed, its guide id the {id_feed} feed"))
            continue
        if feed == "west" and not net.west:
            # A West copy of a network the catalogue keeps East-only: not used, so it can't land on the East channel
            continue
        out.feeds.setdefault((net.name, feed), []).append(s)
    for k in out.feeds:
        out.feeds[k].sort(key=lambda s: (_quality_rank(s.name), s.name.casefold()))
    return out


@dataclass
class GuideEntry:
    id: int
    name: str
    tvg_id: str
    source: str
    source_type: str = ""


def is_us_entry(e: GuideEntry) -> bool:
    if e.source_type == "schedules_direct":
        return True
    t = (e.tvg_id or "").lower()
    return bool(re.search(r"\.us\d?($|@|\+)", t) or re.search(r"\)\.us$", t))


def _entry_feed(e: GuideEntry) -> str:
    text = f"{e.name} {e.tvg_id}"
    low = text.lower().replace("westerns", "").replace("western", "")
    return "west" if re.search(r"pacific|\bwest\b|west\.us|\+3h|\+3\b", low) else "east"


def choose_guide(net: Network, feed: str, entries: List[GuideEntry], streams: List[Stream]) -> Optional[GuideEntry]:
    """The guide entry for a network's feed: by name in Schedules Direct first (its station names are exact), then
    the guide id the provider gives most of the feed's streams, then by name in any other US guide."""
    us = [e for e in entries if is_us_entry(e)]
    wanted = {fold(n) for n in net.guide_names} | set(net.keys)

    def name_ok(e: GuideEntry) -> bool:
        key, _, _ = read_name(re.sub(r"\(pacific\)|\+3\b", " ", e.name, flags=re.I))
        return (key in wanted or loose(key) in wanted) and _entry_feed(e) == feed

    sd = [e for e in us if e.source_type == "schedules_direct" and name_ok(e)]
    if sd:
        return sorted(sd, key=lambda e: (" hd" in e.name.lower(), e.name))[0]
    counts: Dict[str, int] = {}
    for s in streams:
        if s.tvg_id:
            counts[s.tvg_id] = counts.get(s.tvg_id, 0) + 1
    by_tvg = {e.tvg_id: e for e in us}
    for tvg, _ in sorted(counts.items(), key=lambda kv: -kv[1]):
        e = by_tvg.get(tvg)
        if e and _entry_feed(e) == feed:
            return e
    others = [e for e in us if name_ok(e)]
    return sorted(others, key=lambda e: (" hd" in e.name.lower(), e.name))[0] if others else None


def channel_name(net: Network, feed: str) -> str:
    return net.name + (" (West)" if feed == "west" else "")


def group_name(net: Network, feed: str) -> str:
    if feed != "west":
        return net.category
    return "Premium (West)" if net.category == "Movies & Premium" else net.category + " (West)"


def number_for(net: Network, feed: str, cat: Catalogue) -> int:
    return net.number + (west_offset(cat, net.category) if feed == "west" else 0)


# ---- planning --------------------------------------------------------------------------------------------------


@dataclass
class Existing:
    id: int
    name: str
    number: Optional[float]
    group: str
    streams: List[int]
    guide: Optional[int]


@dataclass
class Change:
    network: str
    feed: str
    channel_id: Optional[int]  # None: a new channel
    name: str
    number: int
    group: str
    add_streams: List[int]
    guide: Optional[GuideEntry]
    rename_from: str = ""
    renumber_from: Optional[float] = None
    set_guide: bool = False

    @property
    def is_new(self) -> bool:
        return self.channel_id is None

    @property
    def does_something(self) -> bool:
        return self.is_new or bool(self.add_streams) or bool(self.rename_from) or self.renumber_from is not None or self.set_guide


@dataclass
class Plan:
    changes: List[Change]
    not_offered: List[str]
    doubtful: List[Tuple[Stream, str]]
    duplicates: List[str]


def _band(cat: Catalogue, category: str, feed: str) -> Tuple[int, int]:
    starts = sorted(c["from"] for c in cat.categories)
    start = next(c["from"] for c in cat.categories if c["name"] == category)
    later = [s for s in starts if s > start]
    end = later[0] if later else start + 100
    offset = west_offset(cat, category) if feed == "west" else 0
    return start + offset, end + offset


def existing_network(ch: Existing, cat: Catalogue, feed_of_stream: Dict[int, Tuple[str, str]]) -> Optional[Tuple[str, str]]:
    """Which network and feed a channel already is: by the streams it has, else by its name."""
    votes: Dict[Tuple[str, str], int] = {}
    for sid in ch.streams:
        nf = feed_of_stream.get(sid)
        if nf:
            votes[nf] = votes.get(nf, 0) + 1
    if votes:
        return max(votes.items(), key=lambda kv: kv[1])[0]
    key, feed, whole = read_name(ch.name)
    placed = cat.find(whole)
    if placed is not None and "west" in fold(placed.name):
        return placed.name, "east"
    net = cat.find(key)
    if net is None:
        return None
    return net.name, feed


def plan(cat: Catalogue, categories: List[str], west_feeds: str, skip: List[str], matches: Matches,
         existing: List[Existing], entries: List[GuideEntry], update_existing: bool = True,
         renumber_existing: bool = False, replace_guides: bool = False, prefer_sd: bool = False,
         pinned: Optional[set] = None) -> Plan:
    """prefer_sd: move a channel whose guide isn't from Schedules Direct to Schedules Direct when it has the network.
    pinned: channel ids whose guide was chosen by hand; their guides are never changed."""
    pinned = pinned or set()
    source_of = {e.id: e.source_type for e in entries}
    skip_keys = {fold(s) for s in skip if s.strip()}
    nets = [n for n in cat.networks if n.category in categories and fold(n.name) not in skip_keys]
    feed_of_stream = {s.id: k for k, streams in matches.feeds.items() for s in streams}
    taken = {int(c.number) for c in existing if c.number is not None}
    by_network: Dict[Tuple[str, str], Existing] = {}
    duplicates = []
    for ch in sorted(existing, key=lambda c: (c.number is None, c.number or 0)):
        nf = existing_network(ch, cat, feed_of_stream)
        if nf is None:
            continue
        if nf in by_network:
            kept, other = by_network[nf], ch
            canonical = fold(nf[0] + (" (West)" if nf[1] == "west" else ""))
            # Keep the channel already using the network's current name
            if fold(other.name) == canonical and fold(kept.name) != canonical:
                kept, other = other, kept
            by_network[nf] = kept
            duplicates.append(f"{other.name} ({int(other.number) if other.number is not None else '-'}) is also {nf[0]}"
                              + (" West" if nf[1] == "west" else "") + f"; kept {kept.name} ({int(kept.number) if kept.number is not None else '-'})")
            continue
        by_network[nf] = ch

    changes: List[Change] = []
    not_offered = []
    for net in nets:
        wants_west = net.west and (west_feeds == "all" or (west_feeds == "premium" and net.category == "Movies & Premium"))
        for feed in (("east", "west") if wants_west else ("east",)):
            streams = matches.feeds.get((net.name, feed), [])
            ch = by_network.get((net.name, feed))
            if not streams and ch is None:
                if feed == "east":
                    not_offered.append(net.name)
                continue
            want_number = number_for(net, feed, cat)
            want_name = channel_name(net, feed)
            guide = choose_guide(net, feed, entries, streams)
            if ch is None:
                number = want_number
                if number in taken:
                    lo, hi = _band(cat, net.category, feed)
                    number = next((n for n in range(max(lo, want_number), hi) if n not in taken), None) \
                        or next((n for n in range(lo, hi) if n not in taken), None)
                    if number is None:
                        continue
                taken.add(number)
                changes.append(Change(net.name, feed, None, want_name, number, group_name(net, feed),
                                      [s.id for s in streams], guide, set_guide=guide is not None))
                continue
            if not update_existing:
                continue
            have = set(ch.streams)
            add = [s.id for s in streams if s.id not in have]
            rename = ch.name if fold(ch.name) != fold(want_name) and (net.name, feed) == existing_network(
                Existing(ch.id, ch.name, ch.number, ch.group, [], None), cat, {}) else ""
            renumber = None
            number = int(ch.number) if ch.number is not None else want_number
            if renumber_existing and ch.number is not None and int(ch.number) != want_number and want_number not in taken:
                renumber, number = ch.number, want_number
                taken.discard(int(ch.number))
                taken.add(want_number)
            upgrade = (prefer_sd and guide is not None and guide.source_type == "schedules_direct"
                       and ch.guide is not None and source_of.get(ch.guide) != "schedules_direct")
            set_guide = guide is not None and ch.id not in pinned and ch.guide != guide.id and (
                ch.guide is None or replace_guides or upgrade)
            changes.append(Change(net.name, feed, ch.id, want_name if rename else ch.name, number, ch.group, add,
                                  guide if set_guide else None, rename_from=rename, renumber_from=renumber,
                                  set_guide=set_guide))
    return Plan([c for c in changes if c.does_something], not_offered, matches.doubtful, duplicates)


def report(p: Plan, limit: int = 200) -> str:
    new = [c for c in p.changes if c.is_new]
    tidy = [c for c in p.changes if not c.is_new]
    lines = [f"{len(new)} new channels, {len(tidy)} channels tidied."]
    if new:
        lines.append("")
        lines.append("New:")
        for c in sorted(new, key=lambda c: c.number)[:limit]:
            lines.append(f"  {c.number} {c.name}  ({len(c.add_streams)} copies, guide: {c.guide.name if c.guide else 'none found'})")
    if tidy:
        lines.append("")
        lines.append("Tidied:")
        for c in sorted(tidy, key=lambda c: c.number)[:limit]:
            what = []
            if c.rename_from:
                what.append(f"renamed from {c.rename_from}")
            if c.renumber_from is not None:
                what.append(f"moved from {int(c.renumber_from)}")
            if c.add_streams:
                what.append(f"{len(c.add_streams)} more copies")
            if c.set_guide and c.guide:
                what.append(f"guide: {c.guide.name}")
            lines.append(f"  {c.number} {c.name}: " + ", ".join(what))
    if p.not_offered:
        lines.append("")
        lines.append("Your provider doesn't seem to offer: " + ", ".join(p.not_offered))
    if p.doubtful:
        lines.append("")
        lines.append("Left out (name and guide id disagree):")
        for s, why in p.doubtful[:50]:
            lines.append(f"  {s.name}: {why}")
    if p.duplicates:
        lines.append("")
        lines.append("Channels that are the same network as another:")
        lines.extend("  " + d for d in p.duplicates[:50])
    return "\n".join(lines)


# ---- ordering copies by measured quality ------------------------------------------------------------------------
#
# Dispatcharr keeps what it learned about each copy in Stream.stream_stats: Dispatcharr writes it while a copy plays
# ("resolution" like "1920x1080", "source_fps", "ffmpeg_output_bitrate"), and IPTV Checker writes it for every copy it
# tests (also "width", "height", a bitrate), writing exactly {} for a copy it found dead. None means never tested.


def _int(value) -> int:
    if isinstance(value, bool):
        return 0
    try:
        return int(float(value))
    except (TypeError, ValueError):
        return 0


def stats_height(stats) -> int:
    """The picture height a copy's stats give, or 0."""
    if not isinstance(stats, dict):
        return 0
    height = _int(stats.get("height"))
    if height > 0:
        return height
    resolution = stats.get("resolution")
    if isinstance(resolution, str) and "x" in resolution.lower():
        return _int(resolution.lower().split("x")[1])
    return 0


def stats_dead(stats) -> bool:
    """Positive evidence a copy is dead: IPTV Checker's empty record, or a zero width or height."""
    if not isinstance(stats, dict):
        return False
    if not stats:
        return True
    if "width" in stats and "height" in stats and (_int(stats.get("width")) == 0 or _int(stats.get("height")) == 0):
        return True
    resolution = stats.get("resolution")
    if isinstance(resolution, str) and resolution.lower().replace(" ", "") in ("0x0",):
        return True
    return False


def stats_bitrate(stats) -> int:
    if not isinstance(stats, dict):
        return 0
    for key in ("video_bitrate", "bitrate", "ffprobe_bitrate", "ffmpeg_output_bitrate"):
        value = _int(stats.get(key))
        if value > 0:
            return value
    return 0


# A copy claiming HD or better but carrying less video than this is a still slate ("back soon"), not a picture
PLACEHOLDER_KBPS = 300
# The copy now first keeps its place unless another beats its bitrate by more than this (same picture otherwise)
CLEAR_BITRATE_GAIN = 0.20


def is_placeholder(stats) -> bool:
    """A copy that reports 720p or more but carries almost no video: a looping card, not the channel."""
    if not isinstance(stats, dict):
        return False
    bitrate = stats_bitrate(stats)
    return stats_height(stats) >= 720 and 0 < bitrate < PLACEHOLDER_KBPS


def copy_rank(stats, position: int) -> tuple:
    """Sort key for one copy (lower first): working copies with a known picture by height, frame rate and bitrate (in
    steps of 500 kbps, so small differences don't shuffle copies), then untested copies in their current order, then
    copies with stats but no picture size and placeholder slates, then dead copies. Ties keep the current order."""
    if stats_dead(stats):
        return (3, 0, 0, 0, position)
    if not isinstance(stats, dict):
        return (1, 0, 0, 0, position)
    height = stats_height(stats)
    if height <= 0 or is_placeholder(stats):
        return (2, 0, 0, 0, position)
    fps = round(float(stats.get("source_fps") or 0))
    # 50 and 60 fps beat 25 and 30; the exact number matters less than the picture
    fps_band = 1 if fps >= 48 else 0
    return (0, -height, -fps_band, -(stats_bitrate(stats) // 500), position)


def clearly_better(new, old) -> bool:
    """Whether copy stats `new` clearly beat `old`: a taller picture, a smoother frame rate, or over 20% more bitrate
    with the same picture. Small differences don't move the copy people are used to."""
    rank_new, rank_old = copy_rank(new, 0), copy_rank(old, 0)
    if rank_new[0] != rank_old[0]:
        return rank_new[0] < rank_old[0]
    if rank_new[0] != 0:
        return False
    if rank_new[1] != rank_old[1] or rank_new[2] != rank_old[2]:
        return rank_new[1:3] < rank_old[1:3]
    old_rate = stats_bitrate(old)
    return old_rate > 0 and stats_bitrate(new) > old_rate * (1 + CLEAR_BITRATE_GAIN)


def keep_bad_last(order: List[int], bad: Iterable[int]) -> List[int]:
    """The sort's order with sources Stingray Scanner confirmed bad (they failed in front of viewers and again on
    a re-test) moved to the end, keeping everything else's order, so a quality sort never promotes one back."""
    bad = set(bad)
    return [sid for sid in order if sid not in bad] + [sid for sid in order if sid in bad]


def sorted_copies(copies: List[Tuple[int, object]]) -> List[int]:
    """Copies [(stream id, stats)] in their current order, as the order they should be in. Until every copy of the
    channel has been measured, only dead copies move (to the end): an untested copy may be the best one. The copy now
    first stays first unless the best one is clearly better (see clearly_better)."""
    if any(not isinstance(stats, dict) for _, stats in copies):
        return [sid for sid, st in copies if not stats_dead(st)] + [sid for sid, st in copies if stats_dead(st)]
    ranked = sorted(((copy_rank(stats, i), sid, stats) for i, (sid, stats) in enumerate(copies)), key=lambda x: x[0])
    order = [sid for _, sid, _ in ranked]
    first_id, first_stats = copies[0]
    best_id, best_stats = ranked[0][1], ranked[0][2]
    if best_id != first_id and copy_rank(first_stats, 0)[0] == 0 and not clearly_better(best_stats, first_stats):
        order.remove(first_id)
        order.insert(0, first_id)
    return order
