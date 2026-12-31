"""Tests for Stingray Scanner's pure decision logic (no Django, no ffmpeg).

Run from the dispatcharr folder:  python3 -m unittest discover -s tests
"""

import os
import sys
import unittest
from datetime import datetime, timedelta, timezone

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "stingray_scanner"))
import plugin as S  # noqa: E402

NOW = datetime(2026, 12, 31, 20, 0, tzinfo=timezone.utc)


class PrimeWindowTests(unittest.TestCase):
    def test_evening_window(self):
        self.assertTrue(S._in_prime(17, 17, 24))
        self.assertTrue(S._in_prime(23, 17, 24))
        self.assertFalse(S._in_prime(16, 17, 24))
        self.assertFalse(S._in_prime(0, 17, 24))

    def test_wraps_past_midnight(self):
        self.assertTrue(S._in_prime(23, 22, 6))
        self.assertTrue(S._in_prime(2, 22, 6))
        self.assertFalse(S._in_prime(12, 22, 6))

    def test_equal_bounds_is_all_day(self):
        self.assertTrue(S._in_prime(3, 10, 10))


class ReserveTests(unittest.TestCase):
    def test_never(self):
        self.assertEqual(0, S._reserve_now({"reserve_mode": "never", "reserve_tuners": 2}, 20))

    def test_all_day(self):
        self.assertEqual(2, S._reserve_now({"reserve_mode": "all_day", "reserve_tuners": 2}, 4))

    def test_prime_time_only(self):
        st = {"reserve_mode": "prime_time", "reserve_tuners": 1,
              "prime_start_hour": 17, "prime_end_hour": 24}
        self.assertEqual(1, S._reserve_now(st, 20))   # evening -> reserve
        self.assertEqual(0, S._reserve_now(st, 9))     # morning -> none

    def test_zero_tuners_means_none(self):
        self.assertEqual(0, S._reserve_now({"reserve_mode": "all_day", "reserve_tuners": 0}, 20))


class SuspectParseTests(unittest.TestCase):
    def rows(self):
        return [
            # channel 10: one stream dead, one alive -> NOT a suspect
            {"channel_id": 10, "channel_name": "A", "stream_id": 1, "status": "Dead"},
            {"channel_id": 10, "channel_name": "A", "stream_id": 2, "status": "Alive"},
            # channel 20: both streams dead -> suspect
            {"channel_id": 20, "channel_name": "B", "stream_id": 3, "status": "Dead"},
            {"channel_id": 20, "channel_name": "B", "stream_id": 4, "status": "Error"},
            # channel 30: no status rows except unknown -> dead>0, no alive -> suspect
            {"channel_id": 30, "channel_name": "C", "stream_id": 5, "status": "Offline"},
        ]

    def test_only_all_dead_channels(self):
        s = S._suspects_from_rows(self.rows())
        self.assertNotIn(10, s)
        self.assertIn(20, s)
        self.assertIn(30, s)
        self.assertEqual(2, s[20]["dead"])
        self.assertEqual("B", s[20]["name"])

    def test_newest_row_wins(self):
        # a later Alive row for stream 3 rescues channel 20
        rows = self.rows() + [{"channel_id": 20, "channel_name": "B", "stream_id": 3, "status": "Alive"}]
        s = S._suspects_from_rows(rows)
        self.assertNotIn(20, s)

    def test_missing_stream_id_ignored(self):
        s = S._suspects_from_rows([{"channel_id": 99, "status": "Dead"}])
        self.assertEqual({}, s)


class DueTests(unittest.TestCase):
    def test_new_suspect_is_due(self):
        self.assertTrue(S._due(None, NOW, 1200))
        self.assertTrue(S._due({"fails": 0}, NOW, 1200))

    def test_recent_pass_not_due(self):
        entry = {"last": (NOW - timedelta(minutes=5)).isoformat()}
        self.assertFalse(S._due(entry, NOW, 20 * 60))

    def test_old_pass_due(self):
        entry = {"last": (NOW - timedelta(minutes=25)).isoformat()}
        self.assertTrue(S._due(entry, NOW, 20 * 60))


class DecideTests(unittest.TestCase):
    def test_counts_up_then_moves(self):
        e = {"fails": 0, "state": "pending"}
        e, a = S._decide(e, False, NOW, 3, dry_run=False)
        self.assertEqual("none", a)
        self.assertEqual(1, e["fails"])
        e, a = S._decide(e, False, NOW, 3, dry_run=False)
        self.assertEqual("none", a)
        e, a = S._decide(e, False, NOW, 3, dry_run=False)
        self.assertEqual("move", a)
        self.assertEqual("graveyard", e["state"])

    def test_dry_run_never_moves(self):
        e = {"fails": 2, "state": "pending"}
        e, a = S._decide(e, False, NOW, 3, dry_run=True)
        self.assertEqual("none", a)
        self.assertTrue(e["would_move"])
        self.assertEqual("pending", e["state"])

    def test_alive_resets_fails(self):
        e = {"fails": 2, "state": "pending"}
        e, a = S._decide(e, True, NOW, 3, dry_run=False)
        self.assertEqual("none", a)
        self.assertEqual(0, e["fails"])

    def test_recovered_graveyard_restores(self):
        e = {"fails": 5, "state": "graveyard", "orig_group": 7}
        e, a = S._decide(e, True, NOW, 3, dry_run=False)
        self.assertEqual("restore", a)
        self.assertEqual("pending", e["state"])

    def test_dead_in_graveyard_is_noop(self):
        e = {"fails": 5, "state": "graveyard"}
        e, a = S._decide(e, False, NOW, 3, dry_run=False)
        self.assertEqual("none", a)
        self.assertEqual(6, e["fails"])


if __name__ == "__main__":
    unittest.main()
