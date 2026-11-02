namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Builds a player/day prefix with no I/O, wall clock or mutable shared state.</summary>
public sealed class DailyStateCalculator
{
    public DailyStateResult Calculate(long playerId, int targetSeasonEndYear, DateOnly asOfDateExclusive,
        IEnumerable<CardGameInput> games, SeasonCardResult? annualReference = null,
        string profileVersion = CardCalculationProfile.DailyVersion)
    {
        DailyRosterDatePolicy.ValidateVersion(profileVersion);
        if (targetSeasonEndYear is < 2 or > 9998) throw new ArgumentOutOfRangeException(nameof(targetSeasonEndYear));
        if (asOfDateExclusive < new DateOnly(targetSeasonEndYear - 1, 10, 1)
            || asOfDateExclusive > new DateOnly(targetSeasonEndYear, 10, 1))
            throw new ArgumentOutOfRangeException(nameof(asOfDateExclusive), "Cutoff must belong to the target season.");
        if (annualReference is not null && (annualReference.PlayerId != playerId
            || annualReference.SeasonEndYear != targetSeasonEndYear - 1 || !annualReference.IsSeasonClosed
            || !CardCalculationProfile.IsSupportedSeasonVersion(annualReference.ProfileVersion)
            || annualReference.CalculatorVersion != CardCalculationProfile.CalculatorVersion
            || annualReference.Summary.LatestObservedDate >= asOfDateExclusive))
            throw new ArgumentException("Reference must be the same player's compatible, closed previous season.", nameof(annualReference));
        var selected = CardCalculationEngine.Select(playerId, targetSeasonEndYear, games, asOfDateExclusive,
            allowSameDateRoster: true);
        var orderIssues = DailyRosterDatePolicy.Validate(selected, profileVersion);
        var summary = CardCalculationEngine.Summarize(selected, null, annualReference, daily: true);
        var windows = CardCalculationProfile.WindowLengths.ToDictionary(n => n,
            n => CardCalculationEngine.Summarize(selected, n, annualReference, daily: true));
        return new(playerId, targetSeasonEndYear, asOfDateExclusive, profileVersion,
            CardCalculationProfile.CalculatorVersion, selected.Length == 0 ? "empty_current_season"
                : summary.GamesPlayed == 0 ? "no_played_games" : "ready",
            annualReference is null ? "annual_reference_missing" : "available", annualReference?.SeasonEndYear,
            summary, CardCalculationEngine.Freeze(windows), CardCalculationEngine.Differences(windows),
            orderIssues.Count == 0 ? CardCalculationEngine.Stints(selected) : Array.AsReadOnly(Array.Empty<CardTeamStint>()),
            CardCalculationEngine.Issues(CardCalculationEngine.GameIssues(selected)
                .Concat(summary.Halves.Values.SelectMany(h => h.Issues)).Concat(orderIssues)),
            summary.LatestObservedDate.HasValue ? asOfDateExclusive.DayNumber - summary.LatestObservedDate.Value.DayNumber : null,
            summary.LatestPlayedDate.HasValue ? asOfDateExclusive.DayNumber - summary.LatestPlayedDate.Value.DayNumber : null);
    }
}
