namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>Same calculator and independent played/roster windows as the published player-day timeline.
/// Only the supplied player's completed earlier observations enter this prefix.</summary>
public sealed class PlayerCardPrefix(long playerId, int seasonEndYear, SeasonCardResult? annualReference)
{
    private readonly HistoricalPlayerDayAccumulator totals = new(playerId, seasonEndYear, annualReference, CardCalculationProfile.DailyVersion);
    private DateOnly? latest;

    public void Append(IEnumerable<CardGameInput> source)
    {
        var projected = source.OrderBy(g => g.GameDate).ThenByDescending(g => g.GameId).Select(g =>
        {
            if (g.PlayerId != playerId || g.SeasonEndYear != seasonEndYear || !g.IsFinal
                || !g.CountsTowardRegularSeason || g.GameType != "regular_season" || g.GameDate <= latest)
                throw new ArgumentException("Invalid player, season or date in card prefix.");
            return ScopeProjector.Project(g);
        }).ToArray();
        DailyRosterDatePolicy.Validate(projected, CardCalculationProfile.DailyVersion);
        foreach (var row in projected) totals.Add(row);
        if (projected.Length > 0) latest = projected[^1].Source.GameDate;
    }

    public DailyStateResult At(DateOnly cutoff)
    {
        if (latest >= cutoff) throw new InvalidOperationException("A match-day card can contain only earlier observations.");
        return totals.Build(cutoff);
    }
}
