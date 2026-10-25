using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Application.Teams;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Teams;

/// <summary>Combines reusable chart and game reads around one canonical franchise and selected season.</summary>
public sealed class TeamQueryService(NbaDbContext db, IDepthChartLayoutService layouts,
    ITeamGameQueryService games, TimeProvider clock) : ITeamQueryService
{
    public async Task<TeamListResponse> ListAsync(CancellationToken cancellationToken = default)
    {
        var year = CurrentSeasonEndYear();
        var items = await (from team in db.TeamSeasons.AsNoTracking()
                           join season in db.Seasons on team.SeasonId equals season.SeasonId
                           where season.EndYear == year
                           orderby team.Name, team.FranchiseId
                           select new TeamListItem(team.FranchiseId, team.TeamSeasonId, team.Name,
                               team.BrefCode, season.EndYear)).ToArrayAsync(cancellationToken);
        return new(year, items);
    }

    public async Task<TeamSeasonResponse> GetSeasonAsync(long franchiseId, int seasonEndYear,
        TeamGamePageFilter filter, CancellationToken cancellationToken = default)
    {
        TeamGameQueryService.ValidateFilter(filter);
        if (franchiseId <= 0 || seasonEndYear is < 1947 or > 9999)
            throw new ArgumentException("A valid franchise and NBA season are required.");

        var selected = await (from team in db.TeamSeasons.AsNoTracking()
                              join season in db.Seasons on team.SeasonId equals season.SeasonId
                              where team.FranchiseId == franchiseId && season.EndYear == seasonEndYear
                              select new TeamListItem(team.FranchiseId, team.TeamSeasonId, team.Name,
                                  team.BrefCode, season.EndYear)).SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Takımın seçilen sezonu bulunamadı.");

        // A season is available if either section has data. Keep an existing selected season visible even when empty.
        var available = await (from team in db.TeamSeasons.AsNoTracking()
                               join season in db.Seasons on team.SeasonId equals season.SeasonId
                               where team.FranchiseId == franchiseId
                               let hasChart = db.TeamDepthCharts.Any(chart => chart.TeamSeasonId == team.TeamSeasonId)
                               let hasGames = db.GameTeams.Any(side => side.TeamSeasonId == team.TeamSeasonId
                                   && db.Games.Any(game => game.GameId == side.GameId && game.Status == GameStatuses.Final
                                       && game.CountsTowardRegularSeason && game.GameType == GameTypes.RegularSeason))
                               where hasChart || hasGames || team.TeamSeasonId == selected.TeamSeasonId
                               orderby season.EndYear descending
                               select new TeamSeasonOption(team.TeamSeasonId, season.EndYear, season.Label, team.Name,
                                   hasChart, hasGames)).ToArrayAsync(cancellationToken);

        var hasDepthChart = available.Single(season => season.TeamSeasonId == selected.TeamSeasonId).HasDepthChart;
        // These services share the scoped EF context; run them sequentially.
        var chart = hasDepthChart ? await layouts.GetAsync(selected.TeamSeasonId, cancellationToken) : null;
        var page = await games.ListAsync(selected.TeamSeasonId, filter, cancellationToken);
        return new(selected, CurrentSeasonEndYear(), selected.SeasonEndYear, available, chart, page);
    }

    private short CurrentSeasonEndYear()
    {
        // Use the calendar season, never the largest imported year (which can contain future fixtures).
        return NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow());
    }
}
