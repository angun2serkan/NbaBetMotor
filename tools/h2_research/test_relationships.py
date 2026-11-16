import unittest

import numpy as np
import pandas as pd

from relationships import association, research_relationship


class RelationshipTest(unittest.TestCase):
    def test_within_and_between_can_have_opposite_signs(self):
        # One player changed teams. Each player-team-season contributes one between-group mean.
        frame = pd.DataFrame({"playerId": [7, 7, 7, 7, 7, 8], "teamSeasonId": [1, 1, 2, 2, 2, 2],
                              "seasonEndYear": [2024] * 6, "actualH2Seconds": [600, 660, 120, 180, 150, 0]})
        result = association(frame, "Örnek", "dk", pd.Series([0, 2, 10, 12, 11, np.nan]))
        self.assertEqual((result["rows"], result["withinUnits"], result["players"]), (5, 2, 1))
        self.assertAlmostEqual(result["withinSlope"], 30)
        self.assertAlmostEqual(result["betweenSlope"], -48)

    def test_no_variation_or_no_history_is_unknown_not_zero(self):
        frame = pd.DataFrame({"playerId": [1, 1], "teamSeasonId": [2, 2], "seasonEndYear": [2024, 2024],
                              "actualH2Seconds": [0, 300], "margin": [3, -3],
                              "priorQ4Games": [0, 1], "priorQ4MeanSeconds": [0, 0]})
        result = research_relationship("R09", frame)
        self.assertIsNone(result["withinSlope"])
        self.assertEqual(result["additional"][1]["rows"], 1)
        self.assertIsNone(result["additional"][1]["betweenSlope"])
        self.assertEqual(research_relationship("R09", frame.iloc[:0])["rows"], 0)
