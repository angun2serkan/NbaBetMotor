"""Choose before revealing a day's errors, resetting validation evidence each season."""
import numpy as np

from metrics import concatenate_selection


def choose(frame, candidates, eligible, policy, default):
    """Return a dated policy stream and its exact earlier-day evidence.

    `eligible` holds a matched complete roster mask for preset selection and the
    entire operational population for feature/model selection. Current targets
    are used only after the choice has been recorded.
    """
    order = list(candidates)
    target = frame.actual.to_numpy(dtype=float)
    days = frame.gameDate.to_numpy()
    years = frame.seasonEndYear.to_numpy()
    grid = {day: np.flatnonzero(days == day) for day in np.unique(days)}
    choices, timeline = {}, []
    last_year = None
    for day, today in grid.items():
        year = int(years[today[0]])
        if last_year != year:
            total_error = {key: 0. for key in order}
            prior_players = prior_days = 0
            last_day = None
            last_year = year
        supported = prior_days >= policy["minimumValidationDays"] and prior_players >= policy["minimumValidationPlayerGames"]
        selected = min(order, key=lambda key: total_error[key]) if supported else default
        choices[day] = selected
        timeline.append(dict(day=str(day), season=year, selected=selected,
                             reason="best_prior_mae" if supported else "default_insufficient_history",
                             priorDays=prior_days, priorPlayers=prior_players, lastObservedDay=last_day,
                             scores=[dict(id=key, mae=total_error[key]/prior_players if prior_players else None,
                                          players=prior_players) for key in order]))
        validation = today[eligible[today]]
        if len(validation):
            prior_players += len(validation)
            prior_days += 1
            for key, forecast in candidates.items():
                total_error[key] += float(np.abs(forecast.allocated[validation]-target[validation]).sum())
            last_day = str(day)
    result = concatenate_selection(candidates, choices, grid, len(frame))
    return result, timeline, choices
