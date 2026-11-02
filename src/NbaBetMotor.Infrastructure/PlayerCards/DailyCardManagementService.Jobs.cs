using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class DailyCardManagementService
{
    public async Task<DailyCardJobInfo> StartAsync(StartDailyCardJobRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateKey(request.IdempotencyKey);
        await ValidateSelectionAsync(request.TargetSeasonEndYear, request.FromDate, request.ToDate, request.AnnualPublicationId, token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var existing = await db.DailyCardJobs.AsNoTracking().SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, token);
        if (existing is not null)
        {
            if (existing.ParentJobId.HasValue || existing.SeasonEndYear != request.TargetSeasonEndYear || existing.FromDate != request.FromDate
                || existing.ToDate != request.ToDate || existing.ReferencePublicationId != request.AnnualPublicationId)
                throw new DailyCardJobConflictException("İstek anahtarı başka bir üretim için kullanılmış.");
            await transaction.CommitAsync(token);
            return await GetJobAsync(existing.JobId, token);
        }
        await EnsureIdleAsync(token);
        var job = new DailyCardJobRecord { SeasonEndYear = checked((short)request.TargetSeasonEndYear), FromDate = request.FromDate,
            ToDate = request.ToDate, ReferencePublicationId = request.AnnualPublicationId, IdempotencyKey = request.IdempotencyKey,
            CreatedAt = clock.GetUtcNow() };
        db.DailyCardJobs.Add(job);
        await db.SaveChangesAsync(token);
        // Pin correction expectations when the user submits the request, before any background capture.
        var heads = await (from h in db.CardPublicationHeads.AsNoTracking()
                           join profile in db.CardProfiles.AsNoTracking() on h.ProfileId equals profile.ProfileId
                           where h.Kind == "daily" && !h.IsCurrent && h.PublicationScope == "full"
                               && h.SeasonEndYear == request.TargetSeasonEndYear && profile.Version == CardCalculationProfile.DailyVersion
                               && h.AsOfDateExclusive >= request.FromDate && h.AsOfDateExclusive <= request.ToDate
                           select new { Date = h.AsOfDateExclusive!.Value, h.PublicationId }).ToDictionaryAsync(x => x.Date, token);
        for (var date = request.FromDate; date <= request.ToDate; date = date.AddDays(1))
            db.DailyCardJobDays.Add(new() { JobId = job.JobId, AsOfDateExclusive = date,
                ExpectedHeadPublicationId = heads.TryGetValue(date, out var head) ? head.PublicationId : null });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        db.ChangeTracker.Clear();
        return await GetJobAsync(job.JobId, token);
    }

    public async Task<DailyCardJobInfo> RetryAsync(long jobId, RetryDailyCardJobRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateKey(request.IdempotencyKey);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var parent = await db.DailyCardJobs.AsNoTracking().SingleOrDefaultAsync(j => j.JobId == jobId, token)
            ?? throw new KeyNotFoundException("Daily card job was not found.");
        var existing = await db.DailyCardJobs.AsNoTracking().SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, token);
        if (existing is not null)
        {
            if (existing.ParentJobId != jobId) throw new DailyCardJobConflictException("İstek anahtarı başka bir üretim için kullanılmış.");
            await transaction.CommitAsync(token);
            return await GetJobAsync(existing.JobId, token);
        }
        if (IsActive(parent.Status) || parent.Status == "succeeded")
            throw new DailyCardJobConflictException("Yalnız tamamlanamamış ve durmuş işler yeniden denenebilir.");
        if (await UsesPreviousDailyProfileAsync(jobId, token))
            throw new DailyCardJobConflictException("Bu iş önceki hesaplama sürümüne bağlı. Mevcut sonuçlar korunur; yeni sürüm için yeni üretim başlatın.");
        await EnsureIdleAsync(token);
        var job = new DailyCardJobRecord { SeasonEndYear = parent.SeasonEndYear, FromDate = parent.FromDate, ToDate = parent.ToDate,
            ReferencePublicationId = parent.ReferencePublicationId, IdempotencyKey = request.IdempotencyKey,
            ParentJobId = parent.JobId, CreatedAt = clock.GetUtcNow() };
        db.DailyCardJobs.Add(job);
        await db.SaveChangesAsync(token);
        var days = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == jobId).ToArrayAsync(token);
        foreach (var day in days)
            db.DailyCardJobDays.Add(new() { JobId = job.JobId, AsOfDateExclusive = day.AsOfDateExclusive,
                Status = day.Status == "succeeded" ? "succeeded" : "queued", SnapshotId = day.SnapshotId,
                RunId = day.RunId, PublicationId = day.Status == "succeeded" ? day.PublicationId : null,
                ExpectedHeadPublicationId = day.ExpectedHeadPublicationId, GameCount = day.GameCount,
                PlayerCount = day.PlayerCount, ExcludedGameCount = day.ExcludedGameCount });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        db.ChangeTracker.Clear();
        return await GetJobAsync(job.JobId, token);
    }

    public async Task<DailyCardJobInfo> CancelAsync(long jobId, CancellationToken token = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var job = await db.DailyCardJobs.AsNoTracking().SingleOrDefaultAsync(j => j.JobId == jobId, token)
            ?? throw new KeyNotFoundException("Daily card job was not found.");
        if (job.Status == "cancel_requested") return await GetJobAsync(jobId, token);
        if (job.Status is not ("queued" or "running")) throw new DailyCardJobConflictException("Bu iş artık iptal edilemez.");
        var now = clock.GetUtcNow();
        await db.DailyCardJobs.Where(j => j.JobId == jobId && (j.Status == "queued" || j.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, j => j.Status == "queued" ? "cancelled" : "cancel_requested")
                .SetProperty(j => j.CompletedAt, j => j.Status == "queued" ? now : (DateTimeOffset?)null), token);
        if (job.Status == "queued")
            await db.DailyCardJobDays.Where(d => d.JobId == jobId && d.Status == "queued")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, "cancelled"), token);
        await transaction.CommitAsync(token);
        return await GetJobAsync(jobId, token);
    }

    private async Task<bool> UsesPreviousDailyProfileAsync(long jobId, CancellationToken token)
    {
        var prefix = $"daily-job:{jobId}:";
        if (await (from run in db.CardGenerationRuns.AsNoTracking()
                   join profile in db.CardProfiles.AsNoTracking() on run.ProfileId equals profile.ProfileId
                   where run.Kind == "daily" && profile.Version != CardCalculationProfile.DailyVersion
                       && (run.IdempotencyKey.StartsWith(prefix)
                           || db.DailyCardJobDays.Any(day => day.JobId == jobId && day.RunId == run.RunId))
                   select run.RunId).AnyAsync(token)) return true;
        return await (from day in db.DailyCardJobDays.AsNoTracking()
                      join publication in db.CardPublications.AsNoTracking() on day.PublicationId equals publication.PublicationId
                      join profile in db.CardProfiles.AsNoTracking() on publication.ProfileId equals profile.ProfileId
                      where day.JobId == jobId && profile.Version != CardCalculationProfile.DailyVersion
                      select publication.PublicationId).AnyAsync(token);
    }

    private Task AdmissionLockAsync(CancellationToken token) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);

    private async Task EnsureIdleAsync(CancellationToken token)
    {
        if (await db.DailyCardJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "running" || j.Status == "cancel_requested", token)
            || await db.AnnualCardJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "capturing"
                || j.Status == "running" || j.Status == "cancel_requested", token)
            || await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "capturing"
                || j.Status == "running" || j.Status == "cancel_requested", token))
            throw new DailyCardJobConflictException("Bir oyuncu kartı üretimi zaten sırada veya çalışıyor. Önce o işi tamamlayın ya da iptal edin.");
    }

    private static void ValidateKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 160) throw new ArgumentException("A request key of at most 160 characters is required.");
    }
}
