using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class CardPersistenceStore
{
    public async Task<CardRunInfo> CreateRunAsync(CardRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.OwningDailyJobId.HasValue && request.OwningAnnualJobId.HasValue)
            throw new ArgumentException("A run belongs to at most one production job.");
        if (request.OwningAnnualJobId is { } annualJobId && (annualJobId <= 0 || request.Kind != "annual"
            || request.IdempotencyKey != FormattableString.Invariant($"annual-job:{annualJobId}")))
            throw new ArgumentException("An owning annual run requires its positive job ID and exact annual-job request key.");
        var kind = request.Kind == "historical_daily_backfill" ? "daily" : request.Kind;
        ValidateKind(kind);
        var snapshot = await LoadSnapshotAsync(request.SnapshotId, cancellationToken);
        var players = PlayerSet(request.PlayerIds);
        ValidateFamily(snapshot, kind, request.SeasonEndYear, request.AsOfDateExclusive, request.PublicationScope, players);
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || string.IsNullOrWhiteSpace(request.LogicalJobKey))
            throw new ArgumentException("Idempotency and logical job keys are required.");
        return await WriteAsync(async () =>
        {
            var profile = await ProfileAsync(kind, cancellationToken);
            await LockAsync("card-job:" + request.LogicalJobKey, cancellationToken);
            if (request.OwningDailyJobId.HasValue)
                await LockOwningDayAsync(request.OwningDailyJobId.Value, snapshot, request.ReferencePublicationId,
                    request.PublicationScope, cancellationToken);
            if (request.OwningAnnualJobId.HasValue)
                await LockOwningAnnualJobAsync(request.OwningAnnualJobId.Value, snapshot, request.ReferencePublicationId,
                    request.PublicationScope, cancellationToken);
            var existing = await db.CardGenerationRuns.AsNoTracking().SingleOrDefaultAsync(r => r.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (existing.Kind != request.Kind || existing.SnapshotId != request.SnapshotId
                    || existing.ProfileId != profile.ProfileId || existing.ReferencePublicationId != request.ReferencePublicationId
                    || existing.PublicationScope != request.PublicationScope || existing.ParentRunId != request.ParentRunId
                    || existing.LogicalJobKey != request.LogicalJobKey || !existing.ExpectedPlayerIds.SequenceEqual(players))
                    throw new InvalidOperationException("Idempotency key belongs to a different card job.");
                await BindOwningAnnualRunAsync(request.OwningAnnualJobId, existing.RunId, cancellationToken);
                return await GetRunAsync(existing.RunId, cancellationToken);
            }
            if (await db.CardGenerationRuns.AsNoTracking().AnyAsync(r => r.LogicalJobKey == request.LogicalJobKey
                && (r.Status == "queued" || r.Status == "capturing" || r.Status == "running"), cancellationToken))
                throw new InvalidOperationException("This logical card job is already active.");
            await ValidateReferencePublicationAsync(kind, request.SeasonEndYear, request.ReferencePublicationId, cancellationToken);
            CardRunInfo? parent = null;
            if (request.ParentRunId.HasValue)
            {
                var p = await db.CardGenerationRuns.AsNoTracking().SingleAsync(r => r.RunId == request.ParentRunId.Value, cancellationToken);
                if (p.SnapshotId != request.SnapshotId || p.ProfileId != profile.ProfileId || p.Kind != request.Kind
                    || p.PublicationScope != request.PublicationScope || p.ReferencePublicationId != request.ReferencePublicationId
                    || !p.ExpectedPlayerIds.SequenceEqual(players) || p.Status is not ("failed" or "partial" or "interrupted" or "cancelled"))
                    throw new ArgumentException("Retry must inherit the complete frozen scope and dependencies of a terminal job.");
                parent = await GetRunAsync(p.RunId, cancellationToken);
            }
            var now = clock.GetUtcNow();
            var run = new CardGenerationRunRecord { Kind = request.Kind, SeasonEndYear = (short)request.SeasonEndYear,
                AsOfDateExclusive = request.AsOfDateExclusive, ProfileId = profile.ProfileId, SnapshotId = request.SnapshotId,
                ReferencePublicationId = request.ReferencePublicationId, PublicationScope = request.PublicationScope,
                ExpectedPlayerIds = players, IdempotencyKey = request.IdempotencyKey, LogicalJobKey = request.LogicalJobKey,
                ParentRunId = request.ParentRunId, Status = "queued", ReadinessStatus = Readiness(snapshot), CreatedAt = now, UpdatedAt = now };
            db.CardGenerationRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken);
            foreach (var player in players)
            {
                var reused = parent?.Items.Single(i => i.PlayerId == player);
                db.CardRunItems.Add(new CardRunItemRecord { RunId = run.RunId, PlayerId = player,
                    Status = reused?.Status == "succeeded" ? "succeeded" : "queued",
                    AnnualCardId = reused?.Status == "succeeded" ? reused.AnnualCardId : null,
                    DailyStateId = reused?.Status == "succeeded" ? reused.DailyStateId : null, UpdatedAt = now });
            }
            await db.SaveChangesAsync(cancellationToken);
            await BindOwningAnnualRunAsync(request.OwningAnnualJobId, run.RunId, cancellationToken);
            return await GetRunAsync(run.RunId, cancellationToken);
        }, cancellationToken);
    }

    public async Task<CardRunInfo> GetRunAsync(long runId, CancellationToken cancellationToken = default)
    {
        var run = await db.CardGenerationRuns.AsNoTracking().SingleOrDefaultAsync(r => r.RunId == runId, cancellationToken)
            ?? throw new KeyNotFoundException("Card run was not found.");
        var items = await db.CardRunItems.AsNoTracking().Where(i => i.RunId == runId).OrderBy(i => i.PlayerId)
            .Select(i => new CardRunItemInfo(i.PlayerId, i.Status, i.AnnualCardId, i.DailyStateId, i.ErrorCode)).ToArrayAsync(cancellationToken);
        return new(run.RunId, run.Status, run.ReadinessStatus, run.SnapshotId!.Value,
            Array.AsReadOnly(run.ExpectedPlayerIds), Array.AsReadOnly(items));
    }

    public Task SaveRunItemAsync(long runId, long playerId, string status, long? annualCardId = null,
        long? dailyStateId = null, string? errorCode = null, CancellationToken cancellationToken = default) =>
        WriteAsync(async () =>
        {
            if (status is not ("queued" or "running" or "succeeded" or "failed")) throw new ArgumentException("Invalid card item status.");
            if (status == "failed" && string.IsNullOrWhiteSpace(errorCode)) throw new ArgumentException("Failed items require an error code.");
            await LockAsync($"card-run:{runId}", cancellationToken);
            var run = await db.CardGenerationRuns.FromSqlInterpolated(
                    $"SELECT * FROM ml.card_generation_runs WHERE run_id = {runId} FOR UPDATE")
                .AsNoTracking().SingleAsync(cancellationToken);
            var item = await db.CardRunItems.AsNoTracking().SingleOrDefaultAsync(i => i.RunId == runId && i.PlayerId == playerId, cancellationToken)
                ?? throw new ArgumentException("Player is outside this run's expected universe.");
            var identical = item.Status == status && item.AnnualCardId == annualCardId
                && item.DailyStateId == dailyStateId && item.ErrorCode == errorCode;
            if (identical) return true;
            if (run.Status is not ("queued" or "capturing" or "running") || item.Status == "succeeded")
                throw new InvalidOperationException("Terminal runs and successful items cannot be overwritten; create a retry.");
            if (status == "succeeded")
                await ValidateEntryAsync(new(playerId, annualCardId, dailyStateId), run.Kind == "annual" ? "annual" : "daily",
                    run.SeasonEndYear, run.AsOfDateExclusive, run.SnapshotId!.Value, run.ProfileId, run.ReferencePublicationId, cancellationToken);
            else if (annualCardId.HasValue || dailyStateId.HasValue) throw new ArgumentException("Only successful items may link results.");
            await db.CardRunItems.AsNoTracking().Where(i => i.RunId == runId && i.PlayerId == playerId).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, status).SetProperty(i => i.AnnualCardId, annualCardId)
                .SetProperty(i => i.DailyStateId, dailyStateId).SetProperty(i => i.ErrorCode, errorCode)
                .SetProperty(i => i.UpdatedAt, clock.GetUtcNow()), cancellationToken);
            await db.CardGenerationRuns.AsNoTracking().Where(r => r.RunId == runId).ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, "running").SetProperty(r => r.UpdatedAt, clock.GetUtcNow()), cancellationToken);
            return true;
        }, cancellationToken);

    public Task<CardRunInfo> CompleteRunAsync(long runId, CancellationToken cancellationToken = default) =>
        WriteAsync(async () =>
        {
            await LockAsync($"card-run:{runId}", cancellationToken);
            _ = await db.CardGenerationRuns.FromSqlInterpolated(
                    $"SELECT * FROM ml.card_generation_runs WHERE run_id = {runId} FOR UPDATE")
                .AsNoTracking().SingleAsync(cancellationToken);
            var run = await GetRunAsync(runId, cancellationToken);
            if (run.Status is "succeeded" or "partial" or "failed") return run;
            if (run.Status is not ("queued" or "capturing" or "running")
                || !run.Items.Select(i => i.PlayerId).SequenceEqual(run.ExpectedPlayerIds)
                || run.Items.Any(i => i.Status is "queued" or "running"))
                throw new InvalidOperationException("Every expected item must reach a terminal result before completion.");
            var status = run.Items.All(i => i.Status == "succeeded") ? "succeeded"
                : run.Items.Any(i => i.Status == "succeeded") ? "partial" : "failed";
            await db.CardGenerationRuns.AsNoTracking().Where(r => r.RunId == runId).ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, status).SetProperty(r => r.UpdatedAt, clock.GetUtcNow()), cancellationToken);
            return await GetRunAsync(runId, cancellationToken);
        }, cancellationToken);

    private static long[] PlayerSet(IReadOnlyList<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0 || ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("Expected player IDs must be positive, distinct and nonempty.");
        return ids.Order().ToArray();
    }

    private static void ValidateFamily(StoredCardSnapshot snapshot, string kind, int year, DateOnly? cutoff,
        string scope, long[] players)
    {
        if (scope is not ("full" or "subset") || snapshot.Capture.Kind != kind || snapshot.Capture.SeasonEndYear != year
            || snapshot.Capture.AsOfDateExclusive != cutoff || players.Except(snapshot.Capture.PlayerIds).Any()
            || (scope == "full" && !players.SequenceEqual(snapshot.Capture.PlayerIds.Order())))
            throw new ArgumentException("Requested job/publication must match the frozen scope and exact expected player set.");
    }

    private static string Readiness(StoredCardSnapshot snapshot) => snapshot.Capture.QualityStatus == "blocked" ? "blocked_quality"
        : snapshot.Capture.SourceCoverage != "complete" || (snapshot.Capture.Kind == "annual" && !snapshot.Capture.IsSeasonClosed) ? "waiting_source"
        : snapshot.Capture.QualityStatus != "accepted" ? "unknown" : "ready";
}
