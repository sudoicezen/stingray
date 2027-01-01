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


def _sample(state="active", sid="1", cushion=6.0, switch_time=None, reason=None):
    return {"state": state, "stream_id": sid, "cushion": cushion, "switch_time": switch_time, "switch_reason": reason}


class SensorStepTests(unittest.TestCase):
    def test_healthy_dips_raise_nothing(self):
        prev = {}
        for t, c in enumerate([6.0, 3.8, 5.3, 6.0]):  # the swings measured on a healthy live stream
            prev, ev, _ = S._sensor_step(prev, {"a": _sample(cushion=c)}, 100 + t * 5, 20)
            self.assertEqual([], ev)

    def test_sustained_starving_reports_once(self):
        prev, ev, _ = S._sensor_step({}, {"a": _sample(cushion=0.4)}, 100, 20)
        self.assertEqual([], ev)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(cushion=0.2)}, 110, 20)
        self.assertEqual([], ev)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(state="buffering", cushion=0.0)}, 121, 20)
        self.assertEqual(1, len(ev))
        self.assertEqual("1", ev[0]["stream_id"])
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(state="buffering", cushion=0.0)}, 140, 20)
        self.assertEqual([], ev)  # same streak: not reported again

    def test_recovery_resets_the_clock(self):
        prev, _, _ = S._sensor_step({}, {"a": _sample(cushion=0.3)}, 100, 20)
        prev, _, _ = S._sensor_step(prev, {"a": _sample(cushion=5.0)}, 110, 20)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(cushion=0.3)}, 125, 20)
        self.assertEqual([], ev)  # only 0 s into the new streak

    def test_startup_states_are_not_starving(self):
        prev, ev, _ = S._sensor_step({}, {"a": _sample(state="connecting", cushion=0.0)}, 100, 5)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(state="connecting", cushion=0.0)}, 200, 5)
        self.assertEqual([], ev)

    def test_automatic_switch_reports_previous_source(self):
        prev, _, _ = S._sensor_step({}, {"a": _sample(sid="1")}, 100, 20)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(sid="2", switch_time="123.4", reason="buffering_timeout")}, 105, 20)
        self.assertEqual(1, len(ev))
        self.assertEqual("1", ev[0]["stream_id"])
        self.assertIn("buffering_timeout", ev[0]["reason"])

    def test_manual_switch_is_not_a_report(self):
        prev, _, _ = S._sensor_step({}, {"a": _sample(sid="1")}, 100, 20)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(sid="2", switch_time="9", reason="manual")}, 105, 20)
        self.assertEqual([], ev)

    def test_everything_starving_at_once_is_the_pipe(self):
        both = {"a": _sample(sid="1", cushion=0.1), "b": _sample(sid="2", cushion=0.0, state="buffering")}
        prev, ev, systemic = S._sensor_step({}, both, 100, 20)
        prev, ev, systemic = S._sensor_step(prev, both, 130, 20)
        self.assertTrue(systemic)
        self.assertEqual([], ev)
        # outage over, but one source keeps starving: it needs a fresh full streak before a report
        prev, ev, systemic = S._sensor_step(prev, {"a": _sample(sid="1", cushion=0.1), "b": _sample(sid="2")}, 140, 20)
        self.assertFalse(systemic)
        self.assertEqual([], ev)
        prev, ev, _ = S._sensor_step(prev, {"a": _sample(sid="1", cushion=0.1), "b": _sample(sid="2")}, 151, 20)
        self.assertEqual(1, len(ev))

    def test_one_of_two_starving_is_reported(self):
        two = {"a": _sample(sid="1", cushion=0.1), "b": _sample(sid="2")}
        prev, _, _ = S._sensor_step({}, two, 100, 20)
        prev, ev, systemic = S._sensor_step(prev, two, 121, 20)
        self.assertFalse(systemic)
        self.assertEqual(["1"], [e["stream_id"] for e in ev])


