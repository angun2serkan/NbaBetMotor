"""R13 regressions for per-set eligibility and strictly prior-day fits."""
from pathlib import Path
import tempfile
import unittest

from checkpoint import pack, unpack
from design import FEATURE_SETS, FULL, PRESETS
from run import season_arrays
import numpy as np
import pandas as pd


class TrainingTests(unittest.TestCase):
    def test_each_set_uses_its_own_available_history_and_excludes_same_day(self):
        frame = pd.DataFrame({c: [1., 2., 3., 4.] for c in FULL})
        frame["gameDate"] = ["2024-01-01", "2024-01-02", "2024-01-03", "2024-01-03"]
        frame["actualH2Seconds"] = [100., 200., 300., 400.]
        frame["gameId"] = [1, 2, 3, 3]
        frame["teamSeasonId"] = [1, 1, 1, 2]
        frame["playerId"] = [10, 10, 10, 20]
        frame.loc[1, "h1Delta"] = np.nan
        with tempfile.TemporaryDirectory() as directory:
            file = Path(directory) / "2024.pkl"
            frame.to_pickle(file)
            core = season_arrays(file, "core")
            selected = season_arrays(file, "selected")
            self.assertEqual(int(core[3].searchsorted("2024-01-03", side="left")), 2)
            self.assertEqual(int(selected[3].searchsorted("2024-01-03", side="left")), 1)
            self.assertEqual(core[5]["2024-01-03"], (2, 4))

    def test_packet_has_exact_roster_and_no_target_column(self):
        ids = np.array([[2, 10, 100], [2, 10, 101]], dtype=np.int64)
        decoded = unpack(pack(ids, np.array([np.nan, 1024.5])))
        self.assertEqual(decoded.dtype.names, ("game", "team", "player", "prediction"))
        self.assertTrue(np.isnan(decoded["prediction"][0]))
        np.testing.assert_array_equal(decoded["player"], ids[:, 2])
        self.assertEqual(decoded["prediction"][1], 1024.5)

    def test_prespecified_candidates_and_feature_sets_are_complete(self):
        self.assertEqual({k: len(v) for k,v in FEATURE_SETS.items()}, {"core":32,"selected":34,"wide":120})
        self.assertTrue(set(FEATURE_SETS["core"]).issubset(FEATURE_SETS["selected"]))
        for columns in FEATURE_SETS.values():
            self.assertEqual(len(columns),len(set(columns)))
        self.assertEqual(len(PRESETS),4)
        self.assertTrue(all(tuple(p) == ("default","balanced","flexible") for p in PRESETS.values()))


if __name__ == "__main__":
    unittest.main()
