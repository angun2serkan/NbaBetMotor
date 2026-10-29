using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class AnnualCardManagementService
{
    public async Task RecoverAsync(CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionLockAsync(token);
        var ids = await db.AnnualCardJobs.AsNoTracking().Where(job => job.Status == "capturing"
                || job.Status == "running" || job.Status == "cancel_requested")
            .Select(job => job.JobId).ToArrayAsync(token);
        foreach (var id in ids)
        {
            var owner = await LockJobAsync(id, token);
            if (owner is null || owner.Status is not ("capturing" or "running" or "cancel_requested")) continue;
            var status = owner.Status == "cancel_requested" ? "cancelled" : "interrupted";
            await StopOpenRunAsync(id, status, token);
            await db.AnnualCardJobs.Where(job => job.JobId == id).ExecuteUpdateAsync(set => set
                .SetProperty(job => job.Status, status).SetProperty(job => job.CompletedAt, clock.GetUtcNow())
                .SetProperty(job => job.ErrorCode, status == "cancelled" ? "job_cancelled" : "worker_interrupted")
                .SetProperty(job => job.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu."
                    : "İşlem sunucu durduğu için kesildi. Yeniden deneyebilirsiniz."), token);
        }
        await transaction.CommitAsync(token);
    }

    public async Task<long?> ProcessNextAsync(CancellationToken token)
    {
        AnnualCardJobRecord? job;
        await using (var transaction = await db.Database.BeginTransactionAsync(token))
        {
            await AdmissionLockAsync(token);
            job = await db.AnnualCardJobs.AsNoTracking().Where(row => row.Status == "queued")
                .OrderBy(row => row.JobId).FirstOrDefaultAsync(token);
            if (job is null) return null;
            await db.AnnualCardJobs.Where(row => row.JobId == job.JobId && row.Status == "queued")
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "capturing")
                    .SetProperty(row => row.StartedAt, clock.GetUtcNow()), token);
            await transaction.CommitAsync(token);
        }
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(token);
        var userCancelled = false;
        var monitor = MonitorCancellationAsync(job.JobId, execution, () => userCancelled = true);
        try
        {
            await ProcessJobAsync(job, execution.Token);
        }
        catch (OperationCanceledException)
        {
            await EndStoppedJobAsync(job.JobId, userCancelled ? "cancelled" : "interrupted");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogError("Annual card execution stopped. JobId={JobId}; ErrorType={ErrorType}.", job.JobId, exception.GetType().Name);
            await EndStoppedJobAsync(job.JobId, "interrupted");
        }
        finally
        {
            execution.Cancel();
            await monitor;
        }
        return job.JobId;
    }

    private async Task ProcessJobAsync(AnnualCardJobRecord job, CancellationToken token)
    {
        try
        {
            if (!job.SnapshotId.HasValue)
            {
                var report = await manifests.BuildAsync(job.SeasonEndYear, token);
                StoredCardSnapshot snapshot;
                try { snapshot = await store.CaptureAsync(report.Request, token); }
                catch (ArgumentException)
                {
                    throw new SeasonCardSourceNotReadyException("annual_source_changed",
                        "Canonical scope changed between annual source verification and capture.");
                }
                job.SnapshotId = snapshot.SnapshotId;
                job.GameCount = snapshot.Capture.GameIds.Count;
                job.PlayerCount = snapshot.Capture.PlayerIds.Count;
                job.ExcludedGameCount = snapshot.Capture.ExcludedGames?.Count ?? 0;
                job.ReadinessStatus = Readiness(snapshot.Capture);
                if (!await MutateJobAsync(job.JobId, () => db.AnnualCardJobs.Where(row => row.JobId == job.JobId)
                    .ExecuteUpdateAsync(set => set.SetProperty(row => row.SnapshotId, job.SnapshotId)
                        .SetProperty(row => row.GameCount, job.GameCount).SetProperty(row => row.PlayerCount, job.PlayerCount)
                        .SetProperty(row => row.ExcludedGameCount, job.ExcludedGameCount)
                        .SetProperty(row => row.ReadinessStatus, job.ReadinessStatus), token), token)) return;
            }
            if (job.ReadinessStatus != "ready")
            {
                await FinishFailedAsync(job.JobId, job.ReadinessStatus, job.ReadinessStatus,
                    job.ReadinessStatus == "blocked_quality" ? "Kaynak kalite koşulları sağlanmadığı için yayın yapılmadı."
                        : "Kaynak kapsamı ve kapanış kabulü tamamlanmadığı için yayın yapılmadı.", token);
                return;
            }
            if (!await MutateJobAsync(job.JobId, () => db.AnnualCardJobs.Where(row => row.JobId == job.JobId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "running"), token), token)) return;
            long? parentRunId = null;
            if (job.RunId.HasValue)
            {
                var prior = await store.GetRunAsync(job.RunId.Value, token);
                if (prior.Status is "queued" or "capturing" or "running")
                {
                    if (!await MutateJobAsync(job.JobId, async () =>
                    {
                        await StopRunAsync(prior.RunId, "interrupted", token);
                        return 1;
                    }, token)) return;
                    parentRunId = prior.RunId;
                }
                else if (prior.Status is "failed" or "partial" or "interrupted" or "cancelled") parentRunId = prior.RunId;
            }
            var key = string.Create(CultureInfo.InvariantCulture, $"annual-job:{job.JobId}");
            var result = await generation.GenerateAsync(new(job.SnapshotId.Value, key, parentRunId, Publish: true,
                ExpectedHeadPublicationId: job.ExpectedHeadPublicationId, OwningAnnualJobId: job.JobId), token);
            var status = result.PublicationStatus == "published" ? "succeeded" : result.Run.Status == "partial" ? "partial" : "failed";
            var code = result.PublicationErrorCode ?? result.Run.Items.FirstOrDefault(item => item.Status == "failed")?.ErrorCode
                ?? (status == "succeeded" ? null : result.PublicationStatus);
            await MutateJobAsync(job.JobId, () => db.AnnualCardJobs.Where(row => row.JobId == job.JobId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, status)
                    .SetProperty(row => row.ReadinessStatus, result.Run.ReadinessStatus)
                    .SetProperty(row => row.RunId, result.Run.RunId).SetProperty(row => row.PublicationId, result.PublicationId)
                    .SetProperty(row => row.CompletedAt, clock.GetUtcNow()).SetProperty(row => row.ErrorCode, code)
                    .SetProperty(row => row.Message, ErrorMessage(code)), token), token);
        }
        catch (SeasonCardSourceNotReadyException exception)
        {
            await FinishFailedAsync(job.JobId, "waiting_source", exception.Code, SourceMessage(exception.Code), token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Annual card job failed. JobId={JobId}; ErrorType={ErrorType}.", job.JobId, exception.GetType().Name);
            await MutateJobAsync(job.JobId, async () =>
            {
                await StopOpenRunAsync(job.JobId, "interrupted", token);
                return await db.AnnualCardJobs.Where(row => row.JobId == job.JobId).ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.Status, "failed").SetProperty(row => row.CompletedAt, clock.GetUtcNow())
                    .SetProperty(row => row.ErrorCode, "annual_execution_failed")
                    .SetProperty(row => row.Message, "Sezon kartı üretimi tamamlanamadı. Başarılı hesaplar korunur; yeniden deneyebilirsiniz."), token);
            }, token);
        }
    }

    private Task<bool> FinishFailedAsync(long jobId, string readiness, string code, string message, CancellationToken token) =>
        MutateJobAsync(jobId, () => db.AnnualCardJobs.Where(row => row.JobId == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(row => row.Status, "failed").SetProperty(row => row.ReadinessStatus, readiness)
            .SetProperty(row => row.ErrorCode, code).SetProperty(row => row.Message, message)
            .SetProperty(row => row.CompletedAt, clock.GetUtcNow()), token), token);

    private async Task<bool> MutateJobAsync(long jobId, Func<Task<int>> mutation, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var owner = await LockJobAsync(jobId, token);
        if (owner?.Status == "succeeded")
        {
            // Manifest/head and this success commit together. Late callbacks cannot undo them.
            await transaction.CommitAsync(token);
            return false;
        }
        if (owner is null || owner.Status is not ("capturing" or "running"))
            throw new OperationCanceledException("The annual job's execution permission has been revoked.", token);
        if (await mutation() != 1) throw new OperationCanceledException("The annual job changed before its update.", token);
        await transaction.CommitAsync(token);
        return true;
    }

    private Task<AnnualCardJobRecord?> LockJobAsync(long jobId, CancellationToken token) =>
        db.AnnualCardJobs.FromSqlInterpolated($"SELECT * FROM ml.annual_card_jobs WHERE job_id = {jobId} FOR UPDATE")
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
                var status = await context.AnnualCardJobs.AsNoTracking().Where(job => job.JobId == jobId)
                    .Select(job => job.Status).SingleOrDefaultAsync(execution.Token);
                if (status is not ("capturing" or "running"))
                {
                    if (status == "cancel_requested") userCancelled();
                    execution.Cancel();
                }
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Annual card cancellation monitor stopped. ErrorType={ErrorType}.", exception.GetType().Name);
            execution.Cancel();
        }
    }

    private async Task EndStoppedJobAsync(long jobId, string fallback)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        var owner = await LockJobAsync(jobId, timeout.Token);
        if (owner is null || owner.Status is not ("capturing" or "running" or "cancel_requested")) return;
        var status = owner.Status == "cancel_requested" ? "cancelled" : fallback;
        await StopOpenRunAsync(jobId, status, timeout.Token);
        await db.AnnualCardJobs.Where(job => job.JobId == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.Status, status).SetProperty(job => job.CompletedAt, clock.GetUtcNow())
            .SetProperty(job => job.ErrorCode, "job_" + status)
            .SetProperty(job => job.Message, status == "cancelled" ? "Kullanıcı işlemi durdurdu."
                : "Sunucu işlemi kesildi; yeniden deneyebilirsiniz."), timeout.Token);
        await transaction.CommitAsync(timeout.Token);
    }

    private async Task StopOpenRunAsync(long jobId, string status, CancellationToken token)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"annual-job:{jobId}");
        var run = await db.CardGenerationRuns.AsNoTracking().SingleOrDefaultAsync(row => row.IdempotencyKey == key, token);
        if (run is null) return;
        await StopRunAsync(run.RunId, status, token);
        await db.AnnualCardJobs.Where(job => job.JobId == jobId).ExecuteUpdateAsync(set => set.SetProperty(job => job.RunId, run.RunId), token);
    }

    private Task StopRunAsync(long runId, string status, CancellationToken token) =>
        db.CardGenerationRuns.Where(run => run.RunId == runId && (run.Status == "queued" || run.Status == "capturing" || run.Status == "running"))
            .ExecuteUpdateAsync(set => set.SetProperty(run => run.Status, status).SetProperty(run => run.UpdatedAt, clock.GetUtcNow()), token);

    private static string? ErrorMessage(string? code) => code switch
    {
        null => null,
        "annual_publication_head_conflict" => "Bu sezonun yayını işlem başladıktan sonra değişti. Güncel yayını inceleyip yeni bir üretim isteği oluşturun.",
        "annual_calculation_failed" => "Bazı oyuncuların hesabı tamamlanamadı. Başarılı hesaplar korunur; yeniden deneyebilirsiniz.",
        "waiting_source" => "Sezon kapsamı veya kapanış kanıtı eksik; yayın yapılmadı.",
        "blocked_quality" => "Kaynak kalite koşulları sağlanmadı; yayın yapılmadı.",
        _ => "Sezon kartı hesabı veya yayını tamamlanamadı. Başarılı sonuçlar korunur; yeniden deneyebilirsiniz."
    };
}
