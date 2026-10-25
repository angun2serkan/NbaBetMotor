using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Listing;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

public sealed class ListFilterOptionsQueryService(NbaDbContext db) : IListFilterOptionsQueryService
{
    public Task<ListFilterOptionsResponse> GetBoxScoreOptionsAsync(int? seasonEndYear = null, CancellationToken cancellationToken = default) =>
        GetAsync(db.Games.Where(game => game.CountsTowardRegularSeason && game.GameType == GameTypes.RegularSeason), seasonEndYear, cancellationToken);

    public Task<ListFilterOptionsResponse> GetReviewOptionsAsync(int? seasonEndYear = null, CancellationToken cancellationToken = default) =>
        GetAsync(db.Games.Where(game => db.DataReviewCases.Any(review => review.GameId == game.GameId && review.IsCurrent)), seasonEndYear, cancellationToken);

    private async Task<ListFilterOptionsResponse> GetAsync(IQueryable<Game> games, int? year, CancellationToken ct)
    {
        if (year is < 1947 or > 9999) throw new ArgumentException("Invalid season year.");
        var seasons = await db.Seasons.AsNoTracking().Where(season => games.Any(game => game.SeasonId == season.SeasonId))
            .OrderByDescending(season => season.EndYear).Select(season => new ListSeasonOption(season.EndYear, season.Label)).ToArrayAsync(ct);
        var teams = await (from team in db.TeamSeasons.AsNoTracking()
            join season in db.Seasons on team.SeasonId equals season.SeasonId
            where (year == null || season.EndYear == year)
                && db.GameTeams.Any(side => side.TeamSeasonId == team.TeamSeasonId && games.Any(game => game.GameId == side.GameId))
            orderby team.Name, season.EndYear descending, team.TeamSeasonId
            select new ListTeamOption(team.TeamSeasonId, team.FranchiseId, season.EndYear, team.BrefCode, team.Name)).ToArrayAsync(ct);
        return new(seasons, teams);
    }
}
