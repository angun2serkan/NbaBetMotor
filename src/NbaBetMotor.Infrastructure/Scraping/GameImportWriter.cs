using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.Scraping;

/// <summary>
/// Persists a validated final-game batch atomically. Available datasets replace
/// their earlier rows; unavailable datasets retain successful historical facts.
/// </summary>
internal sealed partial class GameImportWriter : IGameImportWriter
{
    private readonly IReviewImportPolicy _reviewPolicy;
    private readonly IBoxScoreWarningRepository _warnings;
    private readonly IScrapeRunGameRepository _tracking;
    private readonly IUnitOfWork _unitOfWork;
    private readonly PostgresSession _session;
    private readonly IGameRepository _games;
    private readonly IGameTeamRepository _gameTeams;
    private readonly IGameScopeRepository _gameScopes;
    private readonly IGamePlayerRepository _gamePlayers;
    private readonly ITeamBoxScoreRepository _teamBoxScores;
    private readonly IPlayerBoxScoreRepository _playerBoxScores;
    private readonly ITeamBoxScoreAdvancedRepository _teamAdvanced;
    private readonly IPlayerBoxScoreAdvancedRepository _playerAdvanced;
    private readonly ILineScoreRepository _lineScores;
    private readonly IBoxScoreCoverageRepository _coverage;

    public GameImportWriter(
        IReviewImportPolicy reviewPolicy,
        IBoxScoreWarningRepository warnings,
        IScrapeRunGameRepository tracking,
        IUnitOfWork unitOfWork,
        PostgresSession session,
        IGameRepository games,
        IGameTeamRepository gameTeams,
        IGameScopeRepository gameScopes,
        IGamePlayerRepository gamePlayers,
        ITeamBoxScoreRepository teamBoxScores,
        IPlayerBoxScoreRepository playerBoxScores,
        ITeamBoxScoreAdvancedRepository teamAdvanced,
        IPlayerBoxScoreAdvancedRepository playerAdvanced,
        ILineScoreRepository lineScores,
        IBoxScoreCoverageRepository coverage)
    {
        _reviewPolicy = reviewPolicy;
        _warnings = warnings;
        _tracking = tracking;
        _unitOfWork = unitOfWork;
        _session = session;
        _games = games;
        _gameTeams = gameTeams;
        _gameScopes = gameScopes;
        _gamePlayers = gamePlayers;
        _teamBoxScores = teamBoxScores;
        _playerBoxScores = playerBoxScores;
        _teamAdvanced = teamAdvanced;
        _playerAdvanced = playerAdvanced;
        _lineScores = lineScores;
        _coverage = coverage;
    }

