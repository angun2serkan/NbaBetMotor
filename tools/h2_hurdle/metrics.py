"""Point, participation, distribution and paired game-cluster diagnostics."""
import numpy as np


def clustered(values,games):
    values = np.asarray(values,dtype=float)
    _,inverse = np.unique(games,return_inverse=True)
    count = int(inverse.max()+1) if len(values) else 0
    if count<2:
        return dict(lower=None,upper=None)
    mean = float(values.mean())
    centered = np.bincount(inverse,weights=values-mean)
    se = np.sqrt(count/(count-1)*np.square(centered).sum())/len(values)
    return dict(lower=mean-1.959963984540054*float(se),upper=mean+1.959963984540054*float(se))


def point(actual,prediction,reference,games):
    error = prediction-actual
    ae = np.abs(error)
    delta = ae-np.abs(reference-actual)
    return dict(players=len(actual),maeSeconds=float(ae.mean()),biasSeconds=float(error.mean()),
        underRate=float((error<0).mean()),overRate=float((error>0).mean()),exactRate=float((error==0).mean()),
        referenceMaeSeconds=float(np.abs(reference-actual).mean()),deltaMaeSeconds=float(delta.mean()),
        delta95=clustered(delta,games))


def auxiliary(actual,values):
    p,mu = values["probability"],values["positive_mean"]
    valid = np.isfinite(p)
    positive = actual>0
    clipped = np.clip(p[valid],1e-12,1-1e-12)
    outcome = positive[valid].astype(float)
    interval = values["scenario_supported"]
    condition = np.isfinite(mu) & positive
    expected_support = np.isfinite(values["expected"])
    median_support = np.isfinite(values["median"])
    result = dict(players=int(valid.sum()),playedPlayers=int(positive[valid].sum()),
        brierScore=float(np.square(p[valid]-positive[valid]).mean()) if valid.any() else None,
        logLoss=float((-outcome*np.log(clipped)-(1-outcome)*np.log1p(-clipped)).mean()) if valid.any() else None,
        conditionalPlayers=int(condition.sum()),
        conditionalMaeSeconds=float(np.abs(mu[condition]-actual[condition]).mean()) if condition.any() else None,
        expectedPlayers=int(expected_support.sum()),
        expectedMaeSeconds=float(np.abs(values["expected"][expected_support]-actual[expected_support]).mean()) if expected_support.any() else None,
        medianPlayers=int(median_support.sum()),
        medianMaeSeconds=float(np.abs(values["median"][median_support]-actual[median_support]).mean()) if median_support.any() else None,
        intervalPlayers=int(interval.sum()),
        intervalCoverage=float(((actual[interval]>=values["p10"][interval]) & (actual[interval]<=values["p90"][interval])).mean()) if interval.any() else None,
        meanIntervalWidthSeconds=float((values["p90"][interval]-values["p10"][interval]).mean()) if interval.any() else None,
        scenarioTeams=int(values.get("scenario_teams",0)),
        auxiliaryStage=values["auxiliaryStage"])
    calibration = []
    for i in range(10):
        chosen = valid & (p>=i/10) & ((p<(i+1)/10) if i<9 else (p<=1))
        if chosen.any():
            calibration.append(dict(key=str(i),label=f"{i*10}–{(i+1)*10}%",players=int(chosen.sum()),
                meanProbability=float(p[chosen].mean()),playedRate=float(positive[chosen].mean())))
    return result,calibration


def groups(frame,prediction,reference):
    actual = frame.actualH2Seconds.to_numpy()
    games = frame.gameId.to_numpy()
    means = frame.usagePastMean.to_numpy()
    rank = frame.usageRank.to_numpy()*16
    bucket = np.where(np.isfinite(means),np.floor(np.nan_to_num(means)/480),-1).astype(int)
    output = []
    for value in sorted(set(bucket)):
        selected = bucket==value
        label = "Geçmiş süre bilinmiyor" if value<0 else f"{value*8}–{(value+1)*8} dk"
        output.append(dict(grouping="minutes",key=str(value),label=label,
            **point(actual[selected],prediction[selected],reference[selected],games[selected])))
    for value in sorted(set(rank)):
        selected = rank==value
        output.append(dict(grouping="rank",key=str(int(value)),label=f"Sıra {int(value)}" if value else "Sıra bilinmiyor",
            **point(actual[selected],prediction[selected],reference[selected],games[selected])))
    for value in range(1,11):
        selected = (rank>0)&(rank<=value)
        if selected.any():
            output.append(dict(grouping="topk",key=str(value),label=f"İlk {value}",
                **point(actual[selected],prediction[selected],reference[selected],games[selected])))
    return output


def summary(frame,values,reference,source):
    result = dict(source,**point(frame.actualH2Seconds.to_numpy(),values["allocated"],reference,frame.gameId.to_numpy()),
        fallbackPlayers=int(values["fallback"].sum()),groups=groups(frame,values["allocated"],reference))
    result["auxiliary"],result["calibration"] = auxiliary(frame.actualH2Seconds.to_numpy(),values)
    result["seasons"] = [dict(season=int(year),**point(f.actualH2Seconds.to_numpy(),values["allocated"][f.index],
        reference[f.index],f.gameId.to_numpy())) for year,f in frame.groupby("seasonEndYear")]
    return result
