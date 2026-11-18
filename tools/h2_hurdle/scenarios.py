"""Frozen, chronological joint team forecast distribution.

All state comes from completed earlier NBA dates. Gates are sampled from an
independent Bernoulli law conditioned exactly on >=5 players, rather than forcing
an arbitrary top five into each draw. Positive residuals are sampled as whole
prior team blocks. Each draw is projected on the active-only bounded simplex.
"""
from collections import deque
import hashlib
import time

import numpy as np

from calibration import ProbabilityCalibration,ScaleCalibration
from study import SCENARIO_COUNT,SCALES,SETTINGS


def stable_seed(*parts):
    return int.from_bytes(hashlib.sha256("/".join(map(str,(42,*parts))).encode()).digest()[:8],"little")


def conditional_gates(probability,uniforms,minimum=5):
    """Exact sequential sample of Bernoulli(p) | sum >= minimum."""
    p = np.clip(np.asarray(probability,dtype=float),0,1)
    n = len(p)
    if n<minimum or np.count_nonzero(p)<minimum:
        return None
    suffix = np.zeros((n+1,minimum+1))
    suffix[:,0] = 1
    for i in range(n-1,-1,-1):
        suffix[i,1:] = p[i]*suffix[i+1,:-1]+(1-p[i])*suffix[i+1,1:]
    if suffix[0,minimum]<=0:
        return None
    active = np.zeros(uniforms.shape,dtype=bool)
    counts = np.zeros(len(uniforms),dtype=int)
    for i in range(n):
        need = np.maximum(minimum-counts,0)
        denominator = suffix[i,need]
        numerator = p[i]*suffix[i+1,np.maximum(need-1,0)]
        chance = np.divide(numerator,denominator,out=np.zeros_like(numerator),where=denominator>0)
        active[:,i] = uniforms[:,i]<np.clip(chance,0,1)
        counts += active[:,i]
    assert (counts>=minimum).all()
    return active


def project_draws(scores,active,player_ids):
    """Exact float breakpoint L2 projection; integer largest remainder to 7200.

    A sorted breakpoint sweep costs O(draws*n*log(n)), avoiding repeated
    bisection. Inactive players stay exactly zero; active players get >=1 sec.
    """
    scores = np.asarray(scores,dtype=float)
    active = np.asarray(active,dtype=bool)
    d,n = scores.shape
    counts = active.sum(axis=1)
    if np.any(counts<5):
        raise ValueError("A team draw needs at least five active players")
    low = np.where(active,1-scores,np.inf)
    high = np.where(active,1440-scores,np.inf)
    breaks = np.concatenate((low,high),axis=1)
    changes = np.concatenate((active.astype(int),-active.astype(int)),axis=1)
    order = np.argsort(breaks,axis=1,kind="stable")
    points = np.take_along_axis(breaks,order,axis=1)
    delta = np.take_along_axis(changes,order,axis=1)
    slope = np.cumsum(delta,axis=1)
    finite = np.isfinite(points)
    width = np.zeros_like(points)
    np.subtract(points[:,1:],points[:,:-1],out=width[:,1:],where=finite[:,1:] & finite[:,:-1])
    values = counts[:,None]+np.cumsum(np.concatenate((np.zeros((d,1)),slope[:,:-1]*width[:,1:]),axis=1),axis=1)
    # The segment after the last breakpoint <= budget contains the root.
    eligible = finite & (values<7200-1e-8) & (slope>0)
    index = np.max(np.where(eligible,np.arange(2*n)[None,:],-1),axis=1)
    index = np.maximum(index,0)
    row = np.arange(d)
    shift = points[row,index]+(7200-values[row,index])/np.maximum(slope[row,index],1)
    real = np.where(active,np.clip(scores+shift[:,None],1,1440),0.)
    # Exactly five active players are all capped, independent of input scores.
    real[counts==5] = np.where(active[counts==5],1440,0)
    integral = np.floor(real+1e-10).astype(np.int64)
    remainder = 7200-integral.sum(axis=1)
    fractions = real-integral
    # IDs provide an immutable tie breaker; lexsort handles each row separately.
    ranks = np.argsort(np.argsort(np.asarray(player_ids),kind="stable"),kind="stable")
    order = np.lexsort((np.broadcast_to(ranks,(d,n)),-fractions),axis=1)
    extra = np.zeros((d,n),dtype=np.int64)
    extra[np.arange(d)[:,None],order] = np.arange(n)[None,:]<remainder[:,None]
    result = integral+extra
    if not ((result.sum(axis=1)==7200).all() and (result<=1440).all() and
            (result[active]>=1).all() and (result[~active]==0).all()):
        raise AssertionError("Invalid constrained scenario")
    return result.astype("<u2")