    public async Task<Game> SaveAsync(GameImportBatch batch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(batch.Game);
        cancellationToken.ThrowIfCancellationRequested();
        if (batch.Provider == SourceProviders.Nba) return await SaveNbaAsync(batch, cancellationToken);

        var gameId = batch.Game.GameId;
        if (gameId <= 0)
        {
            throw new ArgumentException("The import requires an existing game identity.", nameof(batch));
        }

        Game? savedGame = null;
        await _unitOfWork.ExecuteAsync(async transactionToken =>
        {
            // Serializes reparses of this game across separate scopes/processes.
            await ExecuteAsync("SELECT pg_advisory_xact_lock($1);", transactionToken,
                Parameter(NpgsqlDbType.Bigint, gameId));

            var existing = await _games.GetByIdAsync(gameId, transactionToken)
                ?? throw new KeyNotFoundException("The game to import does not exist.");
            if (existing.SeasonId != batch.Game.SeasonId)
            {
                throw new InvalidOperationException("An import cannot move a game to another season.");
            }

            var reviewDecision = await _reviewPolicy.PrepareAsync(batch, transactionToken);
            if (reviewDecision != ReviewImportDecision.Save)
            {
                if (reviewDecision == ReviewImportDecision.Quarantine)
                {
                    // Preserve existing facts; pending-review filters hide them from public statistics.
                    savedGame = await _games.UpdateAsync(batch.Game, transactionToken);
                    foreach (var team in batch.GameTeams) await _gameTeams.UpsertAsync(team, transactionToken);
                    foreach (var scope in batch.GameScopes) await _gameScopes.UpsertAsync(scope, transactionToken);
                    foreach (var line in batch.LineScores) await _lineScores.UpsertAsync(line, transactionToken);
                }
                else savedGame = existing;
                if (batch.TrackingRunId is { } reviewRun && batch.TrackingGameKey is { } reviewKey)
                {
                    var review = await _session.Context.DataReviewCases.SingleAsync(x => x.GameId == gameId && x.IsCurrent, transactionToken);
                    await _tracking.SetStateAsync(reviewRun, reviewKey, review.Status == "approved" || review.KeepsApprovedData
                        ? ScrapeGameStatuses.Succeeded : ScrapeGameStatuses.NeedsReview, gameId, batch.SourceSnapshotId, cancellationToken: transactionToken);
                }
                return;
            }
            var available = batch.Coverage
                .Where(row => row.State == BoxScoreCoverageStates.Available)
                .Select(row => (row.TeamSeasonId, row.ScopeNo, row.Dataset))
                .ToHashSet();
            bool IsAvailable(long teamId, short scopeNo, string dataset) =>
                available.Contains((teamId, scopeNo, dataset));

            // The final period set is authoritative, even when a corrected page
            // removes an overtime that appeared in an earlier parse.
            var scopeNumbers = batch.GameScopes.Select(row => row.ScopeNo).Distinct().ToArray();
            await DeleteObsoleteScopesAsync(gameId, scopeNumbers, transactionToken);

            var savedPlayerAdvanced = new List<(long TeamSeasonId, PlayerBoxScoreAdvanced Score)>();
            if (available.Any(key => key.Dataset == BoxScoreDatasets.PlayerBasic))
            {
                var oldBasic = await _playerBoxScores.GetByGameAsync(gameId, transactionToken);
                var oldTeams = oldBasic.ToDictionary(row => (row.PlayerId, row.ScopeNo), row => row.TeamSeasonId);
                foreach (var advanced in await _playerAdvanced.GetByGameAsync(gameId, transactionToken))
                {
                    if (oldTeams.TryGetValue((advanced.PlayerId, advanced.ScopeNo), out var teamId)
                        && IsAvailable(teamId, advanced.ScopeNo, BoxScoreDatasets.PlayerBasic)
                        && !IsAvailable(teamId, advanced.ScopeNo, BoxScoreDatasets.PlayerAdvanced) && batch.ReviewApproval is null)
                    {
                        savedPlayerAdvanced.Add((teamId, advanced));
                    }
                }
            }

            var savedTeamAdvanced = new List<TeamBoxScoreAdvanced>();
            if (available.Any(key => key.Dataset == BoxScoreDatasets.TeamBasic))
            {
                foreach (var advanced in await _teamAdvanced.GetByGameAsync(gameId, transactionToken))
                {
                    if (IsAvailable(advanced.TeamSeasonId, advanced.ScopeNo, BoxScoreDatasets.TeamBasic)
                        && !IsAvailable(advanced.TeamSeasonId, advanced.ScopeNo, BoxScoreDatasets.TeamAdvanced) && batch.ReviewApproval is null)
                    {
                        savedTeamAdvanced.Add(advanced);
                    }
                }
            }

            // Delete dependent extensions before basic rows. When advanced data
            // is unavailable, retained extensions are restored after the new basic rows.
            var playerAdvancedKeys = available
                .Where(key => key.Dataset is BoxScoreDatasets.PlayerBasic or BoxScoreDatasets.PlayerAdvanced)
                .Select(key => (key.TeamSeasonId, key.ScopeNo)).Distinct();
            foreach (var (teamId, scopeNo) in playerAdvancedKeys)
            {
                await ExecuteAsync("""
                    DELETE FROM nba.player_box_score_advanced AS advanced
                    USING nba.player_box_scores AS basic
                    WHERE advanced.game_id = basic.game_id
                      AND advanced.player_id = basic.player_id
                      AND advanced.scope_no = basic.scope_no
                      AND basic.game_id = $1 AND basic.team_season_id = $2 AND basic.scope_no = $3;
                    """, transactionToken, KeyParameters(gameId, teamId, scopeNo));
            }

            var teamAdvancedKeys = available
                .Where(key => key.Dataset is BoxScoreDatasets.TeamBasic or BoxScoreDatasets.TeamAdvanced)
                .Select(key => (key.TeamSeasonId, key.ScopeNo)).Distinct();
            foreach (var (teamId, scopeNo) in teamAdvancedKeys)
            {
                await ExecuteAsync("""
                    DELETE FROM nba.team_box_score_advanced
                    WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
                    """, transactionToken, KeyParameters(gameId, teamId, scopeNo));
            }

            foreach (var (teamId, scopeNo, dataset) in available)
            {
                var sql = dataset switch
                {
                    BoxScoreDatasets.PlayerBasic => """
                        DELETE FROM nba.player_box_scores
                        WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
                        """,
                    BoxScoreDatasets.TeamBasic => """
                        DELETE FROM nba.team_box_scores
                        WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
                        """,
                    BoxScoreDatasets.LineScore => """
                        DELETE FROM nba.line_scores
                        WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
                        """,
                    _ => null
                };
                if (sql is not null)
                {
                    await ExecuteAsync(sql, transactionToken, KeyParameters(gameId, teamId, scopeNo));
                }
            }

            savedGame = await _games.UpdateAsync(batch.Game, transactionToken);
            foreach (var team in batch.GameTeams)
            {
                await _gameTeams.UpsertAsync(team, transactionToken);
            }
            foreach (var scope in batch.GameScopes)
            {
                await _gameScopes.UpsertAsync(scope, transactionToken);
            }

            // Remove old appearances only when every player-basic dataset was
            // replaced; otherwise some retained facts still reference those players.
            var playerBasicCoverage = batch.Coverage
                .Where(row => row.Dataset == BoxScoreDatasets.PlayerBasic).ToArray();
            if (playerBasicCoverage.Length == batch.GameTeams.Count * batch.GameScopes.Count
                && playerBasicCoverage.All(row => row.State == BoxScoreCoverageStates.Available))
            {
                var playerIds = batch.GamePlayers.Select(row => row.PlayerId).Distinct().ToArray();
                await ExecuteAsync("""
                    DELETE FROM nba.game_players
                    WHERE game_id = $1 AND NOT (player_id = ANY($2));
                    """, transactionToken,
                    Parameter(NpgsqlDbType.Bigint, gameId),
                    Parameter(NpgsqlDbType.Array | NpgsqlDbType.Bigint, playerIds));
            }
            foreach (var player in batch.GamePlayers)
            {
                await _gamePlayers.UpsertAsync(player, transactionToken);
            }

            foreach (var score in batch.TeamBoxScores)
            {
                await _teamBoxScores.UpsertAsync(score, transactionToken);
            }
            foreach (var score in batch.PlayerBoxScores)
            {
                await _playerBoxScores.UpsertAsync(score, transactionToken);
            }
            foreach (var score in batch.LineScores)
            {
                await _lineScores.UpsertAsync(score, transactionToken);
            }
            foreach (var score in batch.TeamAdvanced)
            {
                await _teamAdvanced.UpsertAsync(score, transactionToken);
            }
            foreach (var score in batch.PlayerAdvanced)
            {
                await _playerAdvanced.UpsertAsync(score, transactionToken);
            }

            var incomingPlayerKeys = batch.PlayerBoxScores
                .Select(row => (row.TeamSeasonId, row.PlayerId, row.ScopeNo)).ToHashSet();
            foreach (var (teamId, score) in savedPlayerAdvanced)
            {
                if (incomingPlayerKeys.Contains((teamId, score.PlayerId, score.ScopeNo)))
                {
                    // Retained evidence keeps its original source snapshot.
                    await _playerAdvanced.UpsertAsync(score, transactionToken);
                }
            }
            var incomingTeamKeys = batch.TeamBoxScores
                .Select(row => (row.TeamSeasonId, row.ScopeNo)).ToHashSet();
            foreach (var score in savedTeamAdvanced)
            {
                if (incomingTeamKeys.Contains((score.TeamSeasonId, score.ScopeNo)))
                {
                    await _teamAdvanced.UpsertAsync(score, transactionToken);
                }
            }
            foreach (var row in batch.Coverage)
            {
                await _coverage.UpsertAsync(row, transactionToken);
            }
            foreach (var (teamId, scopeNo, dataset) in available)
                await _warnings.ReplaceAsync(gameId, teamId, scopeNo, dataset,
                    batch.Warnings.Where(x => x.TeamSeasonId == teamId && x.ScopeNo == scopeNo && x.Dataset == dataset).ToArray(),
                    transactionToken);
            // An unavailable advanced dataset can retain only facts whose players still have a basic row.
            // Remove warnings whose associated fact was removed or superseded during this reparse.
            await ExecuteAsync("""
                DELETE FROM nba.box_score_warnings w WHERE w.game_id=$1 AND NOT (
                    (w.dataset='player_basic' AND EXISTS (SELECT 1 FROM nba.player_box_scores b
                        WHERE b.game_id=w.game_id AND b.player_id=w.player_id AND b.team_season_id=w.team_season_id
                            AND b.scope_no=w.scope_no AND b.source_snapshot_id=w.source_snapshot_id)) OR
                    (w.dataset='player_advanced' AND EXISTS (SELECT 1 FROM nba.player_box_score_advanced b
                        WHERE b.game_id=w.game_id AND b.player_id=w.player_id AND b.scope_no=w.scope_no
                            AND b.source_snapshot_id=w.source_snapshot_id)) OR
                    (w.dataset='team_basic' AND EXISTS (SELECT 1 FROM nba.team_box_scores b
                        WHERE b.game_id=w.game_id AND b.team_season_id=w.team_season_id AND b.scope_no=w.scope_no
                            AND b.source_snapshot_id=w.source_snapshot_id)) OR
                    (w.dataset='team_advanced' AND EXISTS (SELECT 1 FROM nba.team_box_score_advanced b
                        WHERE b.game_id=w.game_id AND b.team_season_id=w.team_season_id AND b.scope_no=w.scope_no
                            AND b.source_snapshot_id=w.source_snapshot_id))
                );
                """, transactionToken, Parameter(NpgsqlDbType.Bigint, gameId));
            if (batch.ReviewApproval is not null) await _tracking.MarkReviewedAsync(gameId, transactionToken);
            if (batch.TrackingRunId is { } runId && batch.TrackingGameKey is { } key)
                await _tracking.SetStateAsync(runId, key, ScrapeGameStatuses.Succeeded, gameId, batch.SourceSnapshotId,
                    cancellationToken: transactionToken);
        }, cancellationToken);

        return savedGame ?? throw new InvalidOperationException("The game import did not complete.");
    }

