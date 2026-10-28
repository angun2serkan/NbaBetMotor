namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Pure season aggregation; closure is an explicit attestation from the future capture/readiness layer.</summary>
public sealed class SeasonCardCalculator
{
    public SeasonCardResult Calculate(long playerId, int seasonEndYear, IEnumerable<CardGameInput> games,
        bool isSeasonClosed)
    {
        if (!isSeasonClosed)
            throw new ArgumentException("A fixed reference card requires verified season closure.", nameof(isSeasonClosed));
        var selected = CardCalculationEngine.Select(playerId, seasonEndYear, games);
        var summary = CardCalculationEngine.Summarize(selected, null, null, daily: false);
        return new(playerId, seasonEndYear, CardCalculationProfile.SeasonVersion,
            CardCalculationProfile.CalculatorVersion, true, selected.Length == 0 ? "no_history"
                : summary.GamesPlayed == 0 ? "no_played_games" : "ready", summary,
            CardCalculationEngine.Stints(selected), CardCalculationEngine.Issues(
                CardCalculationEngine.GameIssues(selected).Concat(summary.Halves.Values.SelectMany(h => h.Issues))));
    }
}
