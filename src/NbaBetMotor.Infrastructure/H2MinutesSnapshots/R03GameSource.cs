using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

/// <summary>Read through a common database transaction when freezing catalogue, inputs and targets.</summary>
public static partial class R03GameSource
{
    public static bool IsManuallyExcluded(long gameId) => gameId is 4073 or 4300;

    public static async Task<IReadOnlyList<R03Game>> ReadCatalogueAsync(NbaDbContext db, int seasonEndYear,
        CancellationToken token)
    {
        if (!H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(seasonEndYear))
            throw new H2MinutesStudyValidationException("R03 kapsamı 2022–2023 ile 2025–2026 sezonlarıdır.");
        var catalogue = await (from g in db.Games.AsNoTracking()
            join season in db.Seasons on g.SeasonId equals season.SeasonId
            join review in db.DataReviewCases.Where(r => r.IsCurrent) on g.GameId equals review.GameId into reviews
            from review in reviews.DefaultIfEmpty()
            where season.EndYear == seasonEndYear && g.CountsTowardRegularSeason
            orderby g.GameDate, g.GameId
            select new { g.GameId, g.GameDate, g.Status, ReviewId = (long?)review.ReviewId,
                ReviewVersion = (int?)review.Version, ReviewStatus = review.Status }).ToArrayAsync(token);
        var ids = catalogue.Select(x => x.GameId).ToArray();
        var teams = await (from side in db.GameTeams.AsNoTracking()
            join team in db.TeamSeasons on side.TeamSeasonId equals team.TeamSeasonId
            where ids.Contains(side.GameId)
            select new { side.GameId, side.Side, side.TeamSeasonId, team.Name }).ToDictionaryAsync(x => (x.GameId, x.Side), token);

        return catalogue.Select(row =>
        {
            var home = teams.GetValueOrDefault((row.GameId, "home"));
            var away = teams.GetValueOrDefault((row.GameId, "away"));
            string? reason = IsManuallyExcluded(row.GameId) ? "user_excluded_invalid_quarter_seconds"
                : row.ReviewId.HasValue && row.ReviewStatus != "approved" ? "review_required"
                : row.Status != GameStatuses.Final ? "game_not_final" : null;
            return new R03Game(row.GameId, seasonEndYear, row.GameDate, home?.TeamSeasonId, away?.TeamSeasonId,
                home?.Name, away?.Name, reason, row.ReviewId, row.ReviewVersion);
        }).ToArray();
    }

    public static async Task<IReadOnlyDictionary<long, R03HalftimeGame>> ReadInputsAsync(NbaDbContext db,
        long[] gameIds, CancellationToken token)
    {
        // Broad roster rows provide identity and starting lineup only. Final participation and final score
        // do not appear in these projections. Candidate evidence is a listing in Q1 or Q2, including DNP.
        var roster = await Roster(db, gameIds, token);
        var quarters = await db.PlayerBoxScores.AsNoTracking()
            .Where(p => gameIds.Contains(p.GameId) && (p.ScopeNo == 1 || p.ScopeNo == 2))
            .ToDictionaryAsync(p => (p.GameId, p.PlayerId, p.ScopeNo), token);
        var sources = await SupplementQuarterRows(db, gameIds, 1, roster, quarters, token);
        var scores = await ReadTeamScoresAsync(db, gameIds, token);
        var identities = roster.ToLookup(x => x.GameId);
        var result = new Dictionary<long, R03HalftimeGame>();
        foreach (var gameId in gameIds.Distinct().Order())
        {
            token.ThrowIfCancellationRequested();
            var players = new List<R03HalftimePlayer>();
            var excluded = new List<R03UnlistedPlayer>();
            foreach (var row in identities[gameId])
            {
                var first = quarters.GetValueOrDefault((gameId, row.PlayerId, (short)1));
                var second = quarters.GetValueOrDefault((gameId, row.PlayerId, (short)2));
                if (first == null && second == null)
                {
                    excluded.Add(new(row.TeamId, row.PlayerId, row.Name, "not_listed_in_h1"));
                    continue;
                }
                var half = ScopeProjector.ProjectHalf(gameId, CardScope.H1, PeriodInput(first), PeriodInput(second),
                    out var q1Stats, out var q2Stats);
                var q1 = Quarter(first, q1Stats);
                var q2 = Quarter(second, q2Stats);
                var quality = half.Issues.Select(i => i.ScopeNo.HasValue ? $"q{i.ScopeNo}_{i.Code}" : i.Code).ToList();
                if (q1?.Participated == null || q2?.Participated == null) quality.Add("unknown_h1_participation");
                if (half.Stats.SecondsPlayed == null) quality.Add("missing_h1_seconds");
                if (MissingBoxStatistic(half.Stats)) quality.Add("missing_h1_statistics");
                players.Add(new(gameId, row.TeamId, row.PlayerId, row.Name, row.Starter, q1, q2,
                    half.Stats, q1?.PlusMinus + q2?.PlusMinus, quality.Distinct().Order(StringComparer.Ordinal).ToArray()));
            }
            result.Add(gameId, new(gameId, players, scores[gameId].ToArray(), excluded) { QuarterSources = sources[gameId].ToArray() });
        }
        return result;
    }

