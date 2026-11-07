using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalDatasetQueue
{
    public Task<HistoricalDatasetJobInfo> CancelAsync(long jobId, CancellationToken cancellationToken = default) =>
        CancelCoreAsync(jobId, true, (job, dataset) => Info(job, dataset!), cancellationToken);

    public Task<long> CancelRequestAsync(long jobId, CancellationToken token = default) =>
        CancelCoreAsync(jobId, false, (job, _) => job.JobId, token);

    private async Task<T> CancelCoreAsync<T>(long jobId, bool requireDataset,
        Func<HistoricalDatasetJobRecord, HistoricalDatasetInfo?, T> describe, CancellationToken token)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);
        var job = await LockJobAsync(jobId, token) ?? throw new KeyNotFoundException("Tarihsel hazırlama işi bulunamadı.");
        if (job.Status is not ("queued" or "capturing" or "running" or "cancel_requested"))
            throw new DailyCardJobConflictException("Bu tarihsel iş artık iptal edilemez.");
        var dataset = await BoundDatasetAsync(job, requireDataset, token);
        var complete = job.Status != "queued" && dataset is not null && dataset.Days.Count > 0 && dataset.Days.All(d => d.Status == "ready");
        var status = complete ? "prepared" : job.Status == "queued" ? "cancelled" : "cancel_requested";
        DateOnly? checkpoint = complete ? dataset!.Days[^1].AsOfDateExclusive : job.LastCompletedDate;
        DateTimeOffset? completedAt = status is "prepared" or "cancelled" ? clock.GetUtcNow() : null;
        await db.HistoricalDatasetJobs.Where(j => j.JobId == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(j => j.Status, status).SetProperty(j => j.LastCompletedDate, checkpoint)
            .SetProperty(j => j.CompletedAt, completedAt).SetProperty(j => j.ErrorCode, status == "cancelled" ? "job_cancelled" : null)
            .SetProperty(j => j.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu." : null), token);
        var updated = await LockJobAsync(jobId, token);
        var result = describe(updated!, dataset);
        await transaction.CommitAsync(token);
        return result;
    }

    public Task<HistoricalDatasetJobInfo> RetryAsync(long jobId, RetryHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default) =>
        RetryCoreAsync(jobId, request, true, (job, dataset) => Info(job, dataset!), cancellationToken);

    public Task<long> RetryRequestAsync(long jobId, RetryHistoricalDatasetRequest request, CancellationToken token = default) =>
        RetryCoreAsync(jobId, request, false, (job, _) => job.JobId, token);

    private async Task<T> RetryCoreAsync<T>(long jobId, RetryHistoricalDatasetRequest request, bool requireDataset,
        Func<HistoricalDatasetJobRecord, HistoricalDatasetInfo?, T> describe, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 160)
            throw new ArgumentException("En fazla 160 karakterli bir istek anahtarı gereklidir.", nameof(request));
        EnsureOwnTransaction();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);
            await RejectDeletedRequestKeyAsync(request.IdempotencyKey, token);
            var parent = await LockJobAsync(jobId, token) ?? throw new KeyNotFoundException("Tarihsel hazırlama işi bulunamadı.");
            await RejectDeletedRequestKeyAsync(parent.IdempotencyKey, token);
            ValidateRetryBindings(parent);
            // Legacy result contracts cannot represent unbound capture requests. Reject before any mutation.
            if (requireDataset && (!parent.DatasetId.HasValue || !parent.SourceId.HasValue))
                throw new DailyCardJobConflictException("Kaynak hazırlama aşamasındaki iş için üretim yönetimi API'sini kullanın.");
            var existing = await db.HistoricalDatasetJobs.AsNoTracking()
                .SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, token);
            if (existing is not null)
            {
                if (existing.ParentJobId != jobId) throw new DailyCardJobConflictException("İstek anahtarı başka bir işe ait.");
                ValidateRetryBindings(existing);
                var replay = describe(existing, await BoundDatasetAsync(existing, requireDataset, token));
                await transaction.CommitAsync(token);
                return replay;
            }
            if (parent.Status is not ("cancelled" or "interrupted" or "failed" or "partial"))
                throw new DailyCardJobConflictException("Yalnız durmuş ve tamamlanamamış tarihsel işler yeniden denenebilir.");
            await EnsureIdleAsync(token);
            if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.ParentJobId == jobId, token))
                throw new DailyCardJobConflictException("Bu iş için yeniden deneme zaten var. Son deneme üzerinden ilerleyin.");
            var dataset = await BoundDatasetAsync(parent, requireDataset, token);
            if (dataset is not null && dataset.Status != "building")
                throw new DailyCardJobConflictException("Yeniden deneme yalnız aynı hazırlık veri setinde yapılabilir.");
            var child = new HistoricalDatasetJobRecord
            {
                SeasonEndYear = parent.SeasonEndYear, SourceId = parent.SourceId, DatasetId = parent.DatasetId,
                SourceSelectionMode = parent.SourceSelectionMode, ExpectedSourceHash = parent.ExpectedSourceHash,
                ReferencePublicationId = parent.ReferencePublicationId, ProfileId = parent.ProfileId,
                FromDate = parent.FromDate, ToDate = parent.ToDate, ParentJobId = parent.JobId,
                IdempotencyKey = request.IdempotencyKey, CreatedAt = clock.GetUtcNow()
            };
            db.HistoricalDatasetJobs.Add(child);
            await db.SaveChangesAsync(token);
            var result = describe(child, dataset);
            await transaction.CommitAsync(token);
            return result;
        }
        finally { db.ChangeTracker.Clear(); }
    }

    private async Task<HistoricalDatasetInfo?> BoundDatasetAsync(HistoricalDatasetJobRecord job, bool required, CancellationToken token)
    {
        if (!job.DatasetId.HasValue || !job.SourceId.HasValue)
        {
            if (required) throw new DailyCardJobConflictException("Kaynak hazırlama aşamasındaki iş için üretim yönetimi API'sini kullanın.");
            return null;
        }
        var dataset = await datasets.GetInCurrentTransactionAsync(job.DatasetId.Value, token);
        _ = Info(job, dataset);
        return dataset;
    }

    private static void ValidateRetryBindings(HistoricalDatasetJobRecord job)
    {
        if (job.SourceId.HasValue != job.DatasetId.HasValue
            || (!job.DatasetId.HasValue && (job.SourceSelectionMode != "capture_expected" || !IsExpectedSourceHash(job.ExpectedSourceHash))))
            throw new DailyCardJobConflictException("Yeniden deneme için sabit kaynak/veri seti bağı veya geçerli kaynak yakalama seçimi gerekir.");
    }

    private Task<HistoricalDatasetJobRecord?> LockJobAsync(long jobId, CancellationToken token) =>
        db.HistoricalDatasetJobs.FromSqlInterpolated($"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={jobId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
}
