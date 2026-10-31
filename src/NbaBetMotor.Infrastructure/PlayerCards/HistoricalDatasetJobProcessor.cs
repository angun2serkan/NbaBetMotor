using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Consumes only explicit frozen requests under the host's shared leader lease.</summary>
public sealed class HistoricalDatasetJobProcessor(NbaDbContext db, IHistoricalPlayerDatasetStore datasets,
    IHistoricalCalculationInputReader inputs, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<HistoricalDatasetJobProcessor> logger) : IHistoricalDatasetJobProcessor
{
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdmissionAsync(cancellationToken);
        var ids = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.Status == "running"
            || j.Status == "capturing" || j.Status == "cancel_requested").Select(j => j.JobId).ToArrayAsync(cancellationToken);
        foreach (var id in ids)
        {
            var job = await LockJobAsync(id, cancellationToken);
            if (job is null || job.Status is not ("running" or "capturing" or "cancel_requested")) continue;
            await StopCoreAsync(job, "interrupted", cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<long?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        EnsureOwnTransaction();
        HistoricalDatasetJobRecord? job;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await AdmissionAsync(cancellationToken);
            job = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.Status == "queued")
                .OrderBy(j => j.JobId).FirstOrDefaultAsync(cancellationToken);
            if (job is null) return null;
            if (await db.HistoricalDatasetJobs.Where(j => j.JobId == job.JobId && j.Status == "queued")
                .ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, "running")
                    .SetProperty(j => j.StartedAt, clock.GetUtcNow()), cancellationToken) != 1)
                throw new InvalidOperationException("Historical request claim changed concurrently.");
            await transaction.CommitAsync(cancellationToken);
        }
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var monitor = MonitorAsync(job.JobId, execution);
        try
        {
            var dataset = await datasets.GetAsync(job.DatasetId ?? throw new InvalidOperationException("Historical dataset is missing."), execution.Token);
            ValidateEnvelope(job, dataset);
            var remaining = dataset.Days.Where(d => d.Status != "ready").OrderBy(d => d.AsOfDateExclusive).ToArray();
            if (remaining.Length > 0)
            {
                var input = await inputs.LoadAsync(dataset.SourceId, dataset.ReferencePublicationId, execution.Token);
                var timeline = new HistoricalPlayerDayTimeline(input);
                foreach (var day in remaining)
                {
                    execution.Token.ThrowIfCancellationRequested();
                    var calculated = timeline.AdvanceTo(day.AsOfDateExclusive);
                    execution.Token.ThrowIfCancellationRequested();
                    await datasets.WriteJobDayAsync(job.JobId, calculated, execution.Token);
                }
            }
            await EndAsync(job.JobId, "interrupted");
        }
        catch (OperationCanceledException) { await EndAsync(job.JobId, "interrupted"); }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Historical preparation stopped. JobId={JobId}; ErrorType={ErrorType}.", job.JobId, exception.GetType().Name);
            await EndAsync(job.JobId, exception is ArgumentException ? "failed" : "interrupted");
        }
        finally { execution.Cancel(); await monitor; }
        return job.JobId;
    }

    private async Task EndAsync(long jobId, string fallback)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        await AdmissionAsync(timeout.Token);
        var job = await LockJobAsync(jobId, timeout.Token);
        // Recovery/cancel can revoke this parent. A late producer must never touch a retry child.
        if (job is null || job.Status is not ("running" or "capturing" or "cancel_requested")) return;
        await StopCoreAsync(job, fallback, timeout.Token);
        await transaction.CommitAsync(timeout.Token);
    }

    private async Task StopCoreAsync(HistoricalDatasetJobRecord job, string fallback, CancellationToken token)
    {
        if (!job.DatasetId.HasValue) throw new InvalidOperationException("Historical dataset is missing.");
        var dataset = await datasets.GetInCurrentTransactionAsync(job.DatasetId.Value, token);
        ValidateEnvelope(job, dataset);
        DateOnly? checkpoint = null;
        foreach (var day in dataset.Days.OrderBy(d => d.AsOfDateExclusive))
        {
            if (day.Status != "ready") break;
            checkpoint = day.AsOfDateExclusive;
        }
        var complete = dataset.Days.Count > 0 && dataset.Days.All(d => d.Status == "ready");
        var status = complete ? "prepared" : job.Status == "cancel_requested" ? "cancelled" : fallback;
        var code = complete ? null : status == "cancelled" ? "job_cancelled" : "historical_" + status;
        await db.HistoricalDatasetJobs.Where(j => j.JobId == job.JobId && (j.Status == "running"
            || j.Status == "capturing" || j.Status == "cancel_requested")).ExecuteUpdateAsync(set => set
                .SetProperty(j => j.Status, status).SetProperty(j => j.CompletedAt, clock.GetUtcNow())
                .SetProperty(j => j.LastCompletedDate, checkpoint).SetProperty(j => j.ErrorCode, code)
                .SetProperty(j => j.Message, complete ? null : status == "cancelled" ? "Kullanıcı işlemi durdurdu."
                    : "Hazırlama kesildi; tamamlanan günler korunur. Yeniden deneyebilirsiniz."), token);
    }

    private async Task MonitorAsync(long jobId, CancellationTokenSource execution)
    {
        try
        {
            while (!execution.IsCancellationRequested)
            {
                await Task.Delay(250, execution.Token);
                using var scope = scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                var status = await context.HistoricalDatasetJobs.AsNoTracking().Where(j => j.JobId == jobId)
                    .Select(j => j.Status).SingleOrDefaultAsync(execution.Token);
                if (status != "running") execution.Cancel();
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Historical cancellation monitor stopped. ErrorType={ErrorType}.", exception.GetType().Name);
            execution.Cancel();
        }
    }

    private static void ValidateEnvelope(HistoricalDatasetJobRecord job, HistoricalDatasetInfo dataset)
    {
        if (job.DatasetId != dataset.DatasetId || job.SourceId != dataset.SourceId || job.ProfileId != dataset.ProfileId
            || job.ReferencePublicationId != dataset.ReferencePublicationId || job.SeasonEndYear != dataset.SeasonEndYear
            || job.FromDate != dataset.FromDate || job.ToDate != dataset.ToDate || dataset.Status != "building")
            throw new InvalidOperationException("Historical job dependencies no longer match its building dataset.");
    }

    private Task AdmissionAsync(CancellationToken token) => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);
    private Task<HistoricalDatasetJobRecord?> LockJobAsync(long id, CancellationToken token) =>
        db.HistoricalDatasetJobs.FromSqlInterpolated($"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Historical processors own their transactions.");
    }
}
