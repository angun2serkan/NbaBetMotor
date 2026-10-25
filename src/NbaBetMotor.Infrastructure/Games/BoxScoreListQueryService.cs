using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

/// <summary>Filters and pages game rows in PostgreSQL, preserving review-aware statistics visibility.</summary>
public sealed class BoxScoreListQueryService(NbaDbContext db) : IBoxScoreListQueryService
{
    public async Task<BoxScoreListPage> ListAsync(BoxScoreListFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.SeasonEndYear is < 1947 or > 9999 || filter.FromDate > filter.ToDate
            || filter.Team?.Length > 100 || filter.Page is < 1 or > 1000000 || filter.PageSize is < 1 or > 100
            || filter.DataStatus is not (null or "" or "all" or "available" or "partial" or "missing")
            || filter.ReviewStatus is not (null or "" or "all" or "none" or "pending" or "draft" or "approved")
            || filter.Provider is not (null or "" or "all" or SourceProviders.BasketballReference or SourceProviders.Nba))
            throw new ArgumentException("Invalid box-score list filters.");

        var sides = from side in db.GameTeams.AsNoTracking()
                    join team in db.TeamSeasons on side.TeamSeasonId equals team.TeamSeasonId
                    select new { side.GameId, side.Side, side.ReportedScore, team.TeamSeasonId, team.Name, team.BrefCode };
        var query = from game in db.Games.AsNoTracking()
                    join season in db.Seasons on game.SeasonId equals season.SeasonId
                    join homeSide in sides.Where(s => s.Side == GameSides.Home) on game.GameId equals homeSide.GameId into homes
                    from home in homes.DefaultIfEmpty()
                    join awaySide in sides.Where(s => s.Side == GameSides.Away) on game.GameId equals awaySide.GameId into aways
                    from away in aways.DefaultIfEmpty()
                    join current in db.DataReviewCases.Where(r => r.IsCurrent) on game.GameId equals current.GameId into reviews
                    from review in reviews.DefaultIfEmpty()
                    where game.CountsTowardRegularSeason && game.GameType == GameTypes.RegularSeason
                    select new
                    {
                        Game = game, SeasonEndYear = season.EndYear, Home = home, Away = away, Review = review,
                        // Do not bypass global query filters: quarantined statistics are not effective box scores.
                        BasicTeamCount = db.TeamBoxScores.Count(score => score.GameId == game.GameId && score.ScopeNo == 0),
                        // Review evidence also identifies quarantined sources. IgnoreQueryFilters here would
                        // disable the effective-statistics filter for the entire SQL query.
                        HasBrefSource = db.TeamBoxScores.Any(score => score.GameId == game.GameId
                            && db.SourceSnapshots.Any(s => s.SnapshotId == score.SourceSnapshotId && s.Provider == SourceProviders.BasketballReference))
                            || db.DataReviewCases.Any(r => r.GameId == game.GameId
                                && db.SourceSnapshots.Any(s => s.SnapshotId == r.SourceSnapshotId && s.Provider == SourceProviders.BasketballReference)),
                        HasNbaSource = db.BoxScoreSourceImports.Any(i => i.GameId == game.GameId && i.Provider == SourceProviders.Nba)
                    };
        if (filter.SeasonEndYear is { } year) query = query.Where(row => row.SeasonEndYear == year);
        if (filter.FromDate is { } from) query = query.Where(row => row.Game.GameDate >= from);
        if (filter.ToDate is { } to) query = query.Where(row => row.Game.GameDate <= to);
        if (!string.IsNullOrWhiteSpace(filter.Team))
        {
            var pattern = LikePattern(filter.Team);
            query = query.Where(row => EF.Functions.ILike(row.Home.Name, pattern, "\\")
                || EF.Functions.ILike(row.Home.BrefCode, pattern, "\\")
                || EF.Functions.ILike(row.Away.Name, pattern, "\\")
                || EF.Functions.ILike(row.Away.BrefCode, pattern, "\\"));
        }
        if (filter.DataStatus == "available") query = query.Where(row => row.BasicTeamCount == 2);
        if (filter.Provider == SourceProviders.BasketballReference) query = query.Where(row => row.HasBrefSource);
        if (filter.Provider == SourceProviders.Nba) query = query.Where(row => row.HasNbaSource);
        if (filter.DataStatus == "partial") query = query.Where(row => row.BasicTeamCount == 1);
        if (filter.DataStatus == "missing") query = query.Where(row => row.BasicTeamCount == 0);
        if (filter.ReviewStatus == "none") query = query.Where(row => row.Review == null);
        else if (filter.ReviewStatus is { Length: > 0 } status && status != "all")
            query = query.Where(row => row.Review != null && row.Review.Status == status);

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(row => row.Game.GameDate).ThenByDescending(row => row.Game.GameId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(row => new { Item = new BoxScoreListItem(row.Game.GameId, row.Game.BrefGameId, row.SeasonEndYear,
                row.Game.GameDate, row.Game.Status, row.Away == null ? null : row.Away.TeamSeasonId,
                row.Away == null ? null : row.Away.Name, row.Away == null ? null : row.Away.BrefCode,
                row.Home == null ? null : row.Home.TeamSeasonId, row.Home == null ? null : row.Home.Name,
                row.Home == null ? null : row.Home.BrefCode,
                row.Away == null ? null : row.Away.ReportedScore, row.Home == null ? null : row.Home.ReportedScore,
                row.Game.OvertimeCount, row.BasicTeamCount == 2 ? "available" : row.BasicTeamCount == 1 ? "partial" : "missing",
                row.Review == null ? null : row.Review.ReviewId, row.Review == null ? null : row.Review.Status), row.HasBrefSource, row.HasNbaSource })
            .ToArrayAsync(cancellationToken);
        return new(items.Select(row => row.Item with
        {
            Sources = new[] { row.HasBrefSource ? SourceProviders.BasketballReference : null, row.HasNbaSource ? SourceProviders.Nba : null }
                .Where(s => s is not null).Cast<string>().ToArray()
        }).ToArray(), total, filter.Page, filter.PageSize);
    }

    private static string LikePattern(string value) => "%" + value.Trim().Replace("\\", "\\\\")
        .Replace("%", "\\%").Replace("_", "\\_") + "%";
}
