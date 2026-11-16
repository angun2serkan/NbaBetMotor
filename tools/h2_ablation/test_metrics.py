"""Regression tests for controls specific to R12."""
import unittest

import numpy as np
import pandas as pd

from metrics import Comparison, Errors, common_rows, population, projected, split_diagnostics
from study import GROUPS, MODELS, YEARS, comparisons, decisions


def fixture():
    return pd.DataFrame(dict(gameId=np.repeat([1, 2], 6), teamIndex=np.repeat([0, 1], 6),
        seasonEndYear=np.repeat([2023, 2024], 6), playerId=np.tile(np.arange(6), 2),
        group=np.tile(["starter"]*5+["bench_zero"], 2), b2Raw=np.full(12, 1000.),
        b2Exact=[1000*10**28]*12, b2Allocated=np.full(12, 1200)))


class MetricsTests(unittest.TestCase):
    def test_mixed_fallback_precedes_full_roster_projection(self):
        f = fixture()
        forecasts = np.full(12, np.nan)
        forecasts[0] = 0
        p = projected(forecasts, f, [np.arange(6), np.arange(6, 12)])
        self.assertEqual(p.allocated[:6].tolist(), [367, 1367, 1367, 1367, 1366, 1366])
        self.assertTrue(np.all(p.allocated[6:] == 1200))
        self.assertEqual(int(p.fallback.sum()), 11)

    def test_one_missing_bench_player_excludes_team_only_in_the_controlled_population(self):
        f = fixture()
        missing = np.zeros(12, bool)
        missing[5] = True
        mask = common_rows(f, missing)
        np.testing.assert_array_equal(mask, np.repeat([False, True], 6))
        eligible, common = population(f, mask)[0, "starter"]
        self.assertEqual((len(eligible.index), len(common.index), common.games), (10, 5, 1))

    def test_gain_orientation_game_clustered_ci_and_empty_slice(self):
        f = fixture()
        members = population(f, np.ones(len(f), bool))
        zero = np.zeros(len(f), bool)
        before = Errors(np.repeat([6., 12.], 6), np.repeat([4., 10.], 6), zero)
        after = Errors(np.repeat([2., 8.], 6), np.repeat([3., 5.], 6), zero)
        comparison = Comparison(before, after, np.full(12, 9.), f.gameId.to_numpy())
        result = comparison.details(members[0, "all"][1])
        self.assertEqual((result["gain"], result["rawGain"], result["gainVsB2"]), (3., 4., 5.))
        self.assertAlmostEqual(result["high95"], 3+1.95996398454*2)
        self.assertAlmostEqual(result["low95"], 3-1.95996398454*2)
        self.assertIsNone(comparison.details(members[0, "unknown"][1])["gain"])

    def test_operational_transfer_stratum_survives_zero_controlled_rosters(self):
        f = fixture()
        transfer = np.arange(len(f)) == 1
        fallback = transfer.copy()
        eligible, common = population(f, common_rows(f, fallback))[0, "all"]
        before = Errors(np.ones(len(f)), np.ones(len(f)), fallback)
        after = Errors(np.zeros(len(f)), np.zeros(len(f)), fallback)
        compare = Comparison(before, after, np.zeros(len(f)), f.gameId.to_numpy())
        row, = split_diagnostics(compare, [("condition", "recentTransfer", "Transfer", transfer)], common, eligible)
        self.assertEqual(row["players"], 0)
        self.assertIsNone(row["gain"])
        real = row["operational"]
        self.assertEqual((real["players"], real["beforeFallbackPlayers"], real["afterFallbackPlayers"],
                          real["bothLearnedPlayers"], real["gain"]), (1, 1, 1, 0, 1))

    def test_two_primary_tests_per_group_and_expected_conditional_controls(self):
        pairs = list(comparisons())
        main = [p for p in pairs if "mode" in p]
        self.assertEqual(len(main), 16)
        self.assertEqual(len(pairs)-len(main), 11)
        self.assertTrue(all(p["afterVariant"] == "full" for p in main if p["mode"] == "drop"))
        controls = {p["groupId"]: p["beforeVariant"] for p in main if p["mode"] == "add"}
        self.assertEqual(controls["deviations"], "add_production")
        self.assertEqual(controls["q4"], "add_margin")

    def test_opposite_model_blocks_group_wide_conclusion(self):
        slices = {}
        for year in (0, *YEARS):
            rows = []
            for group in GROUPS:
                for model in MODELS:
                    gain = -2 if group.id == "fouls" and model == "catboost" else 2
                    rows.append(dict(mode="drop", model=model, groupId=group.id,
                        common=dict(gain=gain, low95=gain-.5, high95=gain+.5), operational=dict(gain=gain)))
            slices[year, "all"] = dict(rows=rows)
        result = {v["groupId"]: v for v in decisions(slices)}
        self.assertEqual(result["h1"]["status"], "retain")
        self.assertEqual(result["fouls"]["status"], "uncertain")


if __name__ == "__main__":
    unittest.main()
