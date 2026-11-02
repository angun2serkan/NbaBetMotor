namespace NbaBetMotor.Application.PlayerCards;

/// <summary>
/// Same-date IDs are canonical serialization, not chronology. V3 permits only inactive groups
/// whose complete roster contribution is interchangeable at every rank and window boundary.
/// </summary>
internal static class DailyRosterDatePolicy
{
    internal static void ValidateVersion(string profileVersion)
    {
        if (!CardCalculationProfile.IsSupportedDailyVersion(profileVersion))
            throw new ArgumentException("Unsupported daily calculation profile.", nameof(profileVersion));
    }

    internal static IReadOnlyList<CardIssue> Validate(IEnumerable<ProjectedCardGame> games, string profileVersion)
    {
        ValidateVersion(profileVersion);
        var issues = new List<CardIssue>();
        foreach (var group in games.GroupBy(game => (game.Source.PlayerId, game.Source.GameDate))
            .Where(group => group.Count() > 1))
        {
            var members = group.ToArray();
            if (profileVersion != CardCalculationProfile.DailyVersion || !EquivalentInactive(members))
                throw new SameDateRosterAmbiguousException(group.Key.PlayerId, group.Key.GameDate,
                    members.Select(game => game.Source.GameId));
            foreach (var member in members)
            {
                issues.Add(new("same_date_roster_order_ambiguous", GameId: member.Source.GameId));
                issues.Add(new("same_date_inactive_rosters_equivalent", GameId: member.Source.GameId));
            }
        }
        if (issues.Count > 0) issues.Add(new("team_stints_unavailable_same_date"));
        return CardCalculationEngine.Issues(issues);
    }

    private static bool EquivalentInactive(ProjectedCardGame[] games)
    {
        if (games.Any(game => game.Source.Participation != CardParticipation.Inactive
            || game.Source.IsStarter == true || !CardCalculationEngine.IsParticipationKnown(game)
            // Incomplete period projection deliberately hides source counts. Inspect the raw rows too,
            // so an inconsistent inactive label cannot conceal evidence of participation.
            || game.Source.Periods.Any(period => period.Stats is null || period.Participated == true
                || CardCalculationEngine.Metrics.Any(metric => metric.Read(period.Stats) is { } value && value != 0m))))
            return false;

        // Inactive rows never enter played windows. The remaining numeric roster contributions
        // are known nonparticipation (0/1), and nullable H1/H2 minutes. Null and zero differ.
        return games.All(game => game.H1.Stats.SecondsPlayed == games[0].H1.Stats.SecondsPlayed
            && game.H2.Stats.SecondsPlayed == games[0].H2.Stats.SecondsPlayed);
    }
}
