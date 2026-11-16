import unittest

from reference import BUDGET, CAP, SCALE, History, Observation, Summary, allocate, baseline, decimal_div, input_score


class ReferenceReplayTests(unittest.TestCase):
    def test_projection_adds_one_common_offset_and_rounds_ties_by_player_id(self):
        raw = {6:0, 3:1000*SCALE, 4:1000*SCALE, 5:1000*SCALE, 2:1000*SCALE, 1:1400*SCALE}
        # +352 on nonsaturated players after the first player reaches 24:00.
        actual = allocate(raw)
        self.assertEqual(actual, {1:1440, 2:1352, 3:1352, 4:1352, 5:1352, 6:352})
        tied = allocate({p:0 for p in reversed(range(1,8))})
        self.assertEqual([tied[p] for p in range(1,8)], [1029]*4+[1028]*3)
        self.assertEqual(sum(tied.values()), BUDGET)

    def test_boundary_and_order_near_a_fractional_tie(self):
        raw = {p:1000*SCALE for p in range(1,8)}
        raw[7] += 1
        shifted = allocate(raw)
        self.assertEqual(shifted[7],1029)
        self.assertEqual(shifted[4],1028)
        self.assertEqual(allocate({p:0 for p in range(5)}),{p:CAP for p in range(5)})
        self.assertIsNone(allocate({p:0 for p in range(4)}))
        self.assertIsNone(allocate({p:(None if p==2 else 0) for p in range(7)}))

    def test_bench_prior_applies_to_b0_but_normal_blend_uses_observed_h1(self):
        old = Summary(7,False,5,4,600*SCALE,True)
        predictions, sources, count = baseline(0,False,False,old,7,{})
        self.assertEqual((predictions,count),((120*SCALE,600*SCALE,150*SCALE),5))
        self.assertEqual(sources,("bench_role_prior","history_mixed","blend"))
        unknown, flags, _ = baseline(0,True,False,None,7,{})
        self.assertEqual(unknown,(120*SCALE,)*3)
        self.assertEqual(flags,("bench_role_prior","insufficient_history_b0","insufficient_history_b0"))
        self.assertEqual(baseline(None,False,True,old,7,{})[0], (None,600*SCALE,600*SCALE))

    def test_window_spans_transfers_but_not_older_than_previous_season(self):
        history = History()
        history.players[1].append(Observation(2022,7,True,900))
        history.players[1].append(Observation(2023,7,True,600))
        for i in range(9):
            history.players[1].append(Observation(2024,8,False,0))
        stats,_ = history.before_day(2024)
        self.assertEqual((stats[1].count,stats[1].current,stats[1].mean,stats[1].role),(10,9,60*SCALE,False))
        stats,_ = history.before_day(2025)
        self.assertEqual((stats[1].count,stats[1].current,stats[1].positive),(9,0,False))

    def test_shrinkage_uses_two_team_donors_before_league_and_keeps_dnp_zeros(self):
        history = History()
        for p, franchise, seconds in [(1,7,300),(2,7,600),(3,9,900),(4,7,0)]:
            history.players[p].extend(Observation(2024,franchise,False,seconds) for _ in range(1 if p==4 else 5))
        stats, priors = history.before_day(2024)
        raw, flags, count = baseline(240,True,False,stats[4],7,priors)
        self.assertEqual((raw[1],flags[1],count),(360*SCALE,'history_shrunk_team_role',1))
        raw, flags, _ = baseline(240,True,False,stats[4],8,priors)
        self.assertEqual((raw[1],flags[1]),(480*SCALE,'history_shrunk_league_role'))

    def test_exact_scale_and_decimal_rounding(self):
        self.assertEqual(input_score('123.000000000000000001'),123*SCALE+10**10)
        self.assertEqual(decimal_div(2*SCALE,3),6666666666666666666666666667)


if __name__ == "__main__":
    unittest.main()
