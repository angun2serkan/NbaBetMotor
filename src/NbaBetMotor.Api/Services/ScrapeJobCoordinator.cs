using System.Collections.Concurrent;
using System.Threading.Channels;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Api.Services;

/// <summary>
/// Hosts one scrape at a time in one API process. Accepted work survives client disconnects.
/// Live progress is cached in memory; game states and run scope are retained in PostgreSQL.
/// Multiple API replicas require a distributed queue and rate limiter before deployment.
/// </summary>
public sealed class ScrapeJobCoordinator : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ScrapeJobCoordinator> _logger;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly Channel<Job> _queue = Channel.CreateBounded<Job>(new BoundedChannelOptions(1)
    { SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<long, Job> _jobs = new();
    private Job? _active;
    private volatile bool _ready;
    private volatile bool _stopping;

    public ScrapeJobCoordinator(IServiceScopeFactory scopes, ILogger<ScrapeJobCoordinator> logger,
        TimeProvider clock)
    {
        _scopes = scopes; _logger = logger; _clock = clock;
    }

    public bool IsReady => _ready && !_stopping;

    public async Task<ScrapeAcceptedResponse> EnqueueAsync(ScrapeRequest request,
        CancellationToken cancellationToken = default)
    {
        await _startGate.WaitAsync(cancellationToken);
        try
        {
            if (!IsReady) throw new ScrapeWorkerUnavailableException();
            if (Volatile.Read(ref _active) is { } active)
                throw new ScrapeAlreadyActiveException(active.Context.RunId);
            await using var scope = _scopes.CreateAsyncScope();
            var context = await scope.ServiceProvider.GetRequiredService<IScrapeRunService>()
                .StartAsync(request, cancellationToken);
            // StartAsync already persisted the run. Everything from here uses a job token,
            // including enqueueing, so disconnecting the HTTP caller cannot orphan it.
            var job = new Job(context);
            _jobs[context.RunId] = job;
            Volatile.Write(ref _active, job);
            if (!_queue.Writer.TryWrite(job))
                throw new InvalidOperationException("The scrape worker queue is unavailable.");
            TrimHistory();
            return new ScrapeAcceptedResponse(context.RunId, ScrapeRunStatuses.Running);
        }
        finally { _startGate.Release(); }
    }

    public bool RequestCancellation(long runId)
    {
        if (Volatile.Read(ref _active) is not { } job || job.Context.RunId != runId) return false;
        lock (job.Sync)
        {
            if (job.Finalizing || job.Finished || job.CancellationRequested) return false;
            job.ExecutionState = "cancelling";
            job.CancellationRequested = true;
            job.Cancellation.Cancel();
        }
        return true;
    }

    public ScrapeRunResponse Describe(ScrapeRun persisted)
    {
        if (!_jobs.TryGetValue(persisted.RunId, out var job))
            return new(persisted.RunId, persisted.Mode, persisted.Status, persisted.ParserVersion,
                persisted.StartedAt, persisted.FinishedAt, persisted.ErrorText,
                persisted.SeasonEndYear, persisted.FromDate, persisted.ToDate, "finished", false, null,
                persisted.HistoryInferred, persisted.ParentRunId);
        lock (job.Sync)
            return new(persisted.RunId, persisted.Mode, persisted.Status, persisted.ParserVersion,
                persisted.StartedAt, persisted.FinishedAt, persisted.ErrorText,
                job.Context.SeasonEndYear, job.Context.FromDate, job.Context.ToDate,
                job.ExecutionState, ReferenceEquals(Volatile.Read(ref _active), job) && !job.Finalizing && !job.Finished && !job.CancellationRequested,
                job.Progress, persisted.HistoryInferred, persisted.ParentRunId);
    }

    public async Task<ScrapeRunResponse> DescribeAsync(ScrapeRun persisted, IScrapeRunGameRepository tracking, CancellationToken cancellationToken)
    {
        var response = Describe(persisted);
        var summary = await tracking.GetSummaryAsync(persisted.RunId, cancellationToken);
        if (summary.Total == 0) return response;
        var progress = (response.Progress ?? summary.ToProgress(persisted.Status)) with
        {
            TotalGames = summary.Total,
            ImportedGames = summary.Saved,
            SkippedGames = summary.AlreadySaved + summary.NotReady + summary.NeedsReview,
            FailedGames = summary.Failed
        };
        return response with { Progress = progress };
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Only this one API process owns running jobs. A previous process cannot resume
            // its memory queue after restart, so close those persisted runs before accepting work.
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RecoverInterruptedRunsAsync(stoppingToken);
                    _ready = true;
                    break;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
                catch (Exception exception)
                {
                    _logger.LogWarning("Scrape worker initialization is waiting for storage. ErrorType={ErrorType}.",
                        exception.GetType().Name);
                    await Task.Delay(TimeSpan.FromSeconds(5), _clock, stoppingToken);
                }
            }
            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
                await RunJobAsync(job, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            _ready = false;
            if (Volatile.Read(ref _active) is { } remaining)
            {
                remaining.Cancellation.Cancel();
                await TryFinalizeAsync(remaining, remaining.Outcome ?? CancelledOutcome(remaining));
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await _startGate.WaitAsync(CancellationToken.None);
        try
        {
            _stopping = true; _ready = false;
            Volatile.Read(ref _active)?.Cancellation.Cancel();
            _queue.Writer.TryComplete();
        }
        finally { _startGate.Release(); }
        try { await base.StopAsync(cancellationToken); }
        finally
        {
            // Shutdown can race a start request that was awaiting its database commit.
            // Inspect the active slot again after the worker has stopped, so a job queued
            // after ExecuteAsync's final cleanup still receives a persisted terminal state.
            if (Volatile.Read(ref _active) is { } remaining)
                await TryFinalizeAsync(remaining, remaining.Outcome ?? CancelledOutcome(remaining));
        }
    }

    private async Task RecoverInterruptedRunsAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var runs = scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>();
        var tracking = scope.ServiceProvider.GetRequiredService<IScrapeRunGameRepository>();
        foreach (var run in await runs.GetRunningAsync(cancellationToken))
        {
            run.Status = ScrapeRunStatuses.Failed;
            var now = _clock.GetUtcNow();
            run.FinishedAt = now >= run.StartedAt ? now : run.StartedAt;
            run.ErrorText = "Scrape interrupted by a backend restart.";
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteAsync(async ct =>
            {
                await tracking.FinishPendingAsync(run.RunId, run.ErrorText, ct);
                await runs.UpdateAsync(run, ct);
            }, cancellationToken);
            _logger.LogInformation("Interrupted scrape finalized. RunId={RunId}.", run.RunId);
        }
        await scope.ServiceProvider.GetRequiredService<IScrapeTrackingService>().BackfillHistoryAsync(cancellationToken);
    }

    private async Task RunJobAsync(Job job, CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancellation.Token);
        ScrapeRunOutcome outcome;
        lock (job.Sync)
            if (!job.CancellationRequested) job.ExecutionState = "running";
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            await using var scope = _scopes.CreateAsyncScope();
            outcome = await scope.ServiceProvider.GetRequiredService<IScrapeWorkflow>()
                .ExecuteAsync(job.Context, progress => Report(job, progress), linked.Token);
            linked.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            outcome = CancelledOutcome(job);
        }
        catch (Exception exception)
        {
            lock (job.Sync)
                outcome = new(job.Progress.ImportedGames, job.Progress.SkippedGames,
                    Math.Max(1, job.Progress.FailedGames), exception is InvalidDataException
                        ? exception.Message : $"Scrape failed ({exception.GetType().Name}).");
            _logger.LogError("Scrape workflow failed. RunId={RunId}; ErrorType={ErrorType}.",
                job.Context.RunId, exception.GetType().Name);
        }
        lock (job.Sync)
        {
            if (job.CancellationRequested || stoppingToken.IsCancellationRequested)
                outcome = CancelledOutcome(job);
            job.Finalizing = true; job.Outcome = outcome;
            job.ExecutionState = "finalizing";
            job.Progress = job.Progress with
            {
                Stage = "finalizing",
                ImportedGames = outcome.ImportedGames,
                SkippedGames = outcome.SkippedGames,
                FailedGames = outcome.FailedGames,
                CurrentGameId = null,
                Message = outcome.ErrorText
            };
        }
        // Keep the active slot until the terminal state is durably stored. A transient
        // database failure must neither accept another job nor leave this run abandoned.
        while (!await TryFinalizeAsync(job, outcome))
        {
            lock (job.Sync) job.ExecutionState = "finalization_pending";
            if (stoppingToken.IsCancellationRequested) return;
            try { await Task.Delay(TimeSpan.FromSeconds(5), _clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    private async Task<bool> TryFinalizeAsync(Job job, ScrapeRunOutcome outcome)
    {
        try
        {
            lock (job.Sync)
            {
                job.Finalizing = true; job.Outcome = outcome;
                job.Progress = job.Progress with
                {
                    ImportedGames = outcome.ImportedGames,
                    SkippedGames = outcome.SkippedGames,
                    FailedGames = outcome.FailedGames,
                    CurrentGameId = null,
                    Message = outcome.ErrorText
                };
            }
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var scope = _scopes.CreateAsyncScope();
            var stored = await scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>()
                .GetByIdAsync(job.Context.RunId, cleanup.Token)
                ?? throw new InvalidOperationException("The scrape run was not found.");
            if (stored.Status == ScrapeRunStatuses.Running)
                await scope.ServiceProvider.GetRequiredService<IScrapeRunService>()
                    .CompleteAsync(job.Context, outcome, cleanup.Token);
            lock (job.Sync)
            {
                job.Finished = true; job.Finalizing = true; job.ExecutionState = "finished";
                job.Progress = job.Progress with { Stage = "finished", CurrentGameId = null };
            }
            Interlocked.CompareExchange(ref _active, null, job);
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogError("Scrape finalization will be retried. RunId={RunId}; ErrorType={ErrorType}.",
                job.Context.RunId, exception.GetType().Name);
            return false;
        }
    }

    private static ScrapeRunOutcome CancelledOutcome(Job job)
    {
        lock (job.Sync)
            return new(job.Progress.ImportedGames, job.Progress.SkippedGames,
                Math.Max(1, job.Progress.FailedGames), "Scrape cancelled.");
    }

    private static void Report(Job job, ScrapeProgress progress)
    {
        lock (job.Sync)
            if (!job.Finalizing && !job.Finished) job.Progress = progress;
    }

    private void TrimHistory()
    {
        if (_jobs.Count <= 200) return;
        foreach (var key in _jobs.Keys.Order().Take(_jobs.Count - 200))
            if (_jobs.TryGetValue(key, out var job) && !ReferenceEquals(job, Volatile.Read(ref _active)))
            {
                _jobs.TryRemove(key, out _);
                job.Cancellation.Dispose();
            }
    }

    private sealed class Job(ScrapeRunContext context)
    {
        public object Sync { get; } = new();
        public ScrapeRunContext Context { get; } = context;
        public CancellationTokenSource Cancellation { get; } = new();
        public ScrapeProgress Progress { get; set; } = new("queued", 0, 0, 0, 0, null, "Waiting for the worker.");
        public string ExecutionState { get; set; } = "queued";
        public bool CancellationRequested { get; set; }
        public bool Finalizing { get; set; }
        public bool Finished { get; set; }
        public ScrapeRunOutcome? Outcome { get; set; }
    }
}

public sealed class ScrapeAlreadyActiveException(long runId) : Exception("A scrape run is already active.")
{
    public long RunId { get; } = runId;
}

public sealed class ScrapeWorkerUnavailableException : Exception
{
    public ScrapeWorkerUnavailableException() : base("The scrape worker is initializing or stopping.") { }
}
