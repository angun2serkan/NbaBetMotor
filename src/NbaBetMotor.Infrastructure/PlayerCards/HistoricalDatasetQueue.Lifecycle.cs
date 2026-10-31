using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalDatasetQueue
{
    public async Task<HistoricalDatasetJobInfo> CancelAsync(long jobId, CancellationToken cancellationToken = default)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", cancellationToken);
        var job = await LockJobAsync(jobId, cancellationToken)
            ?? throw new KeyNotFoundException("Tarihsel hazırlama işi bulunamadı.");
        if (job.Status is not ("queued" or "capturing" or "running" or "cancel_requested"))
            throw new DailyCardJobConflictException("Bu tarihsel iş artık iptal edilemez.");
        var info = await GetCoreAsync(job, cancellationToken);
        var complete = job.Status != "queued" && info.Dataset.Days.Count > 0 && info.Dataset.Days.All(d => d.Status == "ready");
        var status = complete ? "prepared" : job.Status == "queued" ? "cancelled" : "cancel_requested";
        DateOnly? checkpoint = complete ? info.Dataset.Days[info.Dataset.Days.Count - 1].AsOfDateExclusive : job.LastCompletedDate;
        DateTimeOffset? completedAt = status is "prepared" or "cancelled" ? clock.GetUtcNow() : null;
        await db.HistoricalDatasetJobs.Where(j => j.JobId == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(j => j.Status, status)
            .SetProperty(j => j.LastCompletedDate, checkpoint)
            .SetProperty(j => j.CompletedAt, completedAt)
            .SetProperty(j => j.ErrorCode, status == "cancelled" ? "job_cancelled" : null)
            .SetProperty(j => j.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu." : null), cancellationToken);
        var updated = await LockJobAsync(jobId, cancellationToken);
        var result = await GetCoreAsync(updated!, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<HistoricalDatasetJobInfo> RetryAsync(long jobId, RetryHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 160)
            throw new ArgumentException("En fazla 160 karakterli bir istek anahtarı gereklidir.", nameof(request));
        EnsureOwnTransaction();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", cancellationToken);
            var parent = await LockJobAsync(jobId, cancellationToken)
                ?? throw new KeyNotFoundException("Tarihsel hazırlama işi bulunamadı.");
            var existing = await db.HistoricalDatasetJobs.AsNoTracking()
                .SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (existing.ParentJobId != jobId) throw new DailyCardJobConflictException("İstek anahtarı başka bir işe ait.");
                var replay = await GetCoreAsync(existing, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return replay;
            }
            if (parent.Status is not ("cancelled" or "interrupted" or "failed" or "partial"))
                throw new DailyCardJobConflictException("Yalnız durmuş ve tamamlanamamış tarihsel işler yeniden denenebilir.");
            await EnsureIdleAsync(cancellationToken);
            if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.ParentJobId == jobId, cancellationToken))
                throw new DailyCardJobConflictException("Bu iş için yeniden deneme zaten var. Son deneme üzerinden ilerleyin.");
            var info = await GetCoreAsync(parent, cancellationToken);
            if (info.Dataset.Status != "building")
                throw new DailyCardJobConflictException("Yeniden deneme yalnız aynı hazırlık veri setinde yapılabilir.");
            var child = new HistoricalDatasetJobRecord
            {
                SeasonEndYear = parent.SeasonEndYear, SourceId = parent.SourceId, DatasetId = parent.DatasetId,
                ReferencePublicationId = parent.ReferencePublicationId, ProfileId = parent.ProfileId,
                FromDate = parent.FromDate, ToDate = parent.ToDate, ParentJobId = parent.JobId,
                IdempotencyKey = request.IdempotencyKey, CreatedAt = clock.GetUtcNow()
            };
            db.HistoricalDatasetJobs.Add(child);
            await db.SaveChangesAsync(cancellationToken);
            var result = Info(child, info.Dataset);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally { db.ChangeTracker.Clear(); }
    }

    private Task<HistoricalDatasetJobRecord?> LockJobAsync(long jobId, CancellationToken token) =>
        db.HistoricalDatasetJobs.FromSqlInterpolated($"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={jobId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
}
