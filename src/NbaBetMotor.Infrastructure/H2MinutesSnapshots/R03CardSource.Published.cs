using Microsoft.EntityFrameworkCore;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed partial class R03CardSource
{
    private async Task<Dictionary<long, R03CardInput>> PublishedAsync(DateOnly cutoff, long[] ids, CancellationToken ct)
    {
        var result = new Dictionary<long, R03CardInput>();
        if (dataset is null || ids.Length == 0) return result;
        var players = await (from p in db.HistoricalPlayerDays.AsNoTracking()
            join d in db.HistoricalDatasetDays on new { p.DatasetId, p.AsOfDateExclusive } equals new { d.DatasetId, d.AsOfDateExclusive }
            where p.DatasetId == dataset.Id && p.AsOfDateExclusive == cutoff && d.Status == "ready" && ids.Contains(p.PlayerId)
            select new { p.PlayerId, p.PlayerDayId, p.AnnualCardId, p.Status, p.ResultHash })
            .ToArrayAsync(ct);
        var dayIds = players.Select(p => p.PlayerDayId).ToArray();
        if (dayIds.Length == 0) return result;
        var windows = await db.HistoricalPlayerWindows.AsNoTracking().Where(w => dayIds.Contains(w.PlayerDayId))
            .Select(w => new { w.PlayerDayId, w.WindowSize, w.GamesObserved, w.GamesPlayed, w.LatestObservedDate,
                w.LatestPlayedDate, w.PlayedGameIds, w.RosterGameIds, Participation = w.Participation.Value,
                StarterFrequency = w.StarterFrequency.Value }).OrderBy(w => w.WindowSize).ToArrayAsync(ct);
        var halves = await db.HistoricalPlayerWindowHalves.AsNoTracking().Where(h => dayIds.Contains(h.PlayerDayId))
            .Select(h => new { h.PlayerDayId, h.WindowSize, h.Scope, Half = PublishedHalf(
                h.SecondsPlayed.PerGame, h.SecondsPlayed.ValidGames, h.SecondsPlayed.MissingGames,
                h.SecondsPlayed.WeightedPerGame, h.RosterMinutesPlayed.PerGame,
                new R03CardMetric(h.Fgm.PerGame, h.Fgm.ValidGames, h.Fgm.MissingGames),
                new R03CardMetric(h.Fga.PerGame, h.Fga.ValidGames, h.Fga.MissingGames),
                new R03CardMetric(h.Fg2m.PerGame, h.Fg2m.ValidGames, h.Fg2m.MissingGames),
                new R03CardMetric(h.Fg2a.PerGame, h.Fg2a.ValidGames, h.Fg2a.MissingGames),
                new R03CardMetric(h.Fg3m.PerGame, h.Fg3m.ValidGames, h.Fg3m.MissingGames),
                new R03CardMetric(h.Fg3a.PerGame, h.Fg3a.ValidGames, h.Fg3a.MissingGames),
                new R03CardMetric(h.Ftm.PerGame, h.Ftm.ValidGames, h.Ftm.MissingGames),
                new R03CardMetric(h.Fta.PerGame, h.Fta.ValidGames, h.Fta.MissingGames),
                new R03CardMetric(h.Orb.PerGame, h.Orb.ValidGames, h.Orb.MissingGames),
                new R03CardMetric(h.Drb.PerGame, h.Drb.ValidGames, h.Drb.MissingGames),
                new R03CardMetric(h.Trb.PerGame, h.Trb.ValidGames, h.Trb.MissingGames),
                new R03CardMetric(h.Ast.PerGame, h.Ast.ValidGames, h.Ast.MissingGames),
                new R03CardMetric(h.Stl.PerGame, h.Stl.ValidGames, h.Stl.MissingGames),
                new R03CardMetric(h.Blk.PerGame, h.Blk.ValidGames, h.Blk.MissingGames),
                new R03CardMetric(h.Tov.PerGame, h.Tov.ValidGames, h.Tov.MissingGames),
                new R03CardMetric(h.Pf.PerGame, h.Pf.ValidGames, h.Pf.MissingGames),
                new R03CardMetric(h.Pts.PerGame, h.Pts.ValidGames, h.Pts.MissingGames)) }).ToArrayAsync(ct);
        var halfIndex = halves.ToDictionary(h => (h.PlayerDayId, h.WindowSize, h.Scope), h => h.Half);
        var windowIndex = windows.ToLookup(w => w.PlayerDayId);
        foreach (var player in players)
        {
            annuals.TryGetValue(player.PlayerId, out var annual);
            // A prior annual card may have been re-derived after a review change.
            // Rebuild in that case rather than mixing the two calculation versions.
            if (player.AnnualCardId != annual?.CardId) continue;
            var records = windowIndex[player.PlayerDayId].ToArray();
            if (!records.Select(w => (int)w.WindowSize).SequenceEqual(Sizes))
                throw new InvalidDataException("Published day card has an incomplete window set.");
            var portions = new List<R03CardWindow>(4);
            foreach (var w in records)
            {
                if (w.LatestObservedDate >= cutoff || w.LatestPlayedDate >= cutoff
                    || (w.PlayedGameIds ?? []).Concat(w.RosterGameIds ?? []).Any(id => !eligibleDates.TryGetValue(id, out var day) || day >= cutoff))
                    throw new InvalidDataException("Published day card contains ineligible history.");
                portions.Add(new(w.WindowSize, w.GamesObserved, w.GamesPlayed, w.LatestObservedDate,
                    w.Participation, w.StarterFrequency, halfIndex[(w.PlayerDayId, w.WindowSize, "H1")],
                    halfIndex[(w.PlayerDayId, w.WindowSize, "H2")]));
            }
            var source = portions[0].GamesObserved > 0 ? "historical_published" :
                annual is null ? "no_prior_history" : "previous_annual_only";
            result.Add(player.PlayerId, new(source, cutoff, dataset.Profile, dataset.SnapshotId, dataset.Id, dataset.Manifest,
                player.PlayerDayId, player.ResultHash, annual?.PublicationId, annual?.CardId, annual?.Hash, annual?.Summary,
                portions, player.Status));
        }
        return result;
    }

    private static R03CardHalf PublishedHalf(decimal? seconds, int valid, int missing, decimal? weighted, decimal? roster,
        params R03CardMetric[] metrics) =>
        new(seconds, valid, missing, weighted, roster, MetricKeys.Zip(metrics).ToDictionary(k => k.First, k => k.Second));
}
