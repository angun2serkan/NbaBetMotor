"""Validate the report contract on matched four-season forecasts with partial player availability."""
from pathlib import Path
import unittest
from unittest.mock import patch
import uuid

import numpy as np
import pandas as pd

import publish
from metrics import all_learned
from study import FEATURE_SETS,MODELS,PRESETS


class RuntimeConnection:
    def execute(self,*args):
        return self

    def fetchall(self):
        return [(m,f,p,28,28.,1.) for m in MODELS for f in FEATURE_SETS for p in PRESETS]


class PublicationTests(unittest.TestCase):
    def test_all_49_archives_and_two_populations_close_over_the_same_candidates(self):
        records=[]
        for year in (2023,2024,2025,2026):
            for day in range(1,8):
                for player in range(6):
                    records.append(dict(gameDate=f"{year}-01-{day:02}",gameId=year*100+day,teamSeasonId=year,
                        playerId=player,seasonEndYear=year,group="starter" if player<5 else "bench_zero",actual=1200,
                        b2Raw=1200.,b2Exact=1200*10**28,b2Allocated=1200,margin=2.,h1Fouls=1.,isTransfer=player==5,
                        teamAppearances=0,aheadAbsent=False))
        frame=pd.DataFrame(records)
        frame["teamIndex"]=frame.groupby(["gameId","teamSeasonId"],sort=False).ngroup()
        teams=list(frame.groupby("teamIndex",sort=True).indices.values())
        support={k:np.ones(len(frame),bool) for k in FEATURE_SETS}
        missing=np.zeros(len(frame),bool)
        missing[5]=True
        support["wide"]=all_learned(frame,missing)
        common=support["wide"].copy()
        settings=dict(featureColumns={k:["x"] for k in FEATURE_SETS},selectionPolicy=dict(minimumValidationDays=2,
            minimumValidationPlayerGames=4),presetOrder=list(PRESETS),presets={m:{p:{"value":1} for p in PRESETS} for m in MODELS},sources={})
        def read(_conn,_run,_model,feature_set,preset,_frame):
            raw=np.full(len(frame),1200.)
            if feature_set=="wide":
                raw[5]=np.nan
            return raw,"hash"
        run=uuid.uuid4()
        with patch.object(publish,"load_source",return_value=(frame,teams,support,common,{})),patch.object(publish,"read_candidate",side_effect=read):
            doc,slices,candidates,choices=publish.evaluate(RuntimeConnection(),run,uuid.uuid4(),settings,Path("unused"))
        self.assertEqual(len(slices),25)
        self.assertEqual(len(choices),28*17)
        self.assertEqual(doc["scope"]["eligiblePlayerGames"],168)
        self.assertEqual(doc["scope"]["commonPlayerGames"],162)
        self.assertEqual(len(slices[0,"all"]["rows"]),24)
        self.assertEqual(len(slices[0,"all"]["adaptiveRows"]),4)
        reports=list(publish.reports(run,doc,slices,candidates))
        self.assertEqual(len(reports),49)
        self.assertEqual(len({r[0] for r in reports}),49)
        self.assertEqual([r[1] for r in reports].count("candidate"),36)
        self.assertEqual([r[1] for r in reports].count("tuned"),12)
        for row in slices[0,"all"]["rows"]:
            self.assertEqual(row["common"]["players"],162)
            self.assertEqual(row["common"]["fallbackPlayers"],0)
            self.assertEqual(row["operational"]["players"],168)
            self.assertEqual(row["operational"]["allocatedMae"],0.)


if __name__=="__main__":
    unittest.main()