    private static R03Quarter? Quarter(PlayerBoxScore? source, CardStats? stats)
    {
        if (source == null || stats == null) return null;
        var plusMinus = source.ParticipatedInScope == false
            ? stats.SecondsPlayed == 0 ? 0 : (int?)null
            : source.PlusMinus;
        return new(source.SourceSnapshotId, source.ParticipatedInScope, stats, plusMinus);
    }

    private static CardPeriodInput? PeriodInput(PlayerBoxScore? row)
    {
        if (row == null) return null;
        var stats = new CardStats
        {
            SecondsPlayed = row.SecondsPlayed, Fgm = row.Fgm, Fga = row.Fga, Fg3m = row.Fg3m, Fg3a = row.Fg3a,
            Ftm = row.Ftm, Fta = row.Fta, Orb = row.Orb, Drb = row.Drb, Trb = row.Trb,
            Ast = row.Ast, Stl = row.Stl, Blk = row.Blk, Tov = row.Tov, Pf = row.Pf, Pts = row.Pts
        };
        if (row.ParticipatedInScope == false && (row.PlusMinus is < 0 or > 0 || row.SecondsPlayed < 0))
            return new(row.ScopeNo, false, null, stats, Issues: [new("nonappearance_conflict")]);
        return new(row.ScopeNo, true, row.ParticipatedInScope, stats);
    }

    private static bool MissingBoxStatistic(CardStats s) =>
        s.Fgm == null || s.Fga == null || s.Fg3m == null || s.Fg3a == null || s.Ftm == null || s.Fta == null
        || s.Orb == null || s.Drb == null || s.Trb == null || s.Ast == null || s.Stl == null || s.Blk == null
        || s.Tov == null || s.Pf == null || s.Pts == null;

    private static async Task<ILookup<long, R03TeamScore>> ReadTeamScoresAsync(NbaDbContext db, long[] gameIds,
        CancellationToken token)
    {
        var sides = await db.GameTeams.AsNoTracking().Where(x => gameIds.Contains(x.GameId)).OrderBy(x => x.TeamSeasonId)
            .Select(x => new { x.GameId, x.TeamSeasonId, x.Side }).ToArrayAsync(token);
        var quarters = await db.TeamBoxScores.AsNoTracking()
            .Where(x => gameIds.Contains(x.GameId) && (x.ScopeNo == 1 || x.ScopeNo == 2))
            .Select(x => new { x.GameId, x.TeamSeasonId, x.ScopeNo, x.Pts, x.SourceSnapshotId })
            .ToDictionaryAsync(x => (x.GameId, x.TeamSeasonId, x.ScopeNo), token);
        var rows = sides.Select(side =>
        {
            var q1 = quarters.GetValueOrDefault((side.GameId, side.TeamSeasonId, (short)1));
            var q2 = quarters.GetValueOrDefault((side.GameId, side.TeamSeasonId, (short)2));
            return (side.GameId, Score: new R03TeamScore(side.TeamSeasonId, side.Side, q1?.Pts, q2?.Pts,
                q1?.SourceSnapshotId, q2?.SourceSnapshotId, null));
        }).ToLookup(x => x.GameId, x => x.Score);
        return rows.SelectMany(game => game.Select(row => (game.Key,
            Score: row with { OpponentH1Points = game.SingleOrDefault(other => other.Side != row.Side)?.H1Points })))
            .ToLookup(x => x.Key, x => x.Score);
    }
}
