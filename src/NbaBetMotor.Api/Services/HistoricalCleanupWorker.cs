using System.Data;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using NbaBetMotor.Application.PlayerCards.Historical;
using Npgsql;

namespace NbaBetMotor.Api.Services;

/// <summary>Independent, bounded cleanup batches. Only explicitly accepted jobs can be claimed.</summary>
public sealed class HistoricalCleanupWorker(IServiceScopeFactory scopes, NpgsqlDataSource source,
    IOptions<HistoricalCleanupWorkerOptions> configured, ILogger<HistoricalCleanupWorker> logger) : BackgroundService
{
    private readonly string _owner = "cleanup-" + Guid.NewGuid().ToString("N");
    private readonly int _batchSize = Math.Clamp(configured.Value.BatchSize, 1, 10000);
    private readonly int _leaseSeconds = Math.Clamp(configured.Value.LeaseSeconds, 45, 300);
    private readonly int _batchDelay = Math.Clamp(configured.Value.BatchDelayMilliseconds, 0, 10000);
    private readonly int _idleDelay = Math.Clamp(configured.Value.IdleDelayMilliseconds, 100, 10000);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // A distinct leader prevents cleanup concurrency across API instances without blocking production.
                await using var leader = await source.OpenConnectionAsync(stoppingToken);
                await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682, 3)", leader);
                if (await claim.ExecuteScalarAsync(stoppingToken) is not true)
                {
                    await Task.Delay(_idleDelay, stoppingToken);
                    continue;
                }
                using var ownership = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var monitor = MonitorAsync(leader, ownership);
                try
                {
                    while (!ownership.IsCancellationRequested)
                    {
                        HistoricalCleanupJob? job;
                        using (var scope = scopes.CreateScope())
                            job = await scope.ServiceProvider.GetRequiredService<IHistoricalCleanupProcessor>()
                                .ClaimAsync(_owner, _leaseSeconds, ownership.Token);
                        if (job is null) await Task.Delay(_idleDelay, ownership.Token);
                        else await ProcessAsync(job, ownership.Token);
                    }
                }
                finally
                {
                    ownership.Cancel();
                    await monitor;
                    if (leader.State == ConnectionState.Open)
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682, 3)", leader);
                        await release.ExecuteScalarAsync(timeout.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
            {
                logger.LogWarning("Historical cleanup worker unavailable. ErrorType={ErrorType}.", exception.GetType().Name);
                try { await Task.Delay(3000, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private async Task ProcessAsync(HistoricalCleanupJob job, CancellationToken token)
    {
        logger.LogInformation("Historical cleanup claimed. CleanupId={CleanupId}; Epoch={Epoch}; Phase={Phase}; Attempt={Attempt}.",
            job.CleanupId, job.LeaseEpoch, job.Phase, job.AttemptCount);
        var failures = 0;
        while (job.Status is "running" or "pause_requested")
        {
            token.ThrowIfCancellationRequested();
            var watch = Stopwatch.StartNew();
            var before = Total(job.DeletedCounts);
            try
            {
                using var scope = scopes.CreateScope();
                job = await scope.ServiceProvider.GetRequiredService<IHistoricalCleanupProcessor>()
                    .ProcessBatchAsync(job.CleanupId, _owner, job.LeaseEpoch, _batchSize, _leaseSeconds, token);
                failures = 0;
                logger.LogInformation("Historical cleanup batch committed. CleanupId={CleanupId}; Epoch={Epoch}; Phase={Phase}; Status={Status}; Rows={Rows}; TotalDeleted={Total}; ElapsedMs={ElapsedMs}; Checkpoint={Checkpoint}.",
                    job.CleanupId, job.LeaseEpoch, job.Phase, job.Status, Total(job.DeletedCounts) - before,
                    Total(job.DeletedCounts), watch.ElapsedMilliseconds, job.Checkpoint);
                if (job.Status is "running" or "pause_requested") await Task.Delay(_batchDelay, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
            {
                if (Transient(exception) && ++failures <= 3)
                {
                    logger.LogWarning("Historical cleanup batch will retry. CleanupId={CleanupId}; Phase={Phase}; Attempt={Attempt}; ErrorType={ErrorType}.",
                        job.CleanupId, job.Phase, failures, exception.GetType().Name);
                    await Task.Delay(500 * failures, token);
                    continue;
                }
                // A separate short call records an error only while this epoch still owns the job.
                // On shutdown/lease loss the durable checkpoint remains available to the next owner.
                logger.LogWarning("Historical cleanup batch stopped. CleanupId={CleanupId}; Phase={Phase}; ErrorType={ErrorType}.",
                    job.CleanupId, job.Phase, exception.GetType().Name);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                using var scope = scopes.CreateScope();
                try
                {
                    await scope.ServiceProvider.GetRequiredService<IHistoricalCleanupProcessor>().FailAsync(job.CleanupId, _owner,
                        job.LeaseEpoch, exception is HistoricalCleanupConflictException ? "ownership_or_scope_changed" : "batch_failed",
                        "Temizleme partisi tamamlanamadı. Kaydedilen ilerleme korundu; güncel durumu kontrol ederek devam edebilirsiniz.", timeout.Token);
                }
                catch (HistoricalCleanupConflictException)
                {
                    logger.LogInformation("Historical cleanup ownership ended before error recording. CleanupId={CleanupId}; Epoch={Epoch}.",
                        job.CleanupId, job.LeaseEpoch);
                }
                return;
            }
        }
    }

    private async Task MonitorAsync(NpgsqlConnection connection, CancellationTokenSource ownership)
    {
        try
        {
            while (!ownership.IsCancellationRequested)
            {
                await Task.Delay(1000, ownership.Token);
                await using var command = new NpgsqlCommand("SELECT 1", connection) { CommandTimeout = 3 };
                await command.ExecuteScalarAsync(ownership.Token);
            }
        }
        catch (OperationCanceledException) when (ownership.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Historical cleanup leader connection lost. ErrorType={ErrorType}.", exception.GetType().Name);
            ownership.Cancel();
        }
    }

    private static long Total(HistoricalCleanupCounts counts) => (long)counts.Jobs + counts.Datasets + counts.Days
        + counts.PlayerDays + counts.Windows + counts.Halves;
    private static bool Transient(Exception exception) => exception is TimeoutException
        || exception is NpgsqlException { IsTransient: true }
        || exception is PostgresException { SqlState: "55P03" or "57014" };
}
