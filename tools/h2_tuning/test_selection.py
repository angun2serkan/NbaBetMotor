"""R13 guards against current outcomes, cross-season evidence and unmatched validation support."""
import unittest

import numpy as np
import pandas as pd

from metrics import Prediction
from selection import choose


POLICY = dict(minimumValidationDays=2,minimumValidationPlayerGames=4)


def inputs():
    f=pd.DataFrame(dict(gameDate=np.repeat(["2023-01-01","2023-01-02","2023-01-03","2023-01-04","2023-10-24"],2),
                        seasonEndYear=np.repeat([2023,2023,2023,2023,2024],2),actual=np.zeros(10)))
    forecasts = {key: Prediction(np.full(10,value),np.full(10,value),np.zeros(10,bool))
                 for key,value in (("default",100),("balanced",20),("flexible",60))}
    return f,forecasts


class SelectionTests(unittest.TestCase):
    def test_only_strictly_past_days_choose_and_new_season_resets(self):
        f,candidates=inputs()
        selected,timeline,choices=choose(f,candidates,np.ones(10,bool),POLICY,"default")
        self.assertEqual(list(choices.values()),["default","default","balanced","balanced","default"])
        self.assertEqual([t["priorDays"] for t in timeline],[0,1,2,3,0])
        self.assertEqual(timeline[2]["lastObservedDay"],"2023-01-02")
        np.testing.assert_array_equal(selected.allocated,[100,100,100,100,20,20,20,20,100,100])
        f.loc[f.gameDate >= "2023-01-03","actual"]=10000
        _,changed,_=choose(f,candidates,np.ones(10,bool),POLICY,"default")
        self.assertEqual(timeline[:3],changed[:3])

    def test_ineligible_roster_does_not_supply_validation_support(self):
        f,candidates=inputs()
        support=np.ones(10,bool)
        support[2:4]=False
        _,timeline,choices=choose(f,candidates,support,POLICY,"default")
        self.assertEqual(choices["2023-01-03"],"default")
        self.assertEqual(choices["2023-01-04"],"balanced")
        self.assertEqual(timeline[2]["priorPlayers"],2)

    def test_uses_distributed_error_and_deterministic_ties(self):
        f,candidates=inputs()
        candidates["default"].raw[:]=0
        candidates["flexible"].allocated[:]=20
        _,_,choices=choose(f,candidates,np.ones(10,bool),POLICY,"default")
        self.assertEqual(choices["2023-01-03"],"balanced")


if __name__ == "__main__":
    unittest.main()
