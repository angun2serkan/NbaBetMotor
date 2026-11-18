import unittest
import pandas as pd

from history import compute


class HistoryTests(unittest.TestCase):
    def test_same_day_zeros_team_change_and_exact_ties(self):
        f = pd.DataFrame([
            (1,1,1,2023,"2023-01-01",600,600,False),
            (1,1,2,2023,"2023-01-01",600,600,False),
            (2,1,1,2023,"2023-01-02",0,0,True),
            (2,1,2,2023,"2023-01-02",300,300,True),
            (3,1,1,2023,"2023-01-02",600,600,True),
            (4,1,1,2023,"2023-01-03",600,600,True),
            (5,2,1,2023,"2023-01-04",600,600,True),
        ],columns=["gameId","teamSeasonId","playerId","seasonEndYear","gameDate","h1Seconds","actualH2Seconds","isScored"])
        _,g = compute(f)
        first = g[(g.gameId==2)&(g.window==0)]
        self.assertEqual(first.past_count.tolist(),[1,1])
        self.assertEqual(first.usage_rank.tolist(),[1,1])
        same_day = g[(g.gameId==3)&(g.window==0)].iloc[0]
        self.assertEqual((same_day.past_count,same_day.past_total_seconds),(1,1200))
        third = g[(g.gameId==4)&(g.window==0)].iloc[0]
        self.assertEqual((third.past_count,third.past_total_seconds),(3,2400))
        moved = g[(g.gameId==5)&(g.window==0)].iloc[0]
        self.assertEqual(moved.past_count,0)
        self.assertIsNone(moved.fraction)

    def test_windows_count_roster_records_preserving_invalid_pairs(self):
        rows = [(i,1,1,2023,f"2023-01-{i:02}",60*i,60*i,True) for i in range(1,8)]
        rows[1] = (2,1,1,2023,"2023-01-02",None,120,True)
        f = pd.DataFrame(rows,columns=["gameId","teamSeasonId","playerId","seasonEndYear","gameDate","h1Seconds","actualH2Seconds","isScored"])
        _,g = compute(f)
        last = g[(g.gameId==7)&(g.window==5)].iloc[0]
        self.assertEqual(last.past_count,4)
        self.assertEqual(last.past_total_seconds,120*(3+4+5+6))
        self.assertEqual(last.last_observed_day,"2023-01-06")


if __name__ == "__main__":
    unittest.main()
