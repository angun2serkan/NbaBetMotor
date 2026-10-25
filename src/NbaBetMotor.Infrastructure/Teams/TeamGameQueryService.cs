using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Teams;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Teams;

/// <summary>Pages completed regular-season games by exact team-season identity without exposing quarantined stats.</summary>
public sealed class TeamGameQueryService(NbaDbContext db) : ITeamGameQueryService
{
    public async Task<TeamGameListPage> ListAsync(long teamSeasonId, TeamGamePageFilter filter,
        CancellationToken cancellationToken = default)
    {
        ValidateFilter(filter);
        if (teamSeasonId <= 0) throw new ArgumentException("A valid team-season identity is required.");

        var opponents = from side in db.GameTeams.AsNoTracking()
                        join team in db.TeamSeasons on side.TeamSeasonId equals team.TeamSeasonId
                        select new { side.GameId, side.Side, side.ReportedScore, team.FranchiseId,
                            team.TeamSeasonId, team.Name, team.BrefCode };
        var query = from side in db.GameTeams.AsNoTracking()
                    join game in db.Games on side.GameId equals game.GameId
                    join summary in db.GameSummary on game.GameId equals summary.GameId
                    join otherSide in opponents on game.GameId equals otherSide.GameId into otherSides
                    from opponent in otherSides.Where(other => other.Side != side.Side).DefaultIfEmpty()
                    join current in db.DataReviewCases.Where(review => review.IsCurrent) on game.GameId equals current.GameId into reviews
                    from review in reviews.DefaultIfEmpty()
                    where side.TeamSeasonId == teamSeasonId && game.Status == GameStatuses.Final
                        && game.CountsTowardRegularSeason && game.GameType == GameTypes.RegularSeason
                    select new
                    {
                        Game = game, Side = side, Opponent = opponent, Review = review,
                        // The existing summary view chooses complete period totals, then schedule scores,
                        // then review-aware full-game basics. Reuse that policy for wins and losses.
                        TeamScore = side.Side == GameSides.Home ? (int?)summary.HomeScore : (int?)summary.AwayScore,
                        OpponentScore = side.Side == GameSides.Home ? (int?)summary.AwayScore : (int?)summary.HomeScore,
                        // Keep EF's effective-statistics filters enabled. A review can hide imported box scores.
                        BasicTeamCount = db.TeamBoxScores.Count(score => score.GameId == game.GameId && score.ScopeNo == 0),
                        HasBrefSource = db.TeamBoxScores.Any(score => score.GameId == game.GameId
                            && db.SourceSnapshots.Any(snapshot => snapshot.SnapshotId == score.SourceSnapshotId
                                && snapshot.Provider == SourceProviders.BasketballReference))
                            || db.DataReviewCases.Any(evidence => evidence.GameId == game.GameId
                                && db.SourceSnapshots.Any(snapshot => snapshot.SnapshotId == evidence.SourceSnapshotId
                                    && snapshot.Provider == SourceProviders.BasketballReference)),
                        HasNbaSource = db.BoxScoreSourceImports.Any(import => import.GameId == game.GameId
                            && import.Provider == SourceProviders.Nba)
                    };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(row => row.Game.GameDate).ThenByDescending(row => row.Game.GameId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(row => new
            {
                Item = new TeamGameListItem(row.Game.GameId, row.Game.GameDate, row.Game.Status,
                    row.Opponent == null ? null : row.Opponent.FranchiseId,
                    row.Opponent == null ? null : row.Opponent.TeamSeasonId,
                    row.Opponent == null ? null : row.Opponent.Name,
                    row.Opponent == null ? null : row.Opponent.BrefCode,
                    row.Side.Side, row.TeamScore, row.OpponentScore,
                    null, row.Game.OvertimeCount,
                    row.BasicTeamCount == 2 ? "available" : row.BasicTeamCount == 1 ? "partial" : "missing",
                    row.Review == null ? null : row.Review.ReviewId,
                    row.Review == null ? null : row.Review.Status),
                row.HasBrefSource, row.HasNbaSource
            }).ToArrayAsync(cancellationToken);

        var items = rows.Select(row => row.Item with
        {
            Result = row.Item.TeamScore is { } own && row.Item.OpponentScore is { } other && own != other
                ? own > other ? "W" : "L" : null,
            Sources = new[] { row.HasBrefSource ? SourceProviders.BasketballReference : null,
                    row.HasNbaSource ? SourceProviders.Nba : null }
                .Where(provider => provider is not null).Cast<string>().ToArray()
        }).ToArray();
        return new(items, total, filter.Page, filter.PageSize);
    }

    internal static void ValidateFilter(TeamGamePageFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Page is < 1 or > 1000000 || filter.PageSize is < 1 or > 100)
            throw new ArgumentException("Page must be between 1 and 1000000 and page size between 1 and 100.");
    }
}
