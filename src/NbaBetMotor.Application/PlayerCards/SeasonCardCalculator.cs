namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Pure season aggregation; closure is an explicit attestation from the future capture/readiness layer.</summary>
public sealed class SeasonCardCalculator
{
    public SeasonCardResult Calculate(long playerId, int seasonEndYear, IEnumerable<CardGameInput> games,
        bool isSeasonClosed)
    {
        if (!isSeasonClosed)
            throw new ArgumentException("A fixed reference card requires verified season closure.", nameof(isSeasonClosed));
        var selected = CardCalculationEngine.Select(playerId, seasonEndYear, games, allowSameDateRoster: true);
        var summary = CardCalculationEngine.Summarize(selected, null, null, daily: false);
        var ambiguousDates = selected.GroupBy(game => game.Source.GameDate).Where(group => group.Count() > 1).ToArray();
        var orderIssues = ambiguousDates.SelectMany(group => group.Select(game =>
            new CardIssue("same_date_roster_order_ambiguous", GameId: game.Source.GameId))).ToArray();
        return new(playerId, seasonEndYear, CardCalculationProfile.SeasonVersion,
            CardCalculationProfile.CalculatorVersion, true, selected.Length == 0 ? "no_history"
                : summary.GamesPlayed == 0 ? "no_played_games" : "ready", summary,
            ambiguousDates.Length == 0 ? CardCalculationEngine.Stints(selected) : Array.AsReadOnly(Array.Empty<CardTeamStint>()),
            CardCalculationEngine.Issues(CardCalculationEngine.GameIssues(selected)
                .Concat(summary.Halves.Values.SelectMany(h => h.Issues)).Concat(orderIssues)
                .Concat(ambiguousDates.Length == 0 ? [] : new[] { new CardIssue("team_stints_unavailable_same_date") })));
    }
}
