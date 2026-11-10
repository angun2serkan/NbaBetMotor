using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed partial class SecondHalfMinutesRuns
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    public async Task<bool> ProcessNextAsync(CancellationToken token)
    {
        var lease = await ClaimAsync(token);
        if (lease is null) return false;

        try
        {
            try { EnsureVersions(lease.Definition); }
            catch (HistoricalReadConflictException e)
            {
                await FinishRunAsync(lease, Failed, e.Code, token);
                return true;
            }

            while (await NextGameAsync(lease, token) is { } game)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var prediction = game.PredictionJson is { } stored
                        ? CardStorageJson.Read<SecondHalfMinutesBaselinePrediction>(stored)
                        : await baselines.PredictAsync(game.GameId, lease.Definition.DatasetId, lease.Definition.ManifestHash,
                            lease.Definition.BaselineSettings.B2FirstHalfWeight, token);
                    VerifyPrediction(lease.Definition, game, prediction);
                    // The scoring reader must only run after the immutable prediction is committed independently.
                    if (game.PredictionJson is null && !await SavePredictionAsync(lease, game.GameId, prediction, token)) return true;
                    var evaluation = await baselines.EvaluateAsync(prediction, token);
                    if (!await SaveOutcomeAsync(lease, game.GameId, evaluation, token)) return true;
                }
                catch (HistoricalReadConflictException e)
                {
                    if (!await RecordGameStopAsync(lease, game.GameId, Skipped, e.Code, token)) return true;
                }
                catch (KeyNotFoundException)
                {
                    if (!await RecordGameStopAsync(lease, game.GameId, Skipped, "historical_game_not_found", token)) return true;
                }
                catch (Exception e) when (e is not OutOfMemoryException and not AccessViolationException && !token.IsCancellationRequested)
                {
                    logger.LogWarning("Second-half run {RunId} stopped on game {GameId}. ErrorType={ErrorType}.",
                        lease.RunId, game.GameId, e.GetType().Name);
                    await RecordGameStopAsync(lease, game.GameId, Failed, "second_half_run_game_failed", token);
                    return true;
                }
            }
            await FinishRunAsync(lease, Completed, null, token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Graceful shutdown can hand back the lease immediately. A process crash leaves it to expire.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await FinishRunAsync(lease, Queued, null, timeout.Token); }
            catch (Exception e) when (e is not OutOfMemoryException and not AccessViolationException)
            {
                logger.LogWarning("Second-half run {RunId} lease will expire. ErrorType={ErrorType}.", lease.RunId, e.GetType().Name);
            }
            throw;
        }
    }

    private async Task<RunLease?> ClaimAsync(CancellationToken token)
    {
        db.ChangeTracker.Clear();
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var run = await db.SecondHalfMinutesRuns.FromSqlInterpolated($"""
            SELECT * FROM ml.second_half_minutes_runs
            WHERE status = 'queued' OR (status = 'running' AND lease_expires_at <= {now})
            ORDER BY created_at, run_id
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).AsTracking().SingleOrDefaultAsync(token);
        if (run is null) return null;
        var definition = Definition(run);
        var lease = new RunLease(run.RunId, Guid.NewGuid(), definition);
        run.Status = Running;
        run.LeaseToken = lease.Token;
        Renew(run, now);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return lease;
    }

    private Task<SecondHalfMinutesRunGameRecord?> NextGameAsync(RunLease lease, CancellationToken token) =>
        db.SecondHalfMinutesRunGames.AsNoTracking().Where(g => g.RunId == lease.RunId && (g.Status == Pending || g.Status == Predicted)
                && db.SecondHalfMinutesRuns.Any(r => r.RunId == lease.RunId && r.Status == Running && r.LeaseToken == lease.Token))
            .OrderBy(g => g.GameDate).ThenBy(g => g.GameId).FirstOrDefaultAsync(token);

    private Task<bool> SavePredictionAsync(RunLease lease, long gameId, SecondHalfMinutesBaselinePrediction prediction,
        CancellationToken token) => UpdateOwnedAsync(lease, gameId, (run, game, now) =>
    {
        game!.PredictionJson = CardStorageJson.Write(prediction);
        game.Status = Predicted;
        game.UpdatedAt = now;
        Renew(run, now);
    }, token);

    private Task<bool> SaveOutcomeAsync(RunLease lease, long gameId, SecondHalfMinutesBaselineEvaluation evaluation,
        CancellationToken token) => UpdateOwnedAsync(lease, gameId, (run, game, now) =>
    {
        AddScore(run.RunId, gameId, 1, TruthHash(evaluation.Actuals), evaluation, now);
        game!.Status = Completed;
        game.UpdatedAt = now;
        Renew(run, now);
    }, token);

    private Task<bool> RecordGameStopAsync(RunLease lease, long gameId, string status, string error, CancellationToken token) =>
        UpdateOwnedAsync(lease, gameId, (run, game, now) =>
        {
            game!.Status = status;
            game.ErrorCode = error;
            game.UpdatedAt = now;
            if (status == Failed) End(run, Failed, now, error);
            else Renew(run, now);
        }, token);

    private Task<bool> FinishRunAsync(RunLease lease, string status, string? error, CancellationToken token) =>
        UpdateOwnedAsync(lease, null, (run, _, now) => End(run, status, now, error), token);

    private async Task<bool> UpdateOwnedAsync(RunLease lease, long? gameId,
        Action<SecondHalfMinutesRunRecord, SecondHalfMinutesRunGameRecord?, DateTimeOffset> update, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var run = await LockRunAsync(lease.RunId, token);
        if (run is not { Status: Running } || run.LeaseToken != lease.Token) return false;
        var game = gameId.HasValue ? await db.SecondHalfMinutesRunGames.AsTracking()
            .SingleAsync(g => g.RunId == lease.RunId && g.GameId == gameId.Value, token) : null;
        update(run, game, clock.GetUtcNow());
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }

    private static void VerifyPrediction(SecondHalfMinutesRunDefinition definition, SecondHalfMinutesRunGameRecord game,
        SecondHalfMinutesBaselinePrediction prediction)
    {
        var input = prediction.Capture.Input;
        if (input.GameId != game.GameId || input.GameDate != game.GameDate || input.DatasetId != definition.DatasetId
            || input.ManifestHash != definition.ManifestHash || input.ReferencePublicationId != definition.ReferencePublicationId
            || input.ProfileVersion != definition.CardProfileVersion || prediction.Capture.InputVersion != definition.InputVersion
            || prediction.Settings != definition.BaselineSettings || !prediction.Baselines.Select(b => b.Id).SequenceEqual(definition.BaselineIds))
            throw new InvalidOperationException("The prediction checkpoint does not match the pinned run and game.");
    }

    private static void Renew(SecondHalfMinutesRunRecord run, DateTimeOffset now)
    {
        run.UpdatedAt = now;
        run.LeaseExpiresAt = now + LeaseDuration;
    }

    private sealed record RunLease(Guid RunId, Guid Token, SecondHalfMinutesRunDefinition Definition);
}
