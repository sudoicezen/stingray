"""Tests for the event name reader, using real PPV channel names from an IPTV provider (December 2026).

Run from the dispatcharr folder:  python3 -m unittest discover -s tests
"""

import os
import sys
import unittest
from datetime import datetime, timedelta, timezone

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "stingray_events"))
import stingray_events_parser as p  # noqa: E402

NOW = datetime(2026, 12, 24, 23, 0, tzinfo=timezone.utc)


def P(name):
    return p.parse(name, NOW, "Europe/London")


def utc(month, day, hour, minute, year=2026):
    return datetime(year, month, day, hour, minute, tzinfo=timezone.utc)


class ParserTests(unittest.TestCase):
    def test_bare_twenty_four_hour_times(self):
        # Real names from December 2026; UK times, no date (so today)
        e = P("Scottish Cup 3: Celtic vs Hibernian 15.00")
        self.assertEqual(utc(12, 24, 15, 0), e.start)
        self.assertEqual("Celtic vs Hibernian", e.title)
        e = P("Scottish Cup 6: 20:00 Buckie Thistle vs Dundee United")
        self.assertEqual(utc(12, 24, 20, 0), e.start)
        self.assertEqual("Buckie Thistle vs Dundee United", e.title)
        self.assertEqual(utc(12, 24, 16, 15), P("Scottish Cup 7: 16.15 Dundee United vs Ayr United").start)

    def test_dates_are_not_mistaken_for_times(self):
        e = P("VIX+ 01 | LIGAMX | Cruz Azul vs. Guadalajara | 9.07 PM ET | 12.13")
        self.assertEqual(2, e.start.hour)  # 9.07 PM Eastern, not 12:13
        self.assertIsNone(P("BOXING 01 : Paul v Doumbe").start)

    def test_placeholders_are_not_events(self):
        for name in ["WTA 21: No live court", "RallyTV 49 | No Event", "LIVE EVENT 25   NO EVENT",
                     "US (UFC 50) |  (2098 12 31 08:00:33)", "Serie A 10ⓧ: No Scheduled Event", "", "   "]:
            self.assertIsNone(P(name), name)

    def test_eastern_time_with_date_in_brackets(self):
        e = P("PPV 07 |  EVENTS 02: DEMOOR VS. ARLOVSKI (12.18 8:00 PM ET)")
        self.assertEqual("Events 02: Demoor vs. Arlovski", e.title)
        self.assertEqual(utc(12, 19, 1, 0), e.start)
        self.assertEqual(utc(12, 19, 4, 0), e.end)

    def test_eastern_time_then_date_after_a_bar(self):
        e = P("VIX+ 01 | LIGAMX | Cruz Azul vs. Guadalajara | 9.07 PM ET | 12.13")
        self.assertEqual("LIGAMX · Cruz Azul vs. Guadalajara", e.title)
        self.assertEqual(utc(12, 14, 2, 7), e.start)

    def test_eastern_time_today_without_a_date(self):
        e = P("LMP 05 | 8.10 PM ET | Venados vs Yaquis")
        self.assertEqual("Venados vs Yaquis", e.title)
        self.assertEqual(utc(12, 25, 1, 10), e.start)

    def test_a_weekday_means_the_next_such_day(self):
        e = P("PPV 02: HANEY VS. PARO • SAT 5:45 PM ET")
        self.assertEqual("Haney vs. Paro", e.title)
        self.assertEqual(utc(12, 26, 22, 45), e.start)

    def test_long_date_and_24_hour_time_in_the_default_zone(self):
        e = P("Football Event 05ⓧ: Turkiye, Turkiye Kupasi | Besiktas Istanbul vs. Eskisehirspor | Thursday, 24 December 2026 17:30")
        self.assertEqual("Turkiye, Turkiye Kupasi · Besiktas Istanbul vs. Eskisehirspor", e.title)
        self.assertEqual(utc(12, 24, 17, 30), e.start)

    def test_summer_time_in_the_default_zone(self):
        e = P("Football Event 05ⓧ: Arsenal vs. Chelsea | Saturday, 15 August 2026 17:30")
        self.assertEqual(utc(8, 15, 16, 30), e.start)

    def test_sportsnet_names_are_eastern(self):
        e = P("NBA: Utah vs New York @ Dec 23 7:30 PM :Sportsnet+  09")
        self.assertEqual("NBA: Utah vs New York", e.title)
        self.assertEqual(utc(12, 24, 0, 30), e.start)

    def test_day_with_suffix_and_month(self):
        e = P("PDC 14 | 2026/27 World Championships | Day 16   Evening Session   Board 2 | Tue 29th Dec 7:00PM")
        self.assertEqual("2026/27 World Championships · Day 16 Evening Session Board 2", e.title)
        self.assertEqual(utc(12, 29, 19, 0), e.start)

    def test_start_and_stop_stamps_are_utc(self):
        e = P("UFC event 02 : ZFN 05: INSU VS PEREIRA (ENGLISH DUBBING) start:2026 12 19 10:55:00 stop:2026 12 19 16:00:00")
        self.assertEqual("ZFN 05: Insu vs Pereira (English Dubbing)", e.title)
        self.assertEqual(utc(12, 19, 10, 55), e.start)
        self.assertEqual(utc(12, 19, 16, 0), e.end)

    def test_bracketed_stamp_is_utc(self):
        e = P("US (UFC INT 05) | UFC FIGHT NIGHT PREVIEW SHOW: ALLEN VS DUNCAN (2026 10 09 18:00:00)")
        self.assertEqual("UFC Fight Night Preview Show: Allen vs Duncan", e.title)
        self.assertEqual(utc(10, 9, 18, 0), e.start)
        self.assertEqual("ended", p.status(e, NOW))

    def test_time_and_month_name_in_brackets(self):
        e = P("PPV 01 | 07:30AM PAUL V DOUMBE (DEC 24)")
        self.assertEqual("Paul v Doumbe", e.title)
        self.assertEqual(utc(12, 24, 7, 30), e.start)

    def test_a_stale_name_from_earlier_in_the_year_is_past(self):
        e = P("SUDAMERICANA 5 |  Caracas vs Botafogo  | 6 PM ET | 5.27")
        self.assertEqual("Caracas vs Botafogo", e.title)
        self.assertEqual(utc(5, 27, 22, 0), e.start)
        self.assertEqual("ended", p.status(e, NOW))

    def test_early_next_year_fixture(self):
        e = P("PPV 03 | 8:00 PM ET | Big Fight (1.10)")
        self.assertEqual(utc(1, 11, 1, 0, year=2027), e.start)

    def test_a_weekday_in_the_title_stays(self):
        self.assertEqual("WWE Monday Night RAW", P("PPV 05 |  6PM WWE MONDAY NIGHT RAW").title)

    def test_no_time_means_unknown(self):
        e = P("Boxing 8: Jake Paul vs Anthony Joshua")
        self.assertEqual("Jake Paul vs Anthony Joshua", e.title)
        self.assertIsNone(e.start)
        self.assertEqual("unknown", p.status(e, NOW))

    def test_a_day_without_a_time_is_the_whole_day(self):
        e = P("PPV 09 | Darts Finals | 12.27")
        self.assertEqual("Darts Finals", e.title)
        self.assertEqual(utc(12, 27, 0, 0), e.start)
        self.assertEqual(utc(12, 28, 0, 0), e.end)

    def test_live_upcoming_and_ended(self):
        self.assertEqual("live", p.status(P("LMP 01 | 5 PM ET  | Charros vs Tomateros"), NOW + timedelta(minutes=30)))
        self.assertEqual("upcoming", p.status(P("LMP 05 | 8.10 PM ET | Venados vs Yaquis"), NOW))
        self.assertEqual("ended", p.status(P("PPV 07 |  EVENTS 02: DEMOOR VS. ARLOVSKI (12.18 8:00 PM ET)"), NOW))

    def test_unknown_zone_falls_back_to_utc(self):
        e = p.parse("Football Event 01ⓧ: A vs. B | Saturday, 26 December 2026 15:00", NOW, "Not/AZone")
        self.assertEqual(utc(12, 26, 15, 0), e.start)

    def test_impossible_dates_and_times_are_ignored(self):
        self.assertIsNone(P("PPV 04 | 13:75 PM | Something").start)
        self.assertIsNone(P("PPV 04 | Something | 2.31").start)


if __name__ == "__main__":
    unittest.main()



class TwentyFourHourWithPm(unittest.TestCase):
    def test_a_24_hour_time_with_pm(self):
        now = datetime(2026, 12, 27, 12, 0, tzinfo=timezone.utc)
        e = p.parse("Ligue 1+ 01 | Nice   PSG 16:15 pm", now, "UTC", 2)
        self.assertIsNotNone(e)
        self.assertIsNotNone(e.start)
        self.assertEqual((e.start.hour, e.start.minute), (16, 15))
