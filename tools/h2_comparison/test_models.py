"""Run with .venv/bin/python -m unittest test_models in this directory."""
import unittest

import numpy as np

from models import DEFAULT_PARAMETERS, predict, resolve_parameters
from worker import score_day


class DailyModelTests(unittest.TestCase):
    def test_real_models_learn_from_prior_examples(self):
        x = np.tile(np.array([[0., 0.], [1., 0.], [0., 1.], [1., 1.]]), (40, 1))
        y = 200 + 800*x[:, 0] + 100*x[:, 1]
        for model, options in DEFAULT_PARAMETERS.items():
            with self.subTest(model=model):
                predictions = predict(model, options, x, y, np.array([[0., 0.], [1., 1.]]))
                self.assertGreater(predictions[1] - predictions[0], 300)
                np.testing.assert_allclose(predict(model, options, x, y*0+400, x[:2]), [400, 400])

    def test_missing_exposure_retains_raw_forecast_and_exact_zero(self):
        x = np.column_stack((np.arange(60), np.arange(60)))
        y = 15 + x[:, 0]
        today = np.array([[0., 0.], [15., np.nan]])
        cols = {"base": [0], "combined": [0, 1], "shooting": [0]}
        actual = score_day("R08", "ridge", {"alpha": 1}, x, y, today, cols)
        self.assertTrue(np.isfinite(actual[0]).all())
        self.assertTrue(np.isfinite(actual[1, 0]))
        self.assertTrue(np.isnan(actual[1, 1:]).all())
        self.assertTrue(np.isnan(score_day("R08", "ridge", {"alpha": 1}, x[:10], y[:10], today, cols)).all())

    def test_invalid_or_unknown_parameters_are_rejected(self):
        for invalid in ({"ebm": {"max_bins": 3}}, {"ridge": {"alpha": True}},
                        {"catboost": {"learning_rate": float("nan")}}, {"svm": {}},
                        {"ridge": {"penalty": 1}}):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                resolve_parameters(invalid)
        self.assertEqual(resolve_parameters({"ridge": {"alpha": 0.5}})["ridge"]["alpha"], .5)
