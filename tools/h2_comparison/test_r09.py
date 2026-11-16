import unittest

import pandas as pd

from features import BASE08, RAW
from r09_features import VARIANTS, add_q4_history


class R09HistoryTest(unittest.TestCase):
    def history(self, appearances):
        frame = pd.DataFrame([
            dict(gameId=i, gameDate=f"2023-01-{day:02d}", playerId=11, teamSeasonId=team,
                 actualH2Seconds=None if q4 is None else 300 + q4, seasonEndYear=2023)
            for i, (day, team, q4) in enumerate(appearances)
        ])
        targets = {(i, team, 11): (q4, None if q4 is None else 300 + q4)
                   for i, (_, team, q4) in enumerate(appearances)}
        add_q4_history(frame, targets)
        return frame

    def test_prior_valid_appearances_include_roster_zeros_and_drop_oldest(self):
        f = self.history([(1, 9, 100), (2, 9, 0), (3, 9, None), (4, 9, 300), (5, 9, 200), (6, 9, 250)])
        self.assertEqual(f.priorQ4Games.tolist(), [0, 1, 2, 2, 3, 3])
        self.assertAlmostEqual(f.iloc[-1].priorQ4PlayRate, 2 / 3)
        self.assertAlmostEqual(f.iloc[-1].priorQ4MeanSeconds, 500 / 3)

    def test_no_same_day_lookahead_and_transfer_or_return_resets_stint(self):
        f = self.history([(1, 9, 100), (1, 9, 300), (2, 9, 500), (3, 7, 150), (4, 7, 125), (5, 9, 400)])
        self.assertEqual(f.priorQ4MeanSeconds.tolist(), [0, 0, 200, 0, 150, 0])

    def test_nested_variants_keep_r08_raw_baseline_and_exclude_outcomes(self):
        self.assertEqual(VARIANTS["base"], BASE08 + RAW)
        prior = set()
        for columns in VARIANTS.values():
            self.assertLess(prior, set(columns))
            self.assertTrue(set(columns).isdisjoint({"actualH2Seconds", "q3Seconds", "q4Seconds", "finalMargin"}))
            prior = set(columns)


if __name__ == "__main__":
    unittest.main()