def summarize(draws):
    probability = (draws>0).mean(axis=0)
    mean = draws.mean(axis=0)
    quantiles = np.quantile(draws,[.1,.5,.9],axis=0,method="linear")
    positive_mean = np.divide(mean,probability,out=np.full_like(mean,np.nan),where=probability>0)
    return dict(probability=probability,positive_mean=positive_mean,expected=mean,
                p10=quantiles[0],median=quantiles[1],p90=quantiles[2])


def margin_band(margin):
    value = abs(float(margin))
    if not np.isfinite(value):
        return -1
    return 0 if value<5 else 1 if value<10 else 2 if value<20 else 3


class JointState:
    def __init__(self):
        self.probability = ProbabilityCalibration()
        self.scale = ScaleCalibration(SCALES)
        self.blocks = deque(maxlen=SETTINGS["maximumResidualTeams"])
        self.days = set()
        self.last_day = None

    def before(self):
        estimator,pnote = self.probability.before()
        chosen,snote = self.scale.before()
        residuals = sum(len(b[1]) for b in self.blocks)
        supported = (len(self.blocks)>=SETTINGS["minimumScenarioTeams"] and
                     residuals>=SETTINGS["minimumPositiveResiduals"] and
                     len(self.days)>=SETTINGS["minimumValidationDays"])
        note = dict(supported=supported,teams=len(self.blocks),positiveResiduals=residuals,
                    dates=len(self.days),lastObservedDay=max([d for d in (self.last_day,pnote["lastObservedDay"],snote["lastObservedDay"]) if d],default=None),
                    probability=pnote,scale=snote,residualWindow="most recent 512 eligible team blocks")
        return estimator,chosen,note

    def team(self,key,player_ids,probability,positive_mean,means,margin,frozen):
        estimator,chosen,note = frozen
        if not note["supported"] or not np.isfinite(probability).all() or not np.isfinite(positive_mean).all():
            return None
        p = np.clip(probability,0,1)
        if estimator is not None:
            p = estimator.predict(p)
        rng = np.random.default_rng(stable_seed(*key))
        gates = conditional_gates(p,rng.random((SCENARIO_COUNT,len(p))))
        if gates is None:
            return None
        band = margin_band(margin)
        matching = [r for b,r in self.blocks if b==band]
        pool = matching if len(matching)>=SETTINGS["minimumScenarioTeams"] else [r for _,r in self.blocks]
        selected = rng.integers(0,len(pool),SCENARIO_COUNT)
        # Current active role order -> prior positive-player role quantiles.
        role = np.lexsort((np.asarray(player_ids),-np.nan_to_num(means,nan=-1)))
        rank = np.argsort(role)
        active_role = gates[:,role]
        quantile = (np.cumsum(active_role,axis=1)-.5)/active_role.sum(axis=1)[:,None]
        residual = np.zeros_like(gates,dtype=float)
        for d,block_index in enumerate(selected):
            previous = pool[block_index]
            position = np.minimum((np.maximum(quantile[d],0)*len(previous)).astype(int),len(previous)-1)
            residual[d] = previous[position][rank]
        summaries,draws = [],[]
        for scale in SCALES:
            value = project_draws(np.clip(positive_mean[None,:]+scale*residual,1,1440),gates,player_ids)
            draws.append(value)
            summaries.append(summarize(value))
        return dict(draws=draws[chosen],summary=summaries[chosen],candidates=summaries,
                    contextTeams=len(pool),context="margin_band" if len(matching)>=20 else "all_prior")

    def observe(self,day,teams,probability,actual,scale_summaries):
        # All predictions for the NBA date must have been saved before this call.
        self.probability.observe(day,probability,actual)
        for team in teams:
            valid = (team["actual"]>0) & np.isfinite(team["positive_mean"])
            if valid.any() and np.isfinite(team["probability"]).all():
                order = np.lexsort((team["player_ids"][valid],-np.nan_to_num(team["means"][valid],nan=-1)))
                residual = (team["actual"][valid]-team["positive_mean"][valid])[order]
                self.blocks.append((margin_band(team["margin"]),residual))
                self.days.add(str(day))
                self.last_day = str(day)
        if scale_summaries:
            summaries = [{key:np.concatenate([s[0][i][key] for s in scale_summaries])
                          for key in ("p10","p90")} for i in range(len(SCALES))]
            self.scale.observe(day,summaries,np.concatenate([s[1] for s in scale_summaries]))
