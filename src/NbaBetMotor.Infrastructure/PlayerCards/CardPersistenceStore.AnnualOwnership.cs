using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class CardPersistenceStore
{
    private async Task<AnnualCardJobRecord> LockOwningAnnualJobAsync(long jobId, StoredCardSnapshot snapshot,
        long? referenceId, string scope, CancellationToken token)
    {
        var owner = await db.AnnualCardJobs.FromSqlInterpolated(
                $"SELECT * FROM ml.annual_card_jobs WHERE job_id = {jobId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
        if (owner is null || owner.Status != "running" || snapshot.Capture.Kind != "annual" || scope != "full"
            || owner.SeasonEndYear != snapshot.Capture.SeasonEndYear || owner.SnapshotId != snapshot.SnapshotId
            || referenceId.HasValue)
            throw new InvalidOperationException("The owning annual job is inactive or does not own this frozen season.");
        return owner;
    }

    private Task BindOwningAnnualRunAsync(long? jobId, long runId, CancellationToken token) => !jobId.HasValue
        ? Task.CompletedTask
        : db.AnnualCardJobs.Where(j => j.JobId == jobId.Value && j.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.RunId, runId), token);

    private async Task ValidateOwningAnnualRunAsync(CardPublicationRequest request, StoredCardSnapshot snapshot,
        long profileId, CardPublicationEntry[] entries, CancellationToken token)
    {
        var run = await db.CardGenerationRuns.AsNoTracking()
            .SingleOrDefaultAsync(r => r.RunId == request.OwningAnnualRunId, token);
        var expectedKey = $"annual-job:{request.OwningAnnualJobId!.Value}";
        if (run is null || run.Status != "succeeded" || run.Kind != "annual" || run.IdempotencyKey != expectedKey
            || run.SnapshotId != snapshot.SnapshotId || run.ProfileId != profileId
            || run.SeasonEndYear != snapshot.Capture.SeasonEndYear || run.AsOfDateExclusive.HasValue
            || run.ReferencePublicationId.HasValue || run.PublicationScope != "full"
            || !run.ExpectedPlayerIds.Order().SequenceEqual(entries.Select(e => e.PlayerId)))
            throw new InvalidOperationException("Annual publication must use its owning successful run and exact frozen season.");
        var items = await db.CardRunItems.AsNoTracking().Where(i => i.RunId == run.RunId).OrderBy(i => i.PlayerId).ToArrayAsync(token);
        if (items.Length != entries.Length || items.Where((item, index) => item.Status != "succeeded"
                || item.PlayerId != entries[index].PlayerId || item.AnnualCardId != entries[index].AnnualCardId
                || item.DailyStateId.HasValue).Any())
            throw new InvalidOperationException("Annual publication entries differ from the successful owning run.");
    }

    private Task CompleteOwningAnnualJobAsync(CardPublicationRequest request, CardPublicationInfo publication, CancellationToken token) =>
        !request.OwningAnnualJobId.HasValue ? Task.CompletedTask : db.AnnualCardJobs.Where(j => j.JobId == request.OwningAnnualJobId.Value
                && j.Status == "running" && j.SnapshotId == request.SnapshotId)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, "succeeded").SetProperty(j => j.ReadinessStatus, "ready")
                .SetProperty(j => j.RunId, request.OwningAnnualRunId).SetProperty(j => j.PublicationId, publication.PublicationId)
                .SetProperty(j => j.CompletedAt, clock.GetUtcNow()).SetProperty(j => j.ErrorCode, (string?)null)
                .SetProperty(j => j.Message, (string?)null), token);
}
