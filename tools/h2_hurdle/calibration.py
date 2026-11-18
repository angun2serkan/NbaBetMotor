"""Online evidence is updated only after every forecast on its NBA date is committed."""
from collections import defaultdict

import numpy as np

from study import CORRECTION_STRENGTHS,CORRECTION_WIDTHS,SETTINGS


class ProbabilityCalibration:
    def __init__(self):
        self.x,self.y = [],[]
        self.last_day = None

    def before(self):
        positives = sum(self.y)
        supported = (len(self.y)>=SETTINGS["minimumCalibrationPlayers"] and
                     min(positives,len(self.y)-positives)>=SETTINGS["minimumCalibrationClass"])
        estimator = None
        if supported:
            from sklearn.isotonic import IsotonicRegression
            estimator = IsotonicRegression(y_min=0,y_max=1,out_of_bounds="clip")
            estimator.fit(self.x,self.y)
        note = dict(players=len(self.y),positivePlayers=positives,lastObservedDay=self.last_day,
                    calibrated=supported,
                    thresholdsX=estimator.X_thresholds_.tolist() if estimator is not None else [],
                    thresholdsY=estimator.y_thresholds_.tolist() if estimator is not None else [])
        return estimator,note

    def observe(self,day,probability,actual):
        valid = np.isfinite(probability)
        self.x.extend(probability[valid].tolist())
        self.y.extend((actual[valid]>0).astype(int).tolist())
        if valid.any():
            self.last_day = str(day)


def interval_score(lower,upper,actual):
    return upper-lower+10*np.maximum(lower-actual,0)+10*np.maximum(actual-upper,0)


class ScaleCalibration:
    def __init__(self,scales):
        self.scales = scales
        self.scores = np.zeros(len(scales))
        self.players,self.days = 0,0
        self.last_day = None

    def before(self):
        supported = self.players>=SETTINGS["minimumValidationPlayers"] and self.days>=SETTINGS["minimumValidationDays"]
        chosen = int(np.argmin(self.scores)) if supported else 0
        return chosen,dict(players=self.players,days=self.days,lastObservedDay=self.last_day,
            selectedScale=self.scales[chosen],reason="prior_interval_score" if supported else "default",
            scores=[dict(scale=s,meanScore=float(v/self.players) if self.players else None)
                    for s,v in zip(self.scales,self.scores,strict=True)])

    def observe(self,day,summaries,actual):
        if not len(actual):
            return
        for i,item in enumerate(summaries):
            self.scores[i] += float(interval_score(item["p10"],item["p90"],actual).sum())
        self.players += len(actual)
        self.days += 1
        self.last_day = str(day)


def labels(means,width):
    result = np.full(len(means),-1,dtype=int)
    valid = np.isfinite(means)
    result[valid] = np.minimum((means[valid]//(60*width)).astype(int),int(np.ceil(48/width))-1)
    return result


class GroupCorrection:
    def __init__(self):
        self.errors = {width:defaultdict(list) for width in CORRECTION_WIDTHS}
        self.keys = ["none"]+[f"{w}/{s}" for w in CORRECTION_WIDTHS for s in CORRECTION_STRENGTHS]
        self.loss = dict.fromkeys(self.keys,0.)
        self.players,self.days,self.learned = 0,0,0
        self.last_day = None

    def before(self,raw,means,fallback):
        predictions = {"none":raw.copy()}
        groups = {}
        for width in CORRECTION_WIDTHS:
            bucket = labels(means,width)
            delta = np.zeros(len(raw))
            support = {}
            for group in np.unique(bucket):
                previous = self.errors[width][group]
                n = len(previous)
                correction = (float(np.median(previous))*n/(n+SETTINGS["correctionShrinkage"])
                              if n>=SETTINGS["correctionMinimumGroup"] else 0.)
                delta[bucket==group] = correction
                support[str(group)] = dict(players=n,correctionSeconds=correction)
            delta[fallback] = 0
            groups[str(width)] = support
            for strength in CORRECTION_STRENGTHS:
                predictions[f"{width}/{strength}"] = np.clip(raw+strength*delta,0,1440)
        adequate = self.days>=SETTINGS["minimumValidationDays"] and self.learned>=SETTINGS["minimumValidationPlayers"]
        chosen = min(self.keys,key=self.loss.get) if adequate else "none"
        note = dict(selected=chosen,players=self.players,directPlayers=self.learned,days=self.days,
                    lastObservedDay=self.last_day,reason="prior_mae" if adequate else "default",
                    scores=[dict(id=k,mae=v/self.players if self.players else None) for k,v in self.loss.items()],
                    groups=groups)
        return predictions,chosen,note

    def observe(self,day,candidates,raw,actual,means,fallback):
        direct = ~fallback
        for width in CORRECTION_WIDTHS:
            bucket = labels(means,width)
            for group in np.unique(bucket[direct]):
                selected = direct & (bucket==group)
                self.errors[width][group].extend((actual[selected]-raw[selected]).tolist())
        if direct.any():
            for key,pred in candidates.items():
                self.loss[key] += float(np.abs(pred-actual).sum())
            self.players += len(actual)
            self.learned += int(direct.sum())
            self.days += 1
            self.last_day = str(day)
