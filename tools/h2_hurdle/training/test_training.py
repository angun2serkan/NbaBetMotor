"""Chronology, partial support and component-sharing invariants for the real trainer."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import numpy as np
import pandas as pd

from checkpoint import unpack
from design import FULL
from inputs import add_roles
import run


class TrainingTests(unittest.TestCase):
    def test_roles_use_only_earlier_days_and_do_not_share_other_team_history(self):
        frame = pd.DataFrame([
            ("2024-01-01",1,11,1,2024,100,200),
            ("2024-01-01",2,11,1,2024,500,600),
            ("2024-01-02",3,11,1,2024,10,20),
            ("2024-01-02",3,11,2,2024,0,0),
            ("2024-01-03",4,12,1,2024,1,2),
        ],columns=["gameDate","gameId","teamSeasonId","playerId","seasonEndYear","h1Seconds","actualH2Seconds"])
        result = add_roles(frame)
        np.testing.assert_array_equal(result.usagePastCount,[0,0,2,0,0])
        self.assertEqual(result.loc[2,"usagePastMean"],700)
        self.assertEqual(result.loc[2,"usageRank"],1/16)
        self.assertEqual(result.loc[2,"usageShare"],1)
        self.assertEqual(result.loc[4,"usageUnknown"],1)

    def test_partial_probability_is_saved_without_inventing_duration(self):
        with tempfile.TemporaryDirectory() as name:
            root = Path(name)
            (root/"features").mkdir()
            rows = []
            for i in range(42):
                row = dict.fromkeys(FULL,1.)
                row.update(gameDate="2024-01-01" if i<40 else "2024-01-02",gameId=i,teamSeasonId=11,
                           playerId=i,actualH2Seconds=600. if i<10 else 0.)
                rows.append(row)
            pd.DataFrame(rows).to_pickle(root/"features/2024.pkl")
            with (patch.object(run,"probability_predict",return_value=np.array([.25,.25])) as probability,
                  patch.object(run,"duration_predict",return_value=np.array([200.,200.])) as duration):
                count,positive,players,packets = run.forecasts(root,2024,"ridge","2024-01-02",{"alpha":1.})
            self.assertEqual((count,positive,players),(40,10,2))
            self.assertEqual(probability.call_count,3)
            self.assertEqual(duration.call_count,1)
            packet = unpack(packets["hurdle_role_both"])
            np.testing.assert_array_equal(packet["probability"],[.25,.25])
            self.assertTrue(np.isnan(packet["positive_mean"]).all())
            self.assertTrue(np.isnan(packet["prediction"]).all())

    def test_components_reused_and_current_labels_do_not_enter_training(self):
        with tempfile.TemporaryDirectory() as name:
            root = Path(name)
            (root/"features").mkdir()
            rows = []
            for i in range(42):
                row = dict.fromkeys(FULL,1.)
                row.update(gameDate="2024-01-01" if i<40 else "2024-01-02",gameId=i,teamSeasonId=11,
                           playerId=i,actualH2Seconds=600. if i<40 else 1440.)
                rows.append(row)
            pd.DataFrame(rows).to_pickle(root/"features/2024.pkl")
            seen = []
            def duration(model,parameters,x,y,current,positive=False):
                seen.append((len(y),set(y),positive))
                return np.array([600.,600.])
            with (patch.object(run,"probability_predict",return_value=np.array([.7,.8])) as probability,
                  patch.object(run,"duration_predict",side_effect=duration)):
                _,_,_,packets = run.forecasts(root,2024,"ridge","2024-01-02",{"alpha":1.})
            self.assertEqual(probability.call_count,3)
            self.assertEqual(len(seen),4)
            self.assertTrue(all(count==40 and targets=={600.} for count,targets,_ in seen))
            for variant in packets:
                packet = unpack(packets[variant])
                if variant != "single_role":
                    np.testing.assert_array_equal(packet["prediction"],[420.,480.])


if __name__ == "__main__":
    unittest.main()