    private async Task DeleteObsoleteScopesAsync(long gameId, short[] scopeNumbers, CancellationToken cancellationToken)
    {
        // Dependent rows must be removed in FK order before deleting a scope.
        string[] statements =
        [
            "DELETE FROM nba.player_box_score_advanced WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.team_box_score_advanced WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.player_box_scores WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.team_box_scores WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.line_scores WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.box_score_coverage WHERE game_id = $1 AND NOT (scope_no = ANY($2));",
            "DELETE FROM nba.game_scopes WHERE game_id = $1 AND NOT (scope_no = ANY($2));"
        ];
        foreach (var sql in statements)
        {
            await ExecuteAsync(sql, cancellationToken,
                Parameter(NpgsqlDbType.Bigint, gameId),
                Parameter(NpgsqlDbType.Array | NpgsqlDbType.Smallint, scopeNumbers));
        }
    }

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var command = await _session.CreateCommandAsync(sql, cancellationToken);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter[] KeyParameters(long gameId, long teamId, short scopeNo) =>
    [
        Parameter(NpgsqlDbType.Bigint, gameId),
        Parameter(NpgsqlDbType.Bigint, teamId),
        Parameter(NpgsqlDbType.Smallint, scopeNo)
    ];

    private static NpgsqlParameter Parameter(NpgsqlDbType type, object value) => new()
    {
        NpgsqlDbType = type,
        Value = value
    };
}
