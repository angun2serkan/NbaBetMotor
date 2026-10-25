using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Scraping;

internal sealed partial class GameImportWriter
{
    /// <summary>Only the reconciliation service may select NBA datasets; its transaction owns identity, evidence and publication.</summary>
    private async Task<Game> SaveNbaAsync(GameImportBatch batch, CancellationToken ct)
    {
        var db = _session.Context;
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("NBA publication requires the source reconciliation transaction.");
        var id = batch.Game.GameId;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({id});", ct);
        if (!await db.GameExternalIds.AnyAsync(x => x.Provider == SourceProviders.Nba && x.ExternalId == batch.SourceGameId && x.GameId == id, ct)
            || !await db.SourceSnapshots.AnyAsync(x => x.SnapshotId == batch.SourceSnapshotId && x.Provider == SourceProviders.Nba && x.HttpStatus == 200, ct))
            throw new SourceImportValidationException("NBA yayın kimliği ve kaynak kanıtı eşleşmiyor.");
        if (await db.DataReviewCases.AnyAsync(x => x.GameId == id && (x.IsCurrent || x.Status == "approved" || x.KeepsApprovedData), ct))
            throw new SourceImportConflictException("Mevcut canonical veri incelemesi NBA yayınına karşı korunuyor.");
        var game = await _games.GetByIdAsync(id, ct) ?? throw new KeyNotFoundException("Canonical maç bulunamadı.");
        game.Status = GameStatuses.Final;
        game.ScheduledStartAt ??= batch.Game.ScheduledStartAt;
        game.OvertimeCount ??= batch.Game.OvertimeCount;
        game.Attendance ??= batch.Game.Attendance;
        game.ElapsedSeconds ??= batch.Game.ElapsedSeconds;
        var saved = await _games.UpdateAsync(game, ct);
        foreach (var incoming in batch.GameTeams)
        {
            var old = await db.GameTeams.SingleAsync(x => x.GameId == id && x.TeamSeasonId == incoming.TeamSeasonId, ct);
            if (old.ReportedScore != incoming.ReportedScore)
            {
                old.ReportedScore = incoming.ReportedScore; old.ScheduleSnapshotId = batch.SourceSnapshotId;
                await _gameTeams.UpsertAsync(old, ct);
            }
        }
        var existingScopes = await db.GameScopes.Where(x => x.GameId == id).ToDictionaryAsync(x => x.ScopeNo, ct);
        foreach (var scope in batch.GameScopes)
            if (!existingScopes.ContainsKey(scope.ScopeNo)) await _gameScopes.UpsertAsync(scope, ct);
        var existingPlayers = await db.GamePlayers.Where(x => x.GameId == id).ToDictionaryAsync(x => x.PlayerId, ct);
        var playerTeams = batch.PlayerBoxScores.Select(x => x.TeamSeasonId).ToHashSet();
        foreach (var player in batch.GamePlayers)
        {
            if (!existingPlayers.TryGetValue(player.PlayerId, out var old)) await _gamePlayers.UpsertAsync(player, ct);
            else if (playerTeams.Contains(player.TeamSeasonId))
            {
                old.IsStarter = player.IsStarter ?? old.IsStarter;
                if (old.ParticipationStatus == ParticipationStatuses.Unknown) old.ParticipationStatus = player.ParticipationStatus;
                old.StatusRaw ??= player.StatusRaw;
                await _gamePlayers.UpsertAsync(old, ct);
            }
        }
        foreach (var row in batch.TeamBoxScores) await _teamBoxScores.UpsertAsync(row, ct);
        foreach (var row in batch.PlayerBoxScores) await _playerBoxScores.UpsertAsync(row, ct);
        foreach (var row in batch.LineScores) await _lineScores.UpsertAsync(row, ct);
        var previousCoverage = await db.BoxScoreCoverage.Where(x => x.GameId == id).ToDictionaryAsync(x => (x.TeamSeasonId, x.ScopeNo, x.Dataset), ct);
        foreach (var row in batch.Coverage)
        {
            if (row.State != BoxScoreCoverageStates.Available && previousCoverage.ContainsKey((row.TeamSeasonId, row.ScopeNo, row.Dataset))) continue;
            await _coverage.UpsertAsync(row, ct);
        }
        foreach (var group in batch.Coverage.Where(x => x.State == BoxScoreCoverageStates.Available))
            await _warnings.ReplaceAsync(id, group.TeamSeasonId, group.ScopeNo, group.Dataset,
                batch.Warnings.Where(x => x.TeamSeasonId == group.TeamSeasonId && x.ScopeNo == group.ScopeNo && x.Dataset == group.Dataset).ToArray(), ct);
        return saved;
    }
}
