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


class FlakyDecideTests(unittest.TestCase):
    def test_counts_up_then_buffers(self):
        e = {"flakes": 0, "state": "ok"}
        for _ in range(2):
            e, a = S._decide_flaky(e, True, NOW, 3, dry_run=False)
            self.assertEqual("none", a)
        e, a = S._decide_flaky(e, True, NOW, 3, dry_run=False)
        self.assertEqual("buffer", a)
        self.assertEqual("buffered", e["state"])

    def test_dry_run_never_buffers(self):
        e = {"flakes": 2, "state": "ok"}
        e, a = S._decide_flaky(e, True, NOW, 3, dry_run=True)
        self.assertEqual("none", a)
        self.assertTrue(e["would_buffer"])
        self.assertEqual("ok", e["state"])

    def test_clean_resets_and_unbuffers(self):
        e = {"flakes": 2, "state": "ok"}
        e, a = S._decide_flaky(e, False, NOW, 3, dry_run=False)
        self.assertEqual("none", a)
        self.assertEqual(0, e["flakes"])
        e = {"flakes": 5, "state": "buffered", "orig_profile": 1}
        e, a = S._decide_flaky(e, False, NOW, 3, dry_run=False)
        self.assertEqual("unbuffer", a)
        self.assertEqual("ok", e["state"])

    def test_flaky_while_buffered_is_noop(self):
        e = {"flakes": 5, "state": "buffered"}
        e, a = S._decide_flaky(e, True, NOW, 3, dry_run=False)
        self.assertEqual("none", a)


class ProviderDownTests(unittest.TestCase):
    def test_nothing_probed_is_not_down(self):
        self.assertFalse(S._provider_down([], []))

    def test_some_alive_is_up(self):
        self.assertFalse(S._provider_down([False, True, False], []))

    def test_all_dead_but_reference_alive_is_up(self):
        # every suspect dead, but a known-good reference plays -> they really are dead, provider up
        self.assertFalse(S._provider_down([False, False], [True]))

    def test_all_dead_and_reference_dead_is_outage(self):
        self.assertTrue(S._provider_down([False, False, False], [False]))

    def test_all_dead_no_reference_is_outage(self):
        # couldn't reach any reference either -> fail safe, treat as outage, change nothing
        self.assertTrue(S._provider_down([False], []))


class HealthyFromRowsTests(unittest.TestCase):
    def test_picks_channels_with_a_live_stream(self):
        rows = [
            {"channel_id": 10, "stream_id": 1, "status": "Alive"},
            {"channel_id": 10, "stream_id": 2, "status": "Dead"},
            {"channel_id": 20, "stream_id": 3, "status": "Dead"},
        ]
        healthy = S._healthy_from_rows(rows)
        self.assertIn(10, healthy)
        self.assertNotIn(20, healthy)

    def test_newest_row_wins(self):
        rows = [
            {"channel_id": 30, "stream_id": 5, "status": "Alive"},
            {"channel_id": 30, "stream_id": 5, "status": "Dead"},  # later -> now dead
        ]
        self.assertNotIn(30, S._healthy_from_rows(rows))


class WanOkTests(unittest.TestCase):
    def test_up_when_two_anchors_reach(self):
        self.assertTrue(S._wan_ok(connect=lambda h, p, t: True, attempts=1))

    def test_down_when_all_fail(self):
        self.assertFalse(S._wan_ok(connect=lambda h, p, t: False, attempts=2, retry_delay=0))

    def test_one_reachable_is_not_enough(self):
        self.assertFalse(S._wan_ok(connect=lambda h, p, t: False, need=2, attempts=1))

    def test_retries_before_giving_up(self):
        # whole first sweep (3 anchors) fails; the retry sweep succeeds -> up, no false outage
        state = {"n": 0}

        def c(h, p, t):
            state["n"] += 1
            return state["n"] > 3

        self.assertTrue(S._wan_ok(connect=c, attempts=2, retry_delay=0))


class SpeedtestDegradedTests(unittest.TestCase):
    def _payload(self, **kw):
        d = {"created_at": NOW.isoformat(), "healthy": True, "status": "completed",
             "download": 500.0, "ping": 20.0}
        d.update(kw)
        return {"data": d}

    def test_healthy_recent_is_fine(self):
        self.assertFalse(S._speedtest_degraded(self._payload(), NOW, 90, 10, 250))

    def test_failed_flag_is_degraded(self):
        self.assertTrue(S._speedtest_degraded(self._payload(healthy=False), NOW, 90, 10, 250))
        self.assertTrue(S._speedtest_degraded(self._payload(status="failed"), NOW, 90, 10, 250))

    def test_low_download_is_degraded(self):
        self.assertTrue(S._speedtest_degraded(self._payload(download=3.0), NOW, 90, 10, 250))

    def test_high_ping_is_degraded(self):
        self.assertTrue(S._speedtest_degraded(self._payload(ping=900.0), NOW, 90, 10, 250))

    def test_bytes_per_second_download_normalised(self):
        # 50 Mbps expressed as bytes/s (~6.25 MB/s) must not read as "below 10 Mbps"
        self.assertFalse(S._speedtest_degraded(self._payload(download=6_250_000.0), NOW, 90, 10, 250))

    def test_stale_result_ignored(self):
        old = (NOW - timedelta(hours=4)).isoformat()
        self.assertIsNone(S._speedtest_degraded(self._payload(created_at=old, healthy=False),
                                                NOW, 90, 10, 250))

    def test_non_dict_is_none(self):
        self.assertIsNone(S._speedtest_degraded(None, NOW, 90, 10, 250))


if __name__ == "__main__":
    unittest.main()
