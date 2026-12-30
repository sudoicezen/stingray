"""Tests for Stingray Line-up's matching and planning.

Run from the dispatcharr folder:  python3 -m unittest discover -s tests
"""

import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "stingray_lineup"))
import lineup_core as L  # noqa: E402

CAT = L.load_catalogue()


def S(i, name, tvg="", group="US Entertainment"):
    return L.Stream(i, name, tvg, group)


class CatalogueTests(unittest.TestCase):
    def test_numbers_and_names_are_unique(self):
        numbers = [n.number for n in CAT.networks]
        self.assertEqual(len(numbers), len(set(numbers)))
        owners = {}
        for n in CAT.networks:
            for k in n.keys:
                self.assertNotIn(k, owners, f"{k} is both {owners.get(k)} and {n.name}")
                owners[k] = n.name

    def test_numbers_sit_in_their_category(self):
        starts = sorted((c["from"], c["name"]) for c in CAT.categories)
        for n in CAT.networks:
            band = [name for start, name in starts if start <= n.number][-1]
            self.assertEqual(n.category, band, n.name)


class NameTests(unittest.TestCase):
    def test_provider_styles(self):
        for name, key, feed in [("US: HBO 2", "hbo2", "east"), ("USA  HBO EAST", "hbo", "east"), ("(US) (H) HBO West", "hbo", "west"),
                                ("US Showtime 2 (East) (H)", "showtime2", "east"), ("US The Movie Channel (TMC) (East) (X)", "themoviechannel", "east"),
                                ("USA: Fanduel SPORTS SOUTHWEST", "fanduelsportssouthwest", "east"), ("US: MGM+ Hits", "mgmplushits", "east"),
                                ("US Starz Encore Westerns (East) (A)", "starzencorewesterns", "east")]:
            k, f, _ = L.read_name(name)
            self.assertEqual((key, feed), (k, f), name)

    def test_guide_ids(self):
        for tvg, key, feed in [("hbowest.us", "hbo", "west"), ("HBO.West.us2@es_all", "hbo", "west"), ("showtime.us+3h", "showtime", "west"),
                               ("starzkids&family.us+3h", "starzkidsandfamily", "west"), ("starzencorewesterns.us", "starzencorewesterns", "east"),
                               ("Cartoon.Network.HD.us2@es_all", "cartoonnetwork", "east"), ("10240", "", "")]:
            k, f, _ = L.read_guide_id(tvg)
            self.assertEqual((key, feed), (k, f), tvg)


class MatchTests(unittest.TestCase):
    def test_renamed_networks_and_feeds(self):
        m = L.match_streams([S(1, "US: HBO 2", "hbo2.us"), S(2, "US: HBO 2 WEST", "hbo2west.us"), S(3, "US: ACTIONMAX"),
                             S(4, "US: MSNBC FHD"), S(5, "USA  FANDUEL WEST", group="US Sports")], CAT)
        self.assertEqual([1], [s.id for s in m.feeds[("HBO Hits", "east")]])
        self.assertEqual([2], [s.id for s in m.feeds[("HBO Hits", "west")]])
        self.assertIn(("Cinemax Action", "east"), m.feeds)
        self.assertIn(("MS NOW", "east"), m.feeds)
        self.assertIn(("FanDuel Sports West", "east"), m.feeds)

    def test_disagreeing_streams_are_left_out(self):
        m = L.match_streams([S(1, "US: HBO", "cinemax.us"), S(2, "US: Starz", "starzwest.us")], CAT)
        self.assertEqual(2, len(m.doubtful))
        self.assertFalse(m.feeds)

    def test_adult_groups_are_never_used(self):
        self.assertFalse(L.match_streams([S(1, "US: HBO", group="XXX Adult")], CAT).feeds)

    def test_west_of_an_east_only_network_is_dropped(self):
        m = L.match_streams([S(1, "US: Adult Swim (West)", "adultswim.us+3h")], CAT)
        self.assertNotIn(("Adult Swim", "east"), m.feeds)


