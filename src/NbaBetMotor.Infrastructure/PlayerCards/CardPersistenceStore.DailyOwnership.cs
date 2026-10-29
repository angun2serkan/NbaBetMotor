using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class CardPersistenceStore
{
    /// <summary>The parent row serializes creation/publication with cancellation and leader recovery.</summary>
    private async Task<DailyCardJobDayRecord> LockOwningDayAsync(long jobId, StoredCardSnapshot snapshot,
        long? referenceId, string scope, CancellationToken token)
    {
        var owner = await db.DailyCardJobs.FromSqlInterpolated(
                $"SELECT * FROM ml.daily_card_jobs WHERE job_id = {jobId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
        var capture = snapshot.Capture;
        if (owner is null || owner.Status != "running" || capture.Kind != "daily" || scope != "full"
            || owner.SeasonEndYear != capture.SeasonEndYear || capture.AsOfDateExclusive < owner.FromDate
            || capture.AsOfDateExclusive > owner.ToDate || owner.ReferencePublicationId != referenceId)
            throw new InvalidOperationException("The owning daily job is no longer active or does not own this frozen day.");
        var day = await db.DailyCardJobDays.AsNoTracking().SingleOrDefaultAsync(d => d.JobId == jobId
            && d.AsOfDateExclusive == capture.AsOfDateExclusive, token);
        if (day is null || day.SnapshotId != snapshot.SnapshotId || day.Status is not ("running" or "succeeded"))
            throw new InvalidOperationException("The owning daily job has no matching active frozen day.");
        return day;
    }

    private async Task ValidateOwningRunAsync(long runId, long jobId, StoredCardSnapshot snapshot, long profileId,
        CardPublicationRequest request, CardPublicationEntry[] entries, CancellationToken token)
    {
        var run = await db.CardGenerationRuns.AsNoTracking().SingleOrDefaultAsync(r => r.RunId == runId, token);
        var expectedKey = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"daily-job:{jobId}:{snapshot.Capture.AsOfDateExclusive:yyyy-MM-dd}");
        if (run is null || run.Status != "succeeded" || run.Kind != "daily" || run.IdempotencyKey != expectedKey
            || run.SnapshotId != snapshot.SnapshotId || run.ProfileId != profileId
            || run.SeasonEndYear != snapshot.Capture.SeasonEndYear || run.AsOfDateExclusive != snapshot.Capture.AsOfDateExclusive
            || run.ReferencePublicationId != request.ReferencePublicationId || run.PublicationScope != request.PublicationScope
            || !run.ExpectedPlayerIds.Order().SequenceEqual(entries.Select(e => e.PlayerId)))
            throw new InvalidOperationException("Publication must complete the exact successful run belonging to its daily job.");
        var items = await db.CardRunItems.AsNoTracking().Where(i => i.RunId == runId).OrderBy(i => i.PlayerId).ToArrayAsync(token);
        if (items.Length != entries.Length || items.Where((item, index) => item.Status != "succeeded"
                || item.PlayerId != entries[index].PlayerId || item.DailyStateId != entries[index].DailyStateId
                || item.AnnualCardId.HasValue).Any())
            throw new InvalidOperationException("Publication entries differ from the owning run's successful results.");
    }

    private Task CompleteOwningDayAsync(CardPublicationRequest request, CardPublicationInfo publication, CancellationToken token)
    {
        if (!request.OwningDailyJobId.HasValue) return Task.CompletedTask;
        // The job lock remains held until both the manifest/head and this progress record commit.
        return db.DailyCardJobDays.Where(d => d.JobId == request.OwningDailyJobId.Value
                && d.AsOfDateExclusive == publication.AsOfDateExclusive && d.SnapshotId == request.SnapshotId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "succeeded")
                .SetProperty(d => d.RunId, request.OwningDailyRunId).SetProperty(d => d.PublicationId, publication.PublicationId)
                .SetProperty(d => d.ErrorCode, (string?)null).SetProperty(d => d.Message, (string?)null), token);
    }
}
