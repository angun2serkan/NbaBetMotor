using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Application.Games;

/// <summary>Reads regular-season games and assembles their team, player and period data.</summary>
public sealed class GameQueryService(
    ISeasonRepository seasons, IGameRepository games, ITeamSeasonRepository teamSeasons,
    IGameTeamRepository gameTeams, IGameScopeRepository gameScopes, IGamePlayerRepository gamePlayers,
    IPlayerRepository players, ITeamBoxScoreRepository teamBasic, ITeamBoxScoreAdvancedRepository teamAdvanced,
    IPlayerBoxScoreRepository playerBasic, IPlayerBoxScoreAdvancedRepository playerAdvanced,
    ILineScoreRepository lineScores, IBoxScoreCoverageRepository coverage, IBoxScoreWarningRepository warnings, IDataReviewRepository reviews) : IGameQueryService
{
    public async Task<IReadOnlyList<GameListResponse>> GetBySeasonAsync(int seasonEndYear,
        DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken cancellationToken = default)
    {
        if (seasonEndYear is < 1947 or > 9999 || fromDate > toDate)
            throw new ArgumentException("Invalid season or date range.");
        var season = await seasons.GetByEndYearAsync((short)seasonEndYear, cancellationToken);
        if (season is null) return Array.Empty<GameListResponse>();
        var teams = (await teamSeasons.GetBySeasonAsync(season.SeasonId, cancellationToken))
            .ToDictionary(x => x.TeamSeasonId);
        var result = new List<GameListResponse>();
        foreach (var game in await games.GetBySeasonAsync(season.SeasonId, true, cancellationToken))
        {
            if (fromDate is not null && game.GameDate < fromDate || toDate is not null && game.GameDate > toDate)
                continue;
            var sides = await gameTeams.GetByGameAsync(game.GameId, cancellationToken);
            var home = sides.SingleOrDefault(x => x.Side == GameSides.Home);
            var away = sides.SingleOrDefault(x => x.Side == GameSides.Away);
            result.Add(new(game.GameId, game.BrefGameId, game.GameDate, game.Status,
                away is null ? null : teams.GetValueOrDefault(away.TeamSeasonId)?.Name,
                home is null ? null : teams.GetValueOrDefault(home.TeamSeasonId)?.Name,
                away?.ReportedScore, home?.ReportedScore, game.OvertimeCount));
        }
        return result.OrderBy(x => x.GameDate).ThenBy(x => x.GameId).ToArray();
    }

    public async Task<GameDetailQueryResult> GetByIdAsync(long gameId, short scopeNo = 0,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(scopeNo);
        var game = await games.GetByIdAsync(gameId, cancellationToken);
        if (game is null || !game.CountsTowardRegularSeason)
            return new GameDetailQueryResult(null, "Regular season game not found");
        var scopes = (await gameScopes.GetByGameAsync(gameId, cancellationToken)).Where(x => x.ScopeNo <= 4 + (game.OvertimeCount ?? 0)).ToArray();
        var selected = scopes.SingleOrDefault(x => x.ScopeNo == scopeNo);
        if (selected is null) return new GameDetailQueryResult(null, "Game scope not found");
        // The repositories share one scoped PostgreSQL session; keep these reads sequential.
        var teams = (await teamSeasons.GetBySeasonAsync(game.SeasonId, cancellationToken))
            .ToDictionary(x => x.TeamSeasonId);
        var sideRows = await gameTeams.GetByGameAsync(gameId, cancellationToken);
        var teamBasicRows = (await teamBasic.GetByGameAsync(gameId, cancellationToken))
            .Where(x => x.ScopeNo == scopeNo).ToDictionary(x => x.TeamSeasonId);
        var teamAdvancedRows = (await teamAdvanced.GetByGameAsync(gameId, cancellationToken))
            .Where(x => x.ScopeNo == scopeNo).ToDictionary(x => x.TeamSeasonId);
        var playerBasicRows = (await playerBasic.GetByGameAsync(gameId, cancellationToken))
            .Where(x => x.ScopeNo == scopeNo).ToDictionary(x => x.PlayerId);
        var playerAdvancedRows = (await playerAdvanced.GetByGameAsync(gameId, cancellationToken))
            .Where(x => x.ScopeNo == scopeNo).ToDictionary(x => x.PlayerId);
        var namedPlayers = new List<PlayerBoxScoreResponse>();
        foreach (var entry in await gamePlayers.GetByGameAsync(gameId, cancellationToken))
        {
            var player = await players.GetByIdAsync(entry.PlayerId, cancellationToken);
            if (player is null) continue;
            namedPlayers.Add(new(entry.PlayerId, player.FullName, player.BrefPlayerId, entry.TeamSeasonId,
                entry.ParticipationStatus, entry.IsStarter, playerBasicRows.GetValueOrDefault(entry.PlayerId),
                playerAdvancedRows.GetValueOrDefault(entry.PlayerId)));
        }
        var periods = await lineScores.GetByGameAsync(gameId, cancellationToken);
        var datasetCoverage = await coverage.GetByGameAsync(gameId, cancellationToken);
        var review = await reviews.GetCurrentAsync(gameId, cancellationToken);
        var effectiveApproval = review;
        if (review is { KeepsApprovedData: true } && review.DraftJson == "[]")
        {
            var latest = (await reviews.HistoryAsync(gameId, cancellationToken)).FirstOrDefault();
            if (latest is not null) effectiveApproval = await reviews.GetAsync(latest.ReviewId, cancellationToken) ?? review;
        }
        if (effectiveApproval is not null && effectiveApproval.DraftJson != "[]")
            foreach (var basic in playerBasicRows.Values) basic.GameScore = null;
        var statisticWarnings = await warnings.GetByGameAsync(gameId, cancellationToken);
        var namedTeams = sideRows.Select(side => new TeamBoxScoreResponse(side.TeamSeasonId,
            teams[side.TeamSeasonId].Name, teams[side.TeamSeasonId].BrefCode, side.Side, side.ReportedScore,
            teamBasicRows.GetValueOrDefault(side.TeamSeasonId), teamAdvancedRows.GetValueOrDefault(side.TeamSeasonId)))
            .OrderBy(x => x.Side).ToArray();
        var seasonEndYear = (await seasons.GetAllAsync(cancellationToken))
            .SingleOrDefault(season => season.SeasonId == game.SeasonId)?.EndYear;
        return new GameDetailQueryResult(new GameDetailResponse(game, scopeNo, selected.Label!, scopes, namedTeams,
            namedPlayers.OrderBy(x => x.TeamSeasonId).ThenByDescending(x => x.IsStarter).ThenBy(x => x.Name).ToArray(),
            periods.Where(x => x.ScopeNo <= 4 + (game.OvertimeCount ?? 0)).ToArray(), datasetCoverage.Where(x => x.ScopeNo == scopeNo).ToArray(),
            statisticWarnings.Where(x => x.ScopeNo == scopeNo).ToArray(), review is null ? null : new GameReviewStatus(review.ReviewId, review.Status), seasonEndYear));
    }
}
