using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class AnnualCardManagementService
{
    public async Task<AnnualCardJobInfo> StartAsync(StartAnnualCardJobRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateKey(request.IdempotencyKey);
        await ValidateSeasonAsync(request.SeasonEndYear, requirePast: true, token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var existing = await db.AnnualCardJobs.AsNoTracking().SingleOrDefaultAsync(job => job.IdempotencyKey == request.IdempotencyKey, token);
        if (existing is not null)
        {
            if (existing.ParentJobId.HasValue || existing.SeasonEndYear != request.SeasonEndYear)
                throw new DailyCardJobConflictException("İstek anahtarı başka bir sezon kartı üretimi için kullanılmış.");
            await transaction.CommitAsync(token);
            return await GetJobAsync(existing.JobId, token);
        }
        await EnsureIdleAsync(token);
        var head = await store.GetHeadAsync("annual", request.SeasonEndYear, cancellationToken: token);
        var job = new AnnualCardJobRecord
        {
            SeasonEndYear = checked((short)request.SeasonEndYear), IdempotencyKey = request.IdempotencyKey,
            ExpectedHeadPublicationId = head?.PublicationId, CreatedAt = clock.GetUtcNow()
        };
        db.AnnualCardJobs.Add(job);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        db.ChangeTracker.Clear();
        return await GetJobAsync(job.JobId, token);
    }

    public async Task<AnnualCardJobInfo> RetryAsync(long jobId, RetryAnnualCardJobRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateKey(request.IdempotencyKey);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var parent = await db.AnnualCardJobs.AsNoTracking().SingleOrDefaultAsync(job => job.JobId == jobId, token)
            ?? throw new KeyNotFoundException("Annual card job was not found.");
        var existing = await db.AnnualCardJobs.AsNoTracking().SingleOrDefaultAsync(job => job.IdempotencyKey == request.IdempotencyKey, token);
        if (existing is not null)
        {
            if (existing.ParentJobId != jobId) throw new DailyCardJobConflictException("İstek anahtarı başka bir üretim için kullanılmış.");
            await transaction.CommitAsync(token);
            return await GetJobAsync(existing.JobId, token);
        }
        if (IsActive(parent.Status) || parent.Status == "succeeded")
            throw new DailyCardJobConflictException("Yalnız tamamlanamamış ve durmuş işler yeniden denenebilir.");
        await EnsureIdleAsync(token);
        var job = new AnnualCardJobRecord
        {
            SeasonEndYear = parent.SeasonEndYear, IdempotencyKey = request.IdempotencyKey, ParentJobId = parent.JobId,
            SnapshotId = parent.SnapshotId, RunId = parent.RunId, ExpectedHeadPublicationId = parent.ExpectedHeadPublicationId,
            ReadinessStatus = parent.SnapshotId.HasValue ? parent.ReadinessStatus : "unknown",
            GameCount = parent.GameCount, PlayerCount = parent.PlayerCount, ExcludedGameCount = parent.ExcludedGameCount,
            CreatedAt = clock.GetUtcNow()
        };
        db.AnnualCardJobs.Add(job);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        db.ChangeTracker.Clear();
        return await GetJobAsync(job.JobId, token);
    }

    public async Task<AnnualCardJobInfo> CancelAsync(long jobId, CancellationToken token = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var job = await LockJobAsync(jobId, token) ?? throw new KeyNotFoundException("Annual card job was not found.");
        if (job.Status == "cancel_requested")
        {
            await transaction.CommitAsync(token);
            return await GetJobAsync(jobId, token);
        }
        if (job.Status is not ("queued" or "capturing" or "running"))
            throw new DailyCardJobConflictException("Bu iş artık iptal edilemez.");
        var now = clock.GetUtcNow();
        var status = job.Status == "queued" ? "cancelled" : "cancel_requested";
        await db.AnnualCardJobs.Where(row => row.JobId == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.Status, status)
            .SetProperty(row => row.CompletedAt, status == "cancelled" ? now : (DateTimeOffset?)null), token);
        await transaction.CommitAsync(token);
        return await GetJobAsync(jobId, token);
    }

    private Task AdmissionLockAsync(CancellationToken token) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);

    private async Task EnsureIdleAsync(CancellationToken token)
    {
        if (await db.AnnualCardJobs.AsNoTracking().AnyAsync(job => job.Status == "queued" || job.Status == "capturing"
                || job.Status == "running" || job.Status == "cancel_requested", token)
            || await db.DailyCardJobs.AsNoTracking().AnyAsync(job => job.Status == "queued" || job.Status == "running"
                || job.Status == "cancel_requested", token)
            || await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(job => job.Status == "queued" || job.Status == "capturing"
                || job.Status == "running" || job.Status == "cancel_requested", token))
            throw new DailyCardJobConflictException("Bir oyuncu kartı üretimi zaten sırada veya çalışıyor. Önce o işi tamamlayın ya da iptal edin.");
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 160)
            throw new ArgumentException("A request key of at most 160 characters is required.");
    }
}