class PlanTests(unittest.TestCase):
    def entries(self):
        return [L.GuideEntry(1, "HBO Hits", "10241", "sd", "schedules_direct"),
                L.GuideEntry(2, "HBO (Pacific)", "10244", "sd", "schedules_direct"),
                L.GuideEntry(3, "HBO", "10240", "sd", "schedules_direct"),
                L.GuideEntry(4, "HBO", "hbo.mx", "other", "xmltv")]

    def test_new_existing_and_west(self):
        m = L.match_streams([S(1, "US: HBO 2"), S(2, "US: HBO"), S(3, "US: HBO WEST", "hbowest.us"), S(4, "USA HBO HD")], CAT)
        existing = [L.Existing(10, "HBO2", 1023, "Entertainment", [1], None), L.Existing(11, "HBO", 400, "Movies & Premium", [2], 3)]
        p = L.plan(CAT, ["Movies & Premium"], "premium", [], m, existing, self.entries())
        by = {(c.network, c.feed): c for c in p.changes}
        hits = by[("HBO Hits", "east")]
        self.assertEqual((10, "HBO2", 1023, 1), (hits.channel_id, hits.rename_from, hits.number, hits.guide.id))
        self.assertEqual([4], by[("HBO", "east")].add_streams)
        west = by[("HBO", "west")]
        self.assertTrue(west.is_new)
        self.assertEqual((900, "HBO (West)", "Premium (West)", 2), (west.number, west.name, west.group, west.guide.id))
        self.assertIn("HBO Drama", p.not_offered)

    def test_prefer_schedules_direct_but_keep_hand_chosen_guides(self):
        m = L.match_streams([S(1, "US: HBO 2"), S(2, "US: MTV")], CAT)
        entries = self.entries() + [L.GuideEntry(5, "MTV - Music Television", "10986", "sd", "schedules_direct"),
                                    L.GuideEntry(6, "MTV", "mtv.us", "pia", "xmltv"),
                                    L.GuideEntry(7, "HBO 2", "hbo2.us", "pia", "xmltv")]
        existing = [L.Existing(10, "HBO Hits", 401, "Movies & Premium", [1], 7), L.Existing(11, "MTV", 222, "Entertainment", [2], 6)]
        cats = ["Movies & Premium", "Entertainment"]
        off = L.plan(CAT, cats, "none", [], m, existing, entries)
        self.assertFalse(any(c.set_guide for c in off.changes))
        on = {c.channel_id: c for c in L.plan(CAT, cats, "none", [], m, existing, entries, prefer_sd=True).changes}
        self.assertEqual((1, 5), (on[10].guide.id, on[11].guide.id))
        kept = {c.channel_id: c for c in L.plan(CAT, cats, "none", [], m, existing, entries, prefer_sd=True, pinned={11}).changes}
        self.assertNotIn(11, kept)
        self.assertEqual(1, kept[10].guide.id)

    def test_taken_numbers_move_along_and_skips_work(self):
        m = L.match_streams([S(1, "US: CNN"), S(2, "US: HLN")], CAT)
        existing = [L.Existing(10, "Something else", 101, "Misc", [], None)]
        p = L.plan(CAT, ["News"], "none", ["HLN"], m, existing, [])
        self.assertEqual([("CNN", 102)], [(c.network, c.number) for c in p.changes])

    def test_non_premium_west_is_a_thousand_up(self):
        m = L.match_streams([S(1, "US: USA Network West", "usanetworkwest.us")], CAT)
        p = L.plan(CAT, ["Entertainment"], "all", [], m, [], [])
        self.assertEqual([1200], [c.number for c in p.changes])


if __name__ == "__main__":
    unittest.main()


class SortCopiesTests(unittest.TestCase):
    def test_measured_copies_sort_by_picture_then_frame_rate_then_bitrate(self):
        copies = [
            (1, {"resolution": "1280x720", "source_fps": 30, "ffmpeg_output_bitrate": 3000}),
            (2, {"width": 1920, "height": 1080, "source_fps": 30, "bitrate": 5000}),
            (3, {}),  # dead
            (4, {"resolution": "1280x720", "source_fps": 59.94, "ffmpeg_output_bitrate": 2800}),
            (5, {"resolution": "1920x1080", "source_fps": 30, "ffmpeg_output_bitrate": 5200}),  # same 500 kbps band as 2
        ]
        self.assertEqual([2, 5, 4, 1, 3], L.sorted_copies(copies))

    def test_untested_copies_only_let_dead_ones_move(self):
        copies = [(1, None), (2, {"width": 0, "height": 0}), (3, {"resolution": "1920x1080"}), (4, None)]
        self.assertEqual([1, 3, 4, 2], L.sorted_copies(copies))

    def test_dead_and_heights(self):
        self.assertTrue(L.stats_dead({}))
        self.assertTrue(L.stats_dead({"width": 0, "height": 720}))
        self.assertFalse(L.stats_dead(None))
        self.assertFalse(L.stats_dead({"resolution": "960x540"}))
        self.assertEqual(540, L.stats_height({"resolution": "960x540"}))


class SmarterSortTests(unittest.TestCase):
    def test_placeholder_slates_drop_below_real_pictures(self):
        copies = [(1, {"width": 1920, "height": 1080, "video_bitrate": 120}), (2, {"width": 1280, "height": 720, "video_bitrate": 3000})]
        self.assertTrue(L.is_placeholder(copies[0][1]))
        self.assertEqual([2, 1], L.sorted_copies(copies))

    def test_the_current_first_copy_stays_unless_clearly_beaten(self):
        same = [(1, {"resolution": "1920x1080", "source_fps": 30, "video_bitrate": 5000}), (2, {"resolution": "1920x1080", "source_fps": 30, "video_bitrate": 5600})]
        self.assertEqual([1, 2], L.sorted_copies(same))  # 12% more bitrate: not enough to move
        richer = [(1, {"resolution": "1920x1080", "source_fps": 30, "video_bitrate": 5000}), (2, {"resolution": "1920x1080", "source_fps": 30, "video_bitrate": 6500})]
        self.assertEqual([2, 1], L.sorted_copies(richer))
        sharper = [(1, {"resolution": "1280x720", "source_fps": 30, "video_bitrate": 5000}), (2, {"resolution": "1920x1080", "source_fps": 30, "video_bitrate": 4000})]
        self.assertEqual([2, 1], L.sorted_copies(sharper))
        smoother = [(1, {"resolution": "1280x720", "source_fps": 30}), (2, {"resolution": "1280x720", "source_fps": 59.94})]
        self.assertEqual([2, 1], L.sorted_copies(smoother))

    def test_a_dead_first_copy_always_moves(self):
        self.assertEqual([2, 1], L.sorted_copies([(1, {}), (2, {"resolution": "1280x720"})]))
