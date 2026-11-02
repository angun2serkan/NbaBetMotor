using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class DailyCardManagementService
{
    public async Task RecoverAsync(CancellationToken token)
    {
        // The host calls this only after acquiring the dedicated worker session lock.
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var jobs = await db.DailyCardJobs.AsNoTracking().Where(j => j.Status == "running" || j.Status == "cancel_requested")
            .Select(j => j.JobId).ToArrayAsync(token);
        foreach (var jobId in jobs)
        {
            // Publication, mutable day writes and revocation all lock the job before any day/run row.
            var owner = await LockJobAsync(jobId, token);
            if (owner is null || owner.Status is not ("running" or "cancel_requested")) continue;
            var status = owner.Status == "cancel_requested" ? "cancelled" : "interrupted";
            await StopOpenRunsAsync(jobId, status, token);
            status = await NormalizeStoppedStatusAsync(jobId, status, token);
            await db.DailyCardJobDays.Where(d => d.JobId == jobId
                    && (d.Status == "queued" || d.Status == "capturing" || d.Status == "running"))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status)
                    .SetProperty(d => d.ErrorCode, status == "cancelled" ? "job_cancelled" : "worker_interrupted")
                    .SetProperty(d => d.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu."
                        : "İşlem sunucu durduğu için kesildi. Yeniden deneyebilirsiniz."), token);
            await db.DailyCardJobs.Where(j => j.JobId == jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, status)
                .SetProperty(j => j.CompletedAt, clock.GetUtcNow()), token);
        }
        await transaction.CommitAsync(token);
    }

    public async Task<long?> ProcessNextAsync(CancellationToken token)
    {
        DailyCardJobRecord? job;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            await AdmissionLockAsync(token);
            job = await db.DailyCardJobs.AsNoTracking().Where(j => j.Status == "queued").OrderBy(j => j.JobId).FirstOrDefaultAsync(token);
            if (job is null) return null;
            await db.DailyCardJobs.Where(j => j.JobId == job.JobId && j.Status == "queued")
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, "running").SetProperty(j => j.StartedAt, clock.GetUtcNow()), token);
            await transaction.CommitAsync(token);
        }
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(token);
        var userCancelled = false;
        var monitor = MonitorCancellationAsync(job.JobId, execution, () => userCancelled = true);
        try
        {
            var days = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == job.JobId).OrderBy(d => d.AsOfDateExclusive).ToArrayAsync(execution.Token);
            var previousProfile = await UsesPreviousDailyProfileAsync(job.JobId, execution.Token);
            foreach (var day in days.Where(d => d.Status != "succeeded"))
            {
                execution.Token.ThrowIfCancellationRequested();
                if (previousProfile)
                    await SetDayStatusAsync(day, "failed", "daily_profile_changed",
                        "Bu iş önceki hesaplama sürümüne bağlı. Başarılı günler korunur; güncel sürümle yeni üretim başlatın.", execution.Token);
                else
                    await ProcessDayAsync(job, day, execution.Token);
            }
            execution.Token.ThrowIfCancellationRequested();
            var statuses = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == job.JobId).Select(d => d.Status).ToArrayAsync(execution.Token);
            var status = statuses.All(s => s == "succeeded") ? "succeeded" : statuses.Any(s => s == "succeeded") ? "partial" : "failed";
            var changed = await db.DailyCardJobs.Where(j => j.JobId == job.JobId && j.Status == "running")
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, status).SetProperty(j => j.CompletedAt, clock.GetUtcNow()), execution.Token);
            if (changed == 0) throw new OperationCanceledException(execution.Token);
        }
        catch (OperationCanceledException)
        {
            var status = userCancelled || await IsCancellationRequestedAsync(job.JobId) ? "cancelled" : "interrupted";
            await EndStoppedJobAsync(job.JobId, status);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogError("Daily card job stopped. JobId={JobId}; ErrorType={ErrorType}.", job.JobId, exception.GetType().Name);
            await EndStoppedJobAsync(job.JobId, "interrupted");
        }
        finally
        {
            execution.Cancel();
            await monitor;
        }
        return job.JobId;
    }

    private async Task ProcessDayAsync(DailyCardJobRecord job, DailyCardJobDayRecord day, CancellationToken token)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"daily-job:{job.JobId}:{day.AsOfDateExclusive:yyyy-MM-dd}");
        try
        {
            if (!await SetDayStatusAsync(day, "capturing", null, null, token)) return;
            if (!day.SnapshotId.HasValue)
            {
                var report = await manifests.BuildAsync(job.SeasonEndYear, day.AsOfDateExclusive, job.ReferencePublicationId, token);
                var snapshot = await store.CaptureAsync(report.Request, token);
                day.SnapshotId = snapshot.SnapshotId;
                day.GameCount = snapshot.Capture.GameIds.Count;
                day.PlayerCount = snapshot.Capture.PlayerIds.Count;
                day.ExcludedGameCount = snapshot.Capture.ExcludedGames?.Count ?? 0;
                if (!await MutateDayAsync(day, () => db.DailyCardJobDays.Where(d => d.JobId == job.JobId
                        && d.AsOfDateExclusive == day.AsOfDateExclusive && d.Status != "succeeded")
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.SnapshotId, day.SnapshotId).SetProperty(d => d.GameCount, day.GameCount)
                        .SetProperty(d => d.PlayerCount, day.PlayerCount).SetProperty(d => d.ExcludedGameCount, day.ExcludedGameCount), token), token)) return;
            }
            if (!await SetDayStatusAsync(day, "running", null, null, token)) return;
            long? parentRun = null;
            if (day.RunId.HasValue)
            {
                var prior = await store.GetRunAsync(day.RunId.Value, token);
                if (prior.Status is "queued" or "capturing" or "running")
                {
                    if (!await MutateDayAsync(day, async () =>
                    {
                        await StopRunAsync(prior.RunId, "interrupted", token);
                        return 1;
                    }, token)) return;
                    parentRun = prior.RunId;
                }
                else if (prior.Status is "failed" or "partial" or "interrupted" or "cancelled") parentRun = prior.RunId;
            }
            var result = await generation.GenerateAsync(new(day.SnapshotId.Value, key, job.ReferencePublicationId,
                parentRun, ExpectedHeadPublicationId: day.ExpectedHeadPublicationId, OwningDailyJobId: job.JobId), token);
            day.RunId = result.Run.RunId;
            day.PublicationId = result.PublicationId;
            if (!await MutateDayAsync(day, () => db.DailyCardJobDays.Where(d => d.JobId == job.JobId
                    && d.AsOfDateExclusive == day.AsOfDateExclusive && d.Status != "succeeded")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.RunId, day.RunId)
                    .SetProperty(d => d.PublicationId, day.PublicationId), token), token)) return;
            var status = result.PublicationStatus == "published" ? "succeeded"
                : result.PublicationStatus is "waiting_source" or "blocked_quality" ? result.PublicationStatus
                : result.Run.Status == "partial" ? "partial" : "failed";
            var error = result.PublicationErrorCode ?? result.Run.Items.FirstOrDefault(i => i.Status == "failed")?.ErrorCode
                ?? (status == "succeeded" ? null : result.PublicationStatus);
            await SetDayStatusAsync(day, status, error,
                error == "daily_same_date_roster_ambiguous" ? result.CalculationErrorMessage ?? ErrorMessage(error) : ErrorMessage(error), token);
        }
        catch (OperationCanceledException) { throw; }
        catch (DailyCardSourceNotReadyException exception)
        {
            await SetDayStatusAsync(day, "waiting_source", exception.Code, SourceMessage(exception.Code), token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Daily card day failed. JobId={JobId}; Cutoff={Cutoff}; ErrorType={ErrorType}.",
                job.JobId, day.AsOfDateExclusive, exception.GetType().Name);
            var run = await db.CardGenerationRuns.AsNoTracking().SingleOrDefaultAsync(r => r.IdempotencyKey == key, token);
            if (run is not null)
            {
                day.RunId = run.RunId;
                if (!await MutateDayAsync(day, async () =>
                {
                    await StopRunAsync(run.RunId, "interrupted", token);
                    return await db.DailyCardJobDays.Where(d => d.JobId == day.JobId
                            && d.AsOfDateExclusive == day.AsOfDateExclusive && d.Status != "succeeded")
                        .ExecuteUpdateAsync(s => s.SetProperty(d => d.RunId, run.RunId), token);
                }, token)) return;
            }
            await SetDayStatusAsync(day, "failed", "daily_execution_failed", "Günlük üretim tamamlanamadı. Yeniden deneyebilirsiniz.", token);
        }
    }

    private Task<bool> SetDayStatusAsync(DailyCardJobDayRecord day, string status, string? code, string? message,
        CancellationToken token) => MutateDayAsync(day,
        () => db.DailyCardJobDays.Where(d => d.JobId == day.JobId
                && d.AsOfDateExclusive == day.AsOfDateExclusive && d.Status != "succeeded")
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.ErrorCode, code)
                .SetProperty(d => d.Message, message), token), token);

    private async Task<bool> MutateDayAsync(DailyCardJobDayRecord day, Func<Task<int>> mutation, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await LockJobAsync(day.JobId, token);
        if (owner is null || owner.Status != "running")
            throw new OperationCanceledException("The daily job's execution permission has been revoked.", token);
        var status = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == day.JobId
                && d.AsOfDateExclusive == day.AsOfDateExclusive).Select(d => d.Status).SingleOrDefaultAsync(token);
        if (status == "succeeded")
        {
            // Publication commits its day link atomically. Late callbacks cannot downgrade that success.
            await transaction.CommitAsync(token);
            return false;
        }
        if (status is not ("queued" or "capturing" or "running"))
            throw new OperationCanceledException("The daily job day is no longer active.", token);
        if (await mutation() != 1)
            throw new OperationCanceledException("The daily job day changed before its update.", token);
        await transaction.CommitAsync(token);
        return true;
    }

    private Task<DailyCardJobRecord?> LockJobAsync(long jobId, CancellationToken token) =>
        db.DailyCardJobs.FromSqlInterpolated($"SELECT * FROM ml.daily_card_jobs WHERE job_id = {jobId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);

    private async Task MonitorCancellationAsync(long jobId, CancellationTokenSource execution, Action userCancelled)
    {
        try
        {
            while (!execution.IsCancellationRequested)
            {
                await Task.Delay(500, execution.Token);
                using var scope = scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                var status = await context.DailyCardJobs.AsNoTracking().Where(j => j.JobId == jobId)
                    .Select(j => j.Status).SingleOrDefaultAsync(execution.Token);
                if (status != "running")
                {
                    if (status == "cancel_requested") userCancelled();
                    execution.Cancel();
                }
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            // A lost database connection must stop work, rather than leave a cancellation monitor silently dead.
            logger.LogWarning("Daily card cancellation monitor stopped. ErrorType={ErrorType}.", exception.GetType().Name);
            execution.Cancel();
        }
    }

    private async Task<bool> IsCancellationRequestedAsync(long jobId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await db.DailyCardJobs.AsNoTracking().AnyAsync(j => j.JobId == jobId && j.Status == "cancel_requested", timeout.Token);
    }

    private async Task EndStoppedJobAsync(long jobId, string status)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        var owner = await LockJobAsync(jobId, timeout.Token);
        // A newer owner may already have revoked this job. Never touch its retained day/run history again.
        if (owner is null || owner.Status is not ("running" or "cancel_requested")) return;
        if (owner.Status == "cancel_requested") status = "cancelled";
        await StopOpenRunsAsync(jobId, status, timeout.Token);
        status = await NormalizeStoppedStatusAsync(jobId, status, timeout.Token);
        await db.DailyCardJobDays.Where(d => d.JobId == jobId && (d.Status == "queued" || d.Status == "capturing" || d.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, status).SetProperty(d => d.ErrorCode, "job_" + status)
                .SetProperty(d => d.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu." : "Sunucu işlemi kesildi; yeniden deneyebilirsiniz."), timeout.Token);
        await db.DailyCardJobs.Where(j => j.JobId == jobId && (j.Status == "running" || j.Status == "cancel_requested"))
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, status).SetProperty(j => j.CompletedAt, clock.GetUtcNow()), timeout.Token);
        await transaction.CommitAsync(timeout.Token);
    }

    private async Task<string> NormalizeStoppedStatusAsync(long jobId, string fallback, CancellationToken token)
    {
        var summary = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == jobId).GroupBy(_ => 1)
            .Select(days => new { Total = days.Count(), Incomplete = days.Count(day => day.Status != "succeeded") })
            .SingleOrDefaultAsync(token);
        return summary is { Total: > 0, Incomplete: 0 } ? "succeeded" : fallback;
    }

    private async Task StopOpenRunsAsync(long jobId, string status, CancellationToken token)
    {
        var prefix = $"daily-job:{jobId}:";
        var runs = await db.CardGenerationRuns.AsNoTracking().Where(r => r.IdempotencyKey.StartsWith(prefix)).ToArrayAsync(token);
        foreach (var run in runs)
        {
            await StopRunAsync(run.RunId, status, token);
            await db.DailyCardJobDays.Where(d => d.JobId == jobId && d.AsOfDateExclusive == run.AsOfDateExclusive
                    && d.Status != "succeeded")
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.RunId, run.RunId), token);
        }
    }

    private Task StopRunAsync(long runId, string status, CancellationToken token) =>
        db.CardGenerationRuns.Where(r => r.RunId == runId && (r.Status == "queued" || r.Status == "capturing" || r.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.UpdatedAt, clock.GetUtcNow()), token);

    private static string? ErrorMessage(string? code) => code switch
    {
        null => null,
        "daily_same_date_roster_ambiguous" => "Bazı oyuncuların aynı gün birden fazla kadro gözlemi var. Güvenilir sıra bilinmediği için günlük yayın yapılmadı.",
        "daily_publication_head_conflict" => "Bu günün yayını işlem başladıktan sonra değişmiş. Güncel durumu inceleyip yeni bir üretim isteği oluşturun.",
        "waiting_source" => "Kaynak kapsamı eksik; günlük yayın yapılmadı.",
        "blocked_quality" => "Kaynak kalite koşulları sağlanmadı; günlük yayın yapılmadı.",
        _ => "Bazı hesaplar veya yayın tamamlanamadı. Başarılı sonuçlar korunur; yeniden deneyebilirsiniz."
    };
}
