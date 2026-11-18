"""Meaningful probability/projection and chronological state verification."""
import itertools
import unittest
import numpy as np

from calibration import GroupCorrection,ProbabilityCalibration,ScaleCalibration
from scenarios import conditional_gates,project_draws,summarize,JointState
from study import SCENARIO_COUNT,SCALES


class JointDistributionTests(unittest.TestCase):
    def test_conditioned_gate_law_matches_exact_enumeration(self):
        p = np.array([0.,.1,.4,.65,.85,.95,1.])
        states = np.array(list(itertools.product((0,1),repeat=len(p))))
        mass = np.prod(np.where(states,p,1-p),axis=1)
        mass[states.sum(axis=1)<5] = 0
        expected = (mass[:,None]*states).sum(axis=0)/mass.sum()
        gates = conditional_gates(p,np.random.default_rng(42).random((50000,len(p))))
        np.testing.assert_allclose(gates.mean(axis=0),expected,atol=.006)
        self.assertTrue((gates.sum(axis=1)>=5).all())
        self.assertFalse(gates[:,0].any())
        self.assertTrue(gates[:,-1].all())
        self.assertIsNone(conditional_gates(np.zeros(8),np.zeros((256,8))))

    def test_integer_active_projection_matches_independent_bisection(self):
        rng = np.random.default_rng(42)
        n = 16
        scores = rng.normal(600,1000,(2000,n))
        gates = conditional_gates(np.linspace(.1,.99,n),rng.random(scores.shape))
        projected = project_draws(scores,gates,np.arange(n)[::-1])
        lo,hi = np.full(len(scores),-10000.),np.full(len(scores),10000.)
        for _ in range(60):
            mid = (lo+hi)/2
            totals = np.where(gates,np.clip(scores+mid[:,None],1,1440),0).sum(axis=1)
            lo = np.where(totals<7200,mid,lo)
            hi = np.where(totals<7200,hi,mid)
        expected = np.where(gates,np.clip(scores+((lo+hi)/2)[:,None],1,1440),0)
        np.testing.assert_array_equal(projected.sum(axis=1),7200)
        self.assertTrue((projected[gates]>=1).all())
        self.assertTrue((projected[~gates]==0).all())
        self.assertTrue((projected<=1440).all())
        self.assertLess(np.abs(projected-expected).max(),1.000001)
        np.testing.assert_array_equal(projected,project_draws(scores,gates,np.arange(n)[::-1]))

    def test_marginals_are_same_distribution_and_preserve_zero_atoms(self):
        rng = np.random.default_rng(2)
        gates = conditional_gates(np.linspace(.05,.99,15),rng.random((256,15)))
        draws = project_draws(rng.normal(600,300,(256,15)),gates,np.arange(15))
        out = summarize(draws)
        np.testing.assert_array_equal(out['probability'],gates.mean(axis=0))
        np.testing.assert_array_equal(out['expected'],draws.mean(axis=0))
        np.testing.assert_allclose(out['positive_mean']*out['probability'],out['expected'])
        self.assertEqual(out['expected'].sum(),7200)
        np.testing.assert_array_equal(out['p10'],np.quantile(draws,.1,axis=0))
        np.testing.assert_array_equal(out['median'],np.median(draws,axis=0))
        self.assertTrue((draws==0).any())

    def test_joint_support_and_snapshot_are_strictly_prior(self):
        state = JointState()
        self.assertFalse(state.before()[2]['supported'])
        ids=np.arange(12); p=np.linspace(.2,.99,12); mu=np.linspace(100,1200,12)
        actual=np.array([0,0,0,100,300,500,600,700,800,1200,1400,1600])
        # Inputs in this state test need not themselves be a 120 minute target.
        teams=[dict(player_ids=ids,probability=p,positive_mean=mu,means=mu,margin=5,actual=actual) for _ in range(4)]
        for i in range(5):
            state.observe(f'2023-01-{i+1:02}',teams,np.tile(p,4),np.tile(actual,4),[])
        frozen=state.before()
        self.assertTrue(frozen[2]['supported'])
        a=state.team((2023,'ridge','joint_role',1,2),ids,p,mu,mu,5,frozen)
        b=state.team((2023,'ridge','joint_role',1,2),ids,p,mu,mu,5,frozen)
        np.testing.assert_array_equal(a['draws'],b['draws'])
        self.assertEqual(frozen[2]['lastObservedDay'],'2023-01-05')
        self.assertIsNone(state.team((2023,1),ids,p,np.full(12,np.nan),mu,5,frozen))


class ChronologyTests(unittest.TestCase):
    def test_correction_selection_uses_only_completed_dates(self):
        correction=GroupCorrection()
        raw=np.full(30,600.);means=np.full(30,1800.);fallback=np.zeros(30,dtype=bool)
        for d in range(5):
            candidates,chosen,note=correction.before(raw,means,fallback)
            self.assertEqual(note['days'],d)
            correction.observe(f'2023-01-{d+1:02}',candidates,raw,np.full(30,700.),means,fallback)
        a,chosen,note=correction.before(raw,means,fallback)
        self.assertNotEqual(chosen,'none')
        self.assertEqual(note['lastObservedDay'],'2023-01-05')
        self.assertTrue((a[chosen]>raw).all())
        # A later observation cannot mutate a saved before-date decision.
        saved=a[chosen].copy()
        correction.observe('2023-01-06',a,raw,np.zeros(30),means,fallback)
        np.testing.assert_array_equal(a[chosen],saved)
        self.assertEqual(note['lastObservedDay'],'2023-01-05')

    def test_partial_probability_and_interval_selection_support(self):
        calibration=ProbabilityCalibration()
        calibration.observe('2023-01-01',np.array([.1,np.nan,.8]),np.array([0,1,1]))
        estimator,note=calibration.before()
        self.assertIsNone(estimator);self.assertEqual(note['players'],2)
        scale=ScaleCalibration(SCALES)
        for d in range(5):
            scale.observe(f'2023-01-{d+1:02}',[
                dict(p10=np.zeros(30),p90=np.full(30,10)),
                dict(p10=np.full(30,4),p90=np.full(30,6)),
                dict(p10=np.zeros(30),p90=np.full(30,20))],np.full(30,5))
        selected,note=scale.before()
        self.assertEqual(selected,1);self.assertEqual(note['selectedScale'],.75)


if __name__=='__main__':
    unittest.main()
