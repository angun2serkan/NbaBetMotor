import unittest

import numpy as np

from measure import calibration, cluster_interval, metrics
from questions import STUDIES


class ForecastDiagnosticsTest(unittest.TestCase):
    def test_bins_use_the_forecast_and_include_the_maximum(self):
        # All outcomes are long, but bin membership is knowable at halftime.
        forecasts = np.array([0., 119.5, 120., 1440.])
        actual = np.full(4, 1200.)
        bins = calibration(forecasts, actual, np.array([10, 10, 11, 12]))
        self.assertEqual([row['count'] for row in bins], [2, 1] + [0]*9 + [1])
        self.assertEqual(bins[0]['biasSeconds'], (119.5/2)-1200)
        self.assertIsNone(bins[0]['low95Seconds'])
        self.assertIsNone(bins[2]['predictedSeconds'])
        self.assertEqual(bins[-1]['predictedSeconds'], 1440.)

    def test_interval_clusters_players_from_the_same_game(self):
        errors = np.array([10., 10., -10., -10.])
        lo, hi = cluster_interval(errors, np.array([11, 11, 22, 22]))
        self.assertAlmostEqual(hi, 19.5996398454)
        self.assertAlmostEqual(lo, -hi)

    def test_r08_personal_deviation_increment_uses_raw_comparator(self):
        study = next(s for s in STUDIES if s.step == 'R08')
        variants = list(study.parents)
        forecast = np.full((2, len(variants)), 1.0)
        forecast[:, variants.index('raw')] = 7
        forecast[:, variants.index('combined')] = 6
        outcome = np.array([10., 10.])
        result = metrics(study, 'ridge', variants, forecast, outcome, np.array([10, 20]))
        combined = result['variantEffects'][variants.index('combined')]
        self.assertEqual(result['biasSeconds'], -3)
        self.assertEqual(combined['gainSeconds'], 5)
        self.assertEqual(combined['incrementalGainSeconds'], -1)
        self.assertEqual(combined['previousVariant'], 'raw')

    def test_no_common_rows_remains_an_unestimated_slice(self):
        study = STUDIES[0]
        result = metrics(study, 'ebm', list(study.parents), np.empty((0, 2)), np.array([]), np.array([]))
        self.assertIsNone(result['maeSeconds'])
        self.assertTrue(all(point['count'] == 0 and point['biasSeconds'] is None for point in result['calibration']))


if __name__ == '__main__':
    unittest.main()
