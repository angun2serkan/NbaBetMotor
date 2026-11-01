using System.Collections.ObjectModel;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalModelReader
{
    private static HistoricalModelPlayerDay Project(HistoricalModelDataset dataset, HistoricalPlayerDayRecord player,
        HistoricalPlayerWindowRecord[] windows, HistoricalPlayerWindowHalfRecord[] halves)
    {
        if (!windows.Select(w => (int)w.WindowSize).Order().SequenceEqual(new[] { 0, 5, 10, 20 }) || halves.Length != 8)
            throw new InvalidOperationException("Published player-day does not contain its complete typed window/half shape.");
        var result = new Dictionary<int, HistoricalModelWindow>();
        foreach (var window in windows)
        {
            var scopeRows = halves.Where(h => h.WindowSize == window.WindowSize).ToArray();
            if (!scopeRows.Select(h => h.Scope).Order(StringComparer.Ordinal).SequenceEqual(new[] { "H1", "H2" })
                || window.FirstObservedDate >= player.AsOfDateExclusive || window.LatestObservedDate >= player.AsOfDateExclusive
                || window.LatestPlayedDate >= player.AsOfDateExclusive)
                throw new InvalidOperationException("Published historical window violates its half or past-date boundary.");
            var scopes = scopeRows.ToDictionary(h => h.Scope == "H1" ? CardScope.H1 : CardScope.H2, Half);
            result.Add(window.WindowSize, new(window.WindowSize, window.HalfLife, window.GamesObserved, window.GamesPlayed,
                window.GamesParticipationKnown, window.FirstObservedDate, window.LatestObservedDate, window.LatestPlayedDate,
                window.PlayedGameIds is null ? null : Freeze(window.PlayedGameIds),
                window.RosterGameIds is null ? null : Freeze(window.RosterGameIds),
                Ratio(window.Participation), Ratio(window.StarterFrequency), Ratio(window.H2TimeShare), Freeze(scopes)));
        }
        var stints = CardStorageJson.Read<CardTeamStint[]>(player.TeamStintsJson)
            .Select(stint => stint with { TeamSeasonIds = Freeze(stint.TeamSeasonIds) });
        return new(player.PlayerDayId, player.DatasetId, player.PlayerId, player.AsOfDateExclusive, player.AnnualCardId,
            player.AnnualCardId.HasValue ? "available" : "annual_reference_missing",
            player.AnnualCardId.HasValue ? dataset.SeasonEndYear - 1 : null, player.Status,
            player.IncludedPlayerGames, HistoricalExclusionPolicy.ExcludedPlayerGames(dataset.ContractVersion,
                player.CoverageStatus, player.ExcludedPlayerGames), player.CoverageStatus,
            player.DaysSinceLastObservation, player.DaysSinceLastParticipation, player.InputHash, player.ResultHash,
            player.CalculatedAt, Freeze(result), Freeze(stints), Freeze(CardStorageJson.Read<CardIssue[]>(player.IssuesJson)));
    }

    private static CardScopeSummary Half(HistoricalPlayerWindowHalfRecord half)
    {
        var metrics = new Dictionary<string, CardMetricSummary>(StringComparer.Ordinal)
        {
            ["secondsPlayed"] = Metric(half.SecondsPlayed), ["minutesPlayed"] = Metric(half.MinutesPlayed),
            ["fgm"] = Metric(half.Fgm), ["fga"] = Metric(half.Fga),
            ["fg2m"] = Metric(half.Fg2m), ["fg2a"] = Metric(half.Fg2a),
            ["fg3m"] = Metric(half.Fg3m), ["fg3a"] = Metric(half.Fg3a),
            ["ftm"] = Metric(half.Ftm), ["fta"] = Metric(half.Fta),
            ["orb"] = Metric(half.Orb), ["drb"] = Metric(half.Drb), ["trb"] = Metric(half.Trb),
            ["ast"] = Metric(half.Ast), ["stl"] = Metric(half.Stl), ["blk"] = Metric(half.Blk),
            ["tov"] = Metric(half.Tov), ["pf"] = Metric(half.Pf), ["pts"] = Metric(half.Pts),
            ["rosterMinutesPlayed"] = Metric(half.RosterMinutesPlayed)
        };
        var shooting = new Dictionary<string, CardShootingSummary>(StringComparer.Ordinal)
        {
            ["ft"] = Shooting(half.Ft), ["fg2"] = Shooting(half.Fg2), ["fg3"] = Shooting(half.Fg3)
        };
        var ratios = new Dictionary<string, CardRatioSummary>(StringComparer.Ordinal)
        {
            ["fg2AttemptShare"] = Ratio(half.Fg2AttemptShare), ["fg3AttemptShare"] = Ratio(half.Fg3AttemptShare),
            ["ftAttemptRatio"] = Ratio(half.FtAttemptRatio), ["efg"] = Ratio(half.Efg), ["astTov"] = Ratio(half.AstTov),
            ["courtTimeShare"] = Ratio(half.CourtTimeShare), ["teamFgaShare"] = Ratio(half.TeamFgaShare),
            ["teamFtaShare"] = Ratio(half.TeamFtaShare), ["teamFg3aShare"] = Ratio(half.TeamFg3aShare)
        };
        return new(half.Scope == "H1" ? CardScope.H1 : CardScope.H2, Freeze(metrics), Freeze(shooting), Freeze(ratios),
            Freeze(CardStorageJson.Read<CardIssue[]>(half.IssuesJson)));
    }

    private static CardMetricSummary Metric(HistoricalMetricValues v) =>
        new(v.Total, v.PerGame, v.ValidGames, v.MissingGames, v.WeightedTotal, v.WeightedPerGame, v.WeightSum, v.EffectiveGames);
    private static CardRatioSummary Ratio(HistoricalRatioValues v) =>
        new(v.Value, v.WeightedValue, v.Numerator, v.Denominator, v.WeightedNumerator, v.WeightedDenominator, v.ValidGames, v.MissingGames);
    private static CardShootingSummary Shooting(HistoricalShootingValues v) =>
        new(Ratio(v.Raw), v.SmoothedValue, v.AnnualReference, v.AnnualOnly, v.MissingReason, v.PriorAttempts);
    private static IReadOnlyList<T> Freeze<T>(IEnumerable<T> values) => Array.AsReadOnly(values.ToArray());
    private static IReadOnlyDictionary<TKey, TValue> Freeze<TKey, TValue>(Dictionary<TKey, TValue> values) where TKey : notnull =>
        new ReadOnlyDictionary<TKey, TValue>(values);
}
