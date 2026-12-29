"""Tests for what Stingray Events decides and the guide it writes. Run: python3 -m unittest discover -s tests"""

import os
import sys
import unittest
import xml.etree.ElementTree as ET
from datetime import datetime, timedelta, timezone

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "stingray_events"))
import stingray_events_core as core  # noqa: E402

NOW = datetime(2026, 12, 24, 23, 0, tzinfo=timezone.utc)
CHANNELS = [
    {"id": 1, "number": 2000.0, "uuid": "a", "name": "LMP 05 | 8.10 PM ET | Venados vs Yaquis"},
    {"id": 2, "number": 2001.0, "uuid": "b", "name": "RallyTV 49 | No Event"},
    {"id": 3, "number": 2002.0, "uuid": "c", "name": "PPV 07 |  EVENTS 02: DEMOOR VS. ARLOVSKI (12.18 8:00 PM ET)"},
    {"id": 4, "number": 2003.0, "uuid": "d", "name": "Boxing 8: Jake Paul vs Anthony Joshua"},
    {"id": 5, "number": 2004.0, "uuid": "e", "name": "LMP 15 | 8.10 PM ET | Venados vs Yaquis"},
    {"id": 6, "number": 2005.0, "uuid": "f", "name": "PPV 01: Jake Paul vs. Doumbe (12.24 5:00PM ET)"},
]


def by_id(rows):
    return {r.id: r for r in rows}


class PlanTests(unittest.TestCase):
    def test_defaults(self):
        rows = by_id(core.plan(CHANNELS, NOW, {}))
        self.assertFalse(rows[1].hide)                 # coming up
        self.assertTrue(rows[2].hide)                  # placeholder
        self.assertEqual("no event", rows[2].reason)
        self.assertTrue(rows[3].hide)                  # finished days ago
        self.assertFalse(rows[4].hide)                 # no time: shown by default
        self.assertTrue(rows[5].hide)                  # same event, same time, higher number
        self.assertIn("2000", rows[5].reason)
        self.assertFalse(rows[6].hide)                 # 22:00-01:00 UTC: on now
        self.assertEqual("live", rows[6].state)

    def test_settings_turn_things_off(self):
        rows = by_id(core.plan(CHANNELS, NOW, {"hide_placeholders": False, "hide_ended_after_hours": -1,
                                               "hide_duplicates": "false", "hide_unknown": True}))
        self.assertFalse(rows[2].hide)
        self.assertFalse(rows[3].hide)
        self.assertFalse(rows[5].hide)
        self.assertTrue(rows[4].hide)

    def test_grace_after_the_end(self):
        late = NOW + timedelta(hours=3)  # the Paul fight ended at 01:00, an hour before
        self.assertFalse(by_id(core.plan(CHANNELS, late, {}))[6].hide)
        self.assertTrue(by_id(core.plan(CHANNELS, late, {"hide_ended_after_hours": 0}))[6].hide)

    def test_groups_setting_accepts_text_or_list(self):
        self.assertEqual(["PPV", "Events"], core.setting_list({"g": "PPV, Events"}, "g"))
        self.assertEqual(["PPV"], core.setting_list({"g": ["PPV", ""]}, "g"))


class GuideTests(unittest.TestCase):
    def setUp(self):
        self.rows = core.plan(CHANNELS, NOW, {})
        self.tv = ET.fromstring(core.build_xmltv(self.rows, NOW))

    def programmes(self, guide_id):
        return [(p.get("start"), p.get("stop"), p.findtext("title")) for p in self.tv.iter("programme") if p.get("channel") == guide_id]

    def test_every_channel_is_listed(self):
        self.assertEqual(6, len(self.tv.findall("channel")))
        self.assertEqual("Venados vs Yaquis", self.tv.find("channel[@id='stingray-events.a']/display-name").text)

    def test_coming_up_event_ended(self):
        progs = self.programmes("stingray-events.a")
        self.assertEqual([t for _, _, t in progs], ["Coming up: Venados vs Yaquis", "Venados vs Yaquis", "Ended: Venados vs Yaquis"])
        self.assertEqual(("20261225011000 +0000", "20261225041000 +0000"), progs[1][:2])

    def test_only_the_event_is_marked_pay_per_view(self):
        cats = [(p.findtext("title"), [c.text for c in p.findall("category")])
                for p in self.tv.iter("programme") if p.get("channel") == "stingray-events.a"]
        self.assertEqual([["Event placeholder"], ["Sports", "Pay-per-view"], ["Event placeholder"]], [c for _, c in cats])
        for p in self.tv.iter("programme"):
            if p.get("channel") == "stingray-events.b":
                self.assertEqual(["Event placeholder"], [c.text for c in p.findall("category")])

    def test_programmes_are_contiguous_and_inside_the_window(self):
        begin, finish = core.window(NOW)
        for r in self.rows:
            progs = self.programmes(r.guide_id)
            self.assertTrue(progs, r.name)
            self.assertEqual(core._stamp(begin), progs[0][0])
            self.assertEqual(core._stamp(finish), progs[-1][1])
            for a, b in zip(progs, progs[1:]):
                self.assertEqual(a[1], b[0])

    def test_placeholder_and_unknown(self):
        self.assertEqual({"No event scheduled"}, {t for _, _, t in self.programmes("stingray-events.b")})
        self.assertEqual({"Time not listed: Jake Paul vs Anthony Joshua"}, {t for _, _, t in self.programmes("stingray-events.d")})

    def test_window_moves_in_six_hour_steps(self):
        self.assertEqual(core.window(NOW), core.window(NOW + timedelta(minutes=59)))
        self.assertEqual(core.build_xmltv(self.rows, NOW), core.build_xmltv(self.rows, NOW + timedelta(minutes=50)))

    def test_report(self):
        text = core.report(self.rows)
        self.assertTrue(text.startswith("6 channels: 1 live, 2 coming up"))
        self.assertIn("2001: HIDE (no event)", text)


if __name__ == "__main__":
    unittest.main()


class ShowBefore(unittest.TestCase):
    def test_events_far_ahead_wait(self):
        from datetime import datetime, timezone
        import stingray_events_core as core
        now = datetime(2026, 12, 27, 12, 0, tzinfo=timezone.utc)
        channels = [
            {"id": 1, "number": 1, "name": "ESPN+ 01: Drake vs. Bradley (2026 12 30 19:01:10)", "uuid": "a"},
            {"id": 2, "number": 2, "name": "ESPN+ 02: Bulls vs. Swarm (2026 12 27 19:01:15)", "uuid": "b"},
        ]
        rows = {r.id: r for r in core.plan(channels, now, {"show_before_hours": 24})}
        self.assertTrue(rows[1].hide)
        self.assertEqual(rows[1].reason, "later")
        self.assertFalse(rows[2].hide)
        rows = {r.id: r for r in core.plan(channels, now, {"show_before_hours": -1})}
        self.assertFalse(rows[1].hide)