class ReportTests(unittest.TestCase):
    def test_note_report_accumulates(self):
        r = {}
        S._note_report(r, {"stream_id": "7", "reason": "starving while watched"}, "t1", "CNN \u2014 src", 5)
        S._note_report(r, {"stream_id": "7", "reason": "failed while watched (x)"}, "t2", None, None)
        self.assertEqual(2, r["7"]["reports"])
        self.assertEqual("reported", r["7"]["state"])
        self.assertEqual(5, r["7"]["channel_id"])
        self.assertEqual("t1", r["7"]["first"])

    def test_note_on_bad_source_keeps_it_bad(self):
        r = {"7": {"state": "bad", "reports": 3, "reason": "old"}}
        S._note_report(r, {"stream_id": "7", "reason": "new"}, "t", None, None)
        self.assertEqual("bad", r["7"]["state"])
        self.assertEqual("old", r["7"]["reason"])
        self.assertEqual(4, r["7"]["reports"])

    def test_confirms_then_demotes(self):
        e = {"state": "reported"}
        e, a = S._decide_report(e, True, NOW, 2, dry_run=False)
        self.assertEqual("none", a)
        e, a = S._decide_report(e, True, NOW, 2, dry_run=False)
        self.assertEqual("demote", a)
        self.assertEqual("bad", e["state"])

    def test_dry_run_never_demotes(self):
        e, a = S._decide_report({"state": "reported", "confirms": 1}, True, NOW, 2, dry_run=True)
        self.assertEqual("none", a)
        self.assertTrue(e["would_demote"])

    def test_unknown_verdict_changes_nothing(self):
        e, a = S._decide_report({"state": "reported", "confirms": 1}, None, NOW, 2, dry_run=False)
        self.assertEqual("none", a)
        self.assertEqual(1, e["confirms"])

    def test_clean_report_clears_and_bad_source_recovers(self):
        self.assertEqual("clear", S._decide_report({"state": "reported"}, False, NOW, 2, False)[1])
        e, a = S._decide_report({"state": "bad"}, False, NOW, 2, False)
        self.assertEqual("restore", a)


class OrderTests(unittest.TestCase):
    def test_demote_moves_to_end(self):
        self.assertEqual([2, 3, 1], S._demoted_order([1, 2, 3], 1))

    def test_demote_single_or_missing_is_noop(self):
        self.assertEqual([1], S._demoted_order([1], 1))
        self.assertEqual([1, 2], S._demoted_order([1, 2], 9))

    def test_restore_puts_back_without_undoing_others(self):
        # 1 was first, demoted -> [2,3,1]; then 2 also demoted -> [3,1,2]; 1 recovers -> back to front, 2 stays last
        self.assertEqual([1, 3, 2], S._restored_order([3, 1, 2], 1, 0))

    def test_restore_index_clamped(self):
        self.assertEqual([2, 1], S._restored_order([2, 1], 1, 9))


def _live(burst, seg, every, until, start=0.5):
    """Progress samples for a live source: `burst` seconds of backlog at once, then `seg`-second segments
    arriving every `every` real seconds (every == seg is real time)."""
    out, t, m = [(start, burst)], start, burst
    while t + every <= until:
        t += every
        m += seg
        out.append((t, m))
    return out


# The real freezedetect line from the deep checker's "Frozen Video" source (NewsNation alternate, 2026-12-31)
REAL_FREEZE = "[Parsed_freezedetect_0 @ 0x7ca2f8003240] lavfi.freezedetect.freeze_start: 0.052"


class JudgeMeasureTests(unittest.TestCase):
    def test_healthy_hls_with_a_burst_is_fine(self):
        # HLN really delivered 19.2 s in its first half second; then 6 s segments in real time
        alive, flaky, frozen = S._judge_measure(_live(19.2, 6, 6, 45), "", False, 70)
        self.assertEqual((True, False, False), (alive, flaky, frozen))

    def test_long_segments_still_read_healthy_over_45s(self):
        self.assertEqual((True, False, False), S._judge_measure(_live(20, 10, 10, 45), "", False, 70))

    def test_starving_after_the_burst_is_flaky(self):
        # same backlog, but each 6 s segment takes 12 s: half real time
        self.assertEqual((True, True, False), S._judge_measure(_live(19.2, 6, 12, 45), "", False, 70))

    def test_frozen_picture_is_not_alive(self):
        self.assertEqual((False, False, True), S._judge_measure(_live(10, 6, 6, 45), REAL_FREEZE, False, 70))

    def test_brief_freeze_is_fine(self):
        log = "x lavfi.freezedetect.freeze_start: 5.0\nx lavfi.freezedetect.freeze_end: 8.0"
        self.assertEqual((True, False, False), S._judge_measure(_live(10, 6, 6, 45), log, False, 70))

    def test_nothing_received_is_dead(self):
        self.assertEqual((False, False, False), S._judge_measure([], "", False, 70))
        self.assertEqual((False, False, False), S._judge_measure([(1.0, 0.0), (2.0, 0.0)], "", False, 70))

    def test_ending_on_its_own_is_not_live(self):
        self.assertEqual((False, False, False), S._judge_measure(_live(10, 6, 6, 20), "", True, 70))

    def test_too_short_to_judge_rate_counts_as_fine(self):
        self.assertEqual((True, False, False), S._judge_measure([(0.5, 19.0), (4.0, 19.0)], "", False, 70))


