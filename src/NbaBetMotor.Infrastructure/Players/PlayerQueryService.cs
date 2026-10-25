using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Players;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.Players;

/// <summary>Read-only player projections over canonical identities, current source charts, and review-aware game views.</summary>
public sealed partial class PlayerQueryService(NbaDbContext db, TimeProvider clock) : IPlayerQueryService
{
    public async Task<PlayerListResponse> ListAsync(PlayerListFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var year = filter.SeasonEndYear ?? CurrentSeasonEndYear();
        Validate(year, filter.TeamSeasonId, filter.Page, filter.PageSize);
        if (filter.Search?.Length > 200) throw new ArgumentException("Player search cannot exceed 200 characters.");

        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken) : null;
        if (transaction is not null) await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

        if (filter.TeamSeasonId is { } selectedTeam && !await (from team in db.TeamSeasons
                join season in db.Seasons on team.SeasonId equals season.SeasonId
                where team.TeamSeasonId == selectedTeam && season.EndYear == year
                select team.TeamSeasonId).AnyAsync(cancellationToken))
            throw new ArgumentException("The selected team does not belong to this season.");

        var memberships = Memberships(year);
        var query = db.Players.AsNoTracking().Where(player => memberships.Any(member => member.PlayerId == player.PlayerId
            && (!filter.TeamSeasonId.HasValue || member.TeamSeasonId == filter.TeamSeasonId.Value)));
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = "%" + filter.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(player => EF.Functions.ILike(player.FullName, pattern, "\\"));
        }

        var total = await query.CountAsync(cancellationToken);
        var players = await query.OrderBy(player => player.FullName).ThenBy(player => player.PlayerId)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(player => new { player.PlayerId, player.FullName, player.BrefPlayerId }).ToArrayAsync(cancellationToken);
        var associations = await AssociationsAsync(players.Select(player => player.PlayerId).ToArray(), year, cancellationToken);
        var items = players.Select(player =>
        {
            var teams = associations.Where(row => row.PlayerId == player.PlayerId)
                .Select(row => row.Association).ToArray();
            return new PlayerListItem(player.PlayerId, player.FullName, player.BrefPlayerId, teams,
                OrderedPositions(teams.SelectMany(team => team.Positions)));
        }).ToArray();
        var seasons = await SeasonOptionsAsync(null, year, cancellationToken);
        var availableTeams = await (from team in db.TeamSeasons.AsNoTracking()
                                    join season in db.Seasons on team.SeasonId equals season.SeasonId
                                    where season.EndYear == year && memberships.Any(member => member.TeamSeasonId == team.TeamSeasonId)
                                    orderby team.Name, team.TeamSeasonId
                                    select new PlayerTeamOption(team.TeamSeasonId, team.FranchiseId, team.Name,
                                        team.BrefCode, season.EndYear)).ToArrayAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return new(CurrentSeasonEndYear(), (short)year, seasons.Select(row => row.Option).ToArray(),
            availableTeams, items, total, filter.Page, filter.PageSize);
    }

    public async Task<PlayerSeasonResponse> GetSeasonAsync(long playerId, int seasonEndYear, PlayerGamePageFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Validate(seasonEndYear, filter.TeamSeasonId, filter.Page, filter.PageSize);
        if (playerId <= 0) throw new ArgumentException("A valid player identity is required.");
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken) : null;
        if (transaction is not null) await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

        var player = await db.Players.AsNoTracking().Where(row => row.PlayerId == playerId)
            .Select(row => new PlayerIdentity(row.PlayerId, row.FullName, row.BrefPlayerId, row.BirthDate,
                row.HeightCm, row.ListedWeightKg, row.Shoots)).SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Oyuncu bulunamadı.");
        var seasons = await SeasonOptionsAsync(playerId, seasonEndYear, cancellationToken);
        var seasonId = seasons.Single(row => row.Option.SeasonEndYear == seasonEndYear).SeasonId;
        var allAssociations = (await AssociationsAsync([playerId], seasonEndYear, cancellationToken))
            .Select(row => row.Association).ToArray();
        var teams = allAssociations.Where(team => !filter.TeamSeasonId.HasValue || team.TeamSeasonId == filter.TeamSeasonId.Value).ToArray();
        if (filter.TeamSeasonId.HasValue && teams.Length == 0)
            throw new ArgumentException("The selected team has no association with this player in this season.");
        var availableTeams = allAssociations.Select(team => new PlayerTeamOption(team.TeamSeasonId,
            team.FranchiseId, team.Name, team.Code, team.SeasonEndYear)).ToArray();

        // Season history is always overall, including traded players. Only its selected-season sections use the team filter.
        var totals = await (from total in db.PlayerSeasonPerGame.AsNoTracking()
                            join season in db.Seasons on total.SeasonId equals (long?)season.SeasonId
                            where total.PlayerId == playerId
                            orderby season.EndYear descending
                            select new { season.EndYear, Total = total }).ToArrayAsync(cancellationToken);
        var seasonHistory = seasons.Select(season => new PlayerSeasonHistoryItem(season.Option.SeasonEndYear,
            season.Option.Label, Summary(totals.FirstOrDefault(total => total.EndYear == season.Option.SeasonEndYear)?.Total)))
            .ToArray();
        PlayerPerformanceSummary summary;
        if (filter.TeamSeasonId.HasValue)
        {
            var teamTotal = await db.PlayerTeamSeasonTotals.AsNoTracking()
                .SingleOrDefaultAsync(row => row.PlayerId == playerId && row.SeasonId == seasonId
                    && row.TeamSeasonId == filter.TeamSeasonId.Value, cancellationToken);
            summary = Summary(teamTotal);
        }
        else summary = seasonHistory.Single(row => row.SeasonEndYear == seasonEndYear).Summary;

        var games = db.PlayerGameBoxscore.AsNoTracking().Where(row => row.PlayerId == playerId && row.SeasonId == seasonId
            && row.ScopeNo == 0 && (!filter.TeamSeasonId.HasValue || row.TeamSeasonId == filter.TeamSeasonId.Value));
        var ordered = games.OrderByDescending(row => row.GameDate).ThenByDescending(row => row.GameId);
        // Bounded independently of the displayed page. A played 0:00 appearance still counts.
        var recent = await ordered.Where(row => row.ParticipationStatus == ParticipationStatuses.Played)
            .Take(10).ToArrayAsync(cancellationToken);
        var extent = await games.GroupBy(_ => 1)
            .Select(group => new { Total = group.Count(), LatestGameDate = group.Max(row => row.GameDate) })
            .SingleOrDefaultAsync(cancellationToken);
        var log = await (from game in ordered.Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
                         join review in db.DataReviewCases.Where(row => row.IsCurrent)
                             on game.GameId equals (long?)review.GameId into reviews
                         from review in reviews.DefaultIfEmpty()
                         orderby game.GameDate descending, game.GameId descending
                         select new PlayerGameLogItem(game.GameId!.Value, game.GameDate!.Value,
                             game.TeamSeasonId!.Value, game.TeamName!, game.TeamCode, game.OpponentTeamSeasonId!.Value,
                             game.OpponentName!, game.Side, game.NeutralSite ?? false, game.ParticipationStatus!,
                             game.StatusRaw, game.IsStarter, game.HasBasicBoxscore ?? false, game.BasicCoverageState,
                             game.SecondsPlayed, game.Fgm, game.Fga, game.Fg3m, game.Fg3a, game.Ftm, game.Fta,
                             game.Orb, game.Drb, game.Trb, game.Ast, game.Stl, game.Blk, game.Tov, game.Pf,
                             game.Pts, game.PlusMinus, game.FgPct, game.Fg3Pct, game.FtPct,
                             review == null ? null : review.ReviewId, review == null ? null : review.Status))
            .ToArrayAsync(cancellationToken);
        var response = new PlayerSeasonResponse(player, CurrentSeasonEndYear(), (short)seasonEndYear,
            filter.TeamSeasonId, seasons.Select(row => row.Option).ToArray(), availableTeams, teams,
            OrderedPositions(teams.SelectMany(team => team.Positions)), summary, Summary(recent.Take(5).ToArray()),
            Summary(recent), new(log, extent?.Total ?? 0, filter.Page, filter.PageSize), seasonHistory,
            clock.GetUtcNow(), extent?.LatestGameDate);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return response;
    }

    private IQueryable<MembershipKey> Memberships(int year)
    {
        var games = from participation in db.GamePlayers.AsNoTracking()
                    join game in db.Games on participation.GameId equals game.GameId
                    join season in db.Seasons on game.SeasonId equals season.SeasonId
                    where season.EndYear == year && game.Status == GameStatuses.Final
                        && game.CountsTowardRegularSeason && game.GameType == GameTypes.RegularSeason
                    select new MembershipKey { PlayerId = participation.PlayerId, TeamSeasonId = participation.TeamSeasonId };
        var depths = from entry in db.TeamDepthChartEntries.AsNoTracking()
                     join chart in db.TeamDepthCharts on entry.VersionId equals chart.CurrentVersionId
                     join team in db.TeamSeasons on chart.TeamSeasonId equals team.TeamSeasonId
                     join season in db.Seasons on team.SeasonId equals season.SeasonId
                     where season.EndYear == year
                     select new MembershipKey { PlayerId = entry.PlayerId, TeamSeasonId = team.TeamSeasonId };
        return games.Union(depths);
    }

    private async Task<SeasonRead[]> SeasonOptionsAsync(long? playerId, int selectedYear, CancellationToken cancellationToken)
    {
        var options = await (from season in db.Seasons.AsNoTracking()
                             let hasGames = db.GamePlayers.Any(participation => (!playerId.HasValue || participation.PlayerId == playerId.Value)
                                 && db.Games.Any(game => game.GameId == participation.GameId && game.SeasonId == season.SeasonId
                                     && game.Status == GameStatuses.Final && game.CountsTowardRegularSeason
                                     && game.GameType == GameTypes.RegularSeason))
                             let hasDepthChart = db.TeamDepthChartEntries.Any(entry => (!playerId.HasValue || entry.PlayerId == playerId.Value)
                                 && db.TeamDepthCharts.Any(chart => chart.CurrentVersionId == entry.VersionId
                                     && db.TeamSeasons.Any(team => team.TeamSeasonId == chart.TeamSeasonId && team.SeasonId == season.SeasonId)))
                             where hasGames || hasDepthChart || season.EndYear == selectedYear
                             orderby season.EndYear descending
                             select new SeasonRead(season.SeasonId,
                                 new PlayerSeasonOption(season.EndYear, season.Label, hasGames, hasDepthChart)))
            .ToArrayAsync(cancellationToken);
        if (options.All(row => row.Option.SeasonEndYear != selectedYear))
            options = options.Append(new SeasonRead(null, new((short)selectedYear,
                $"{selectedYear - 1}–{selectedYear % 100:00}", false, false)))
                .OrderByDescending(row => row.Option.SeasonEndYear).ToArray();
        return options;
    }

    private async Task<AssociationRead[]> AssociationsAsync(long[] playerIds, int year, CancellationToken cancellationToken)
    {
        if (playerIds.Length == 0) return [];
        var observedGames = await (from participation in db.GamePlayers.AsNoTracking()
                                   join game in db.Games on participation.GameId equals game.GameId
                                   join team in db.TeamSeasons on participation.TeamSeasonId equals team.TeamSeasonId
                                   join season in db.Seasons on team.SeasonId equals season.SeasonId
                                   where playerIds.Contains(participation.PlayerId) && season.EndYear == year
                                       && game.Status == GameStatuses.Final && game.CountsTowardRegularSeason
                                       && game.GameType == GameTypes.RegularSeason
                                   select new AssociationObservation(participation.PlayerId, team.TeamSeasonId, team.FranchiseId,
                                       team.Name, team.BrefCode, season.EndYear, true, null, null, null))
            .Distinct().ToArrayAsync(cancellationToken);
        var observedDepths = await (from entry in db.TeamDepthChartEntries.AsNoTracking()
                                   join chart in db.TeamDepthCharts on entry.VersionId equals chart.CurrentVersionId
                                   join version in db.TeamDepthChartVersions on chart.CurrentVersionId equals version.VersionId
                                   join snapshot in db.SourceSnapshots on version.SourceSnapshotId equals snapshot.SnapshotId
                                   join team in db.TeamSeasons on chart.TeamSeasonId equals team.TeamSeasonId
                                   join season in db.Seasons on team.SeasonId equals season.SeasonId
                                   where playerIds.Contains(entry.PlayerId) && season.EndYear == year
                                   select new AssociationObservation(entry.PlayerId, team.TeamSeasonId, team.FranchiseId,
                                       team.Name, team.BrefCode, season.EndYear, false, entry.PositionCode,
                                       snapshot.Provider, snapshot.FetchedAt)).ToArrayAsync(cancellationToken);
        return observedGames.Concat(observedDepths).GroupBy(row => new { row.PlayerId, row.TeamSeasonId })
            .Select(group =>
            {
                var row = group.First();
                var source = group.FirstOrDefault(item => item.Position is not null);
                return new AssociationRead(row.PlayerId, new(row.TeamSeasonId, row.FranchiseId, row.Name, row.Code,
                    row.SeasonEndYear, group.Any(item => item.FromGame), source is not null,
                    OrderedPositions(group.Where(item => item.Position is not null).Select(item => item.Position!)),
                    source?.Provider, source?.FetchedAt));
            }).OrderBy(row => row.Association.Name).ThenBy(row => row.Association.TeamSeasonId).ToArray();
    }

    private short CurrentSeasonEndYear() => NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow());
    private static void Validate(int year, long? teamSeasonId, int page, int pageSize)
    {
        if (year is < 1947 or > 9999 || teamSeasonId is <= 0 || page is < 1 or > 1000000 || pageSize is < 1 or > 100)
            throw new ArgumentException("Valid NBA season, team, page (1–1000000), and page size (1–100) are required.");
    }

    private static string[] OrderedPositions(IEnumerable<string> positions) => positions.Distinct()
        .OrderBy(position => position switch { "PG" => 0, "SG" => 1, "SF" => 2, "PF" => 3, "C" => 4, _ => 5 })
        .ThenBy(position => position).ToArray();
    private sealed class MembershipKey { public long PlayerId { get; init; } public long TeamSeasonId { get; init; } }
    private sealed record SeasonRead(long? SeasonId, PlayerSeasonOption Option);
    private sealed record AssociationObservation(long PlayerId, long TeamSeasonId, long FranchiseId, string Name,
        string? Code, short SeasonEndYear, bool FromGame, string? Position, string? Provider, DateTimeOffset? FetchedAt);
    private sealed record AssociationRead(long PlayerId, PlayerTeamAssociation Association);
}