class ReportsLockTests(unittest.TestCase):
    def test_lock_is_held_across_processes(self):
        # A genuinely separate process (like Dispatcharr's web worker vs. the background loop)
        import subprocess as sp, tempfile, time as _t
        d = tempfile.mkdtemp()
        here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "stingray_scanner")
        code = ("import sys,time; sys.path.insert(0, sys.argv[1]); import plugin as S\n"
                "with S._reports_lock(sys.argv[2]): print(time.time())")
        with S._reports_lock(d):
            proc = sp.Popen([sys.executable, "-c", code, here, d], stdout=sp.PIPE, text=True)
            _t.sleep(0.8)
            released = _t.time()
        out, _ = proc.communicate(timeout=10)
        self.assertGreaterEqual(float(out.strip()), released)  # it only got in after we let go

    def test_pass_summary_mentions_skips_and_dry_run(self):
        line = S._pass_summary({"free": 2, "checked": 1, "skipped": "provider", "dry_run": True})
        self.assertIn("2 free tuner(s)", line)
        self.assertIn("provider looked down", line)
        self.assertIn("(dry run)", line)


if __name__ == "__main__":
    unittest.main()


class OutageCardTests(unittest.TestCase):
    STILL = bytes([20] * S.CARD_FRAME)

    @staticmethod
    def frame(seed):
        return bytes(((i * 37 + seed * 91) % 256) for i in range(S.CARD_FRAME))

    def test_silence_over_a_still_picture_is_a_card(self):
        a = S._card_analysis(-91.0, [self.STILL, self.STILL, self.STILL])
        self.assertTrue(a["card"])

    def test_sound_or_movement_is_not_a_card(self):
        self.assertFalse(S._card_analysis(-30.0, [self.STILL, self.STILL])["card"])      # a still scene with sound
        self.assertFalse(S._card_analysis(-91.0, [self.frame(1), self.frame(2)])["card"])  # silent but moving
        self.assertFalse(S._card_analysis(-65.0, [self.STILL, self.STILL])["card"])      # quiet, not digital silence

    def test_one_keyframe_is_not_enough_to_judge(self):
        self.assertFalse(S._card_analysis(-91.0, [self.STILL])["card"])

    def test_two_checks_in_a_row_on_the_same_source(self):
        st, hits = S._card_step({}, {"c": {"stream_id": "7", "card": True}}, 0)
        self.assertEqual(hits, [])
        st, hits = S._card_step(st, {"c": {"stream_id": "7", "card": True}}, 20)
        self.assertEqual(hits, [("c", "7")])

    def test_a_new_source_or_a_good_check_starts_again(self):
        st, _ = S._card_step({}, {"c": {"stream_id": "7", "card": True}}, 0)
        st, hits = S._card_step(st, {"c": {"stream_id": "8", "card": True}}, 20)
        self.assertEqual(hits, [])
        st, _ = S._card_step(st, {"c": {"stream_id": "8", "card": False}}, 40)
        st, hits = S._card_step(st, {"c": {"stream_id": "8", "card": True}}, 60)
        self.assertEqual(hits, [])

    def test_next_source_passes_over_recent_cards_and_wraps(self):
        self.assertEqual(S._next_source([1, 2, 3, 4], 2), 3)
        self.assertEqual(S._next_source([1, 2, 3, 4], 2, skip=[3]), 4)
        self.assertEqual(S._next_source([1, 2, 3, 4], 4, skip=[1]), 2)
        self.assertIsNone(S._next_source([1, 2], 1, skip=[2]))
        self.assertIsNone(S._next_source([5], 5))

    def test_stops_after_trying_every_source(self):
        self.assertFalse(S._cycle_exhausted([100, 200], 300, sources=4))
        self.assertTrue(S._cycle_exhausted([100, 200, 250], 300, sources=4))
        self.assertFalse(S._cycle_exhausted([1, 2, 3], 900, sources=4))   # old switches don't count
        self.assertTrue(S._cycle_exhausted([1, 2, 3, 4, 5, 6], 10, sources=20))  # at most six tries


class StepAsideTests(unittest.TestCase):
    def setUp(self):
        self._orig = S._should_yield

    def tearDown(self):
        S._should_yield = self._orig

    def test_a_test_stops_the_moment_someone_tunes(self):
        import subprocess, time
        S._should_yield = lambda started: True
        p = subprocess.Popen(["sleep", "10"])
        t = time.monotonic()
        with self.assertRaises(S._Yield):
            S._wait_yielding(p, 10, time.time(), step=0.2)
        self.assertLess(time.monotonic() - t, 3)
        self.assertIsNotNone(p.poll())  # the test's connection is gone

    def test_a_quiet_test_runs_to_the_end(self):
        import subprocess, time
        S._should_yield = lambda started: False
        p = subprocess.Popen(["sleep", "0.3"])
        self.assertTrue(S._wait_yielding(p, 5, time.time(), step=0.1))
        p2 = subprocess.Popen(["sleep", "5"])
        self.assertFalse(S._wait_yielding(p2, 0.4, time.time(), step=0.1))
        p2.kill()

    def test_surfing_means_a_recent_change(self):
        orig = S._last_tune_change
        try:
            S._last_tune_change = lambda: 1000.0
            self.assertTrue(S._surfing(1060))
            self.assertFalse(S._surfing(1200))
        finally:
            S._last_tune_change = orig
