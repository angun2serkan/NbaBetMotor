using System.Collections.Concurrent;
using System.Threading.Channels;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Api.Services;

/// <summary>
/// Hosts one scrape at a time in one API process. Accepted work survives client disconnects.
/// Live progress is cached in memory; game states and run scope are retained in PostgreSQL.
/// Multiple API replicas require a distributed queue and rate limiter before deployment.
/// </summary>
public sealed class ScrapeJobCoordinator : BackgroundService, IDepthChartJobRunner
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
                throw new ScrapeAlreadyActiveException(active.RunId, active.JobType);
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

    public Task<DepthChartAcceptedResponse> StartAsync(StartDepthChartRequest request, CancellationToken cancellationToken = default) =>
        EnqueueDepthAsync(service => service.StartAsync(request, cancellationToken), cancellationToken);

    public Task<DepthChartAcceptedResponse> RetryAsync(long runId, RetryDepthChartRequest request, CancellationToken cancellationToken = default) =>
        EnqueueDepthAsync(service => service.CreateRetryAsync(runId, request, cancellationToken), cancellationToken);

    private async Task<DepthChartAcceptedResponse> EnqueueDepthAsync(Func<IDepthChartService, Task<long>> create, CancellationToken cancellationToken)
    {
        await _startGate.WaitAsync(cancellationToken);
        try
        {
            if (!IsReady) throw new ScrapeWorkerUnavailableException();
            if (Volatile.Read(ref _active) is { } active)
                throw new ScrapeAlreadyActiveException(active.RunId, active.JobType);
            await using var scope = _scopes.CreateAsyncScope();
            var runId = await create(scope.ServiceProvider.GetRequiredService<IDepthChartService>());
            var job = new Job(runId);
            _jobs[runId] = job;
            Volatile.Write(ref _active, job);
            if (!_queue.Writer.TryWrite(job)) throw new InvalidOperationException("The scrape worker queue is unavailable.");
            TrimHistory();
            return new DepthChartAcceptedResponse(runId, ScrapeRunStatuses.Running);
        }
        finally { _startGate.Release(); }
    }

    public bool CanCancel(long runId)
    {
        if (Volatile.Read(ref _active) is not { } job || job.RunId != runId) return false;
        lock (job.Sync) return !job.Finalizing && !job.Finished && !job.CancellationRequested;
    }

    public bool Cancel(long runId) => RequestCancellation(runId);

    public string GetExecutionState(long runId)
    {
        if (!_jobs.TryGetValue(runId, out var job)) return "finished";
        lock (job.Sync) return job.ExecutionState;
    }

    public ActiveScrapeRunResponse? GetActiveRun()
    {
        if (Volatile.Read(ref _active) is not { } job) return null;
        lock (job.Sync) return new ActiveScrapeRunResponse(job.RunId, job.JobType, "running", job.ExecutionState,
            !job.Finalizing && !job.Finished && !job.CancellationRequested);
    }

    public bool RequestCancellation(long runId)
    {
        if (Volatile.Read(ref _active) is not { } job || job.RunId != runId) return false;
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
                persisted.HistoryInferred, persisted.ParentRunId, persisted.Provider, persisted.SourceGameUrl);
        lock (job.Sync)
            return new(persisted.RunId, persisted.Mode, persisted.Status, persisted.ParserVersion,
                persisted.StartedAt, persisted.FinishedAt, persisted.ErrorText,
                job.Context?.SeasonEndYear, job.Context?.FromDate, job.Context?.ToDate,
                job.ExecutionState, ReferenceEquals(Volatile.Read(ref _active), job) && !job.Finalizing && !job.Finished && !job.CancellationRequested,
                job.Progress, persisted.HistoryInferred, persisted.ParentRunId, persisted.Provider, persisted.SourceGameUrl);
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
        foreach (var run in await runs.GetAllRunningAsync(cancellationToken))
        {
            if (run.JobType == ScrapeJobTypes.DepthCharts)
            {
                await scope.ServiceProvider.GetRequiredService<IDepthChartService>()
                    .CompleteAsync(run.RunId, "Scrape interrupted by a backend restart.", true, cancellationToken);
                continue;
            }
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
        if (job.JobType == ScrapeJobTypes.DepthCharts)
        {
            await RunDepthJobAsync(job, stoppingToken);
            return;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancellation.Token);
        ScrapeRunOutcome outcome;
        lock (job.Sync)
            if (!job.CancellationRequested) job.ExecutionState = "running";
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            await using var scope = _scopes.CreateAsyncScope();
            outcome = job.Context!.Provider == SourceProviders.Nba
                ? await scope.ServiceProvider.GetRequiredService<INbaScrapeWorkflow>()
                    .ExecuteAsync(job.Context, progress => Report(job, progress), linked.Token)
                : await scope.ServiceProvider.GetRequiredService<IScrapeWorkflow>()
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
                job.RunId, exception.GetType().Name);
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
        if (job.JobType == ScrapeJobTypes.DepthCharts)
        {
            string? error;
            bool interrupted;
            lock (job.Sync)
            {
                error = job.DepthOutcomeKnown ? job.DepthError : outcome.ErrorText;
                interrupted = job.DepthOutcomeKnown ? job.DepthInterrupted : _stopping;
            }
            return await TryFinalizeDepthAsync(job, error, interrupted);
        }
        await job.FinalizationGate.WaitAsync();
        try
        {
            if (job.Finished) return true;
            return await TryFinalizeBoxCoreAsync(job, outcome);
        }
        finally { job.FinalizationGate.Release(); }
    }

    private async Task<bool> TryFinalizeBoxCoreAsync(Job job, ScrapeRunOutcome outcome)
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
                .GetByIdAsync(job.RunId, cleanup.Token)
                ?? throw new InvalidOperationException("The scrape run was not found.");
            if (stored.Status == ScrapeRunStatuses.Running)
                await scope.ServiceProvider.GetRequiredService<IScrapeRunService>()
                    .CompleteAsync(job.Context!, outcome, cleanup.Token);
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
                job.RunId, exception.GetType().Name);
            return false;
        }
    }

    private async Task RunDepthJobAsync(Job job, CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancellation.Token);
        string? error = null;
        var interrupted = false;
        lock (job.Sync) if (!job.CancellationRequested) job.ExecutionState = "running";
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            await using var scope = _scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDepthChartService>().ExecuteAsync(job.RunId, null, linked.Token);
            linked.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            interrupted = stoppingToken.IsCancellationRequested;
            error = "Scrape cancelled.";
        }
        catch (Exception exception)
        {
            error = exception is InvalidDataException ? exception.Message : $"Scrape failed ({exception.GetType().Name}).";
            _logger.LogError("Depth-chart workflow failed. RunId={RunId}; ErrorType={ErrorType}.", job.RunId, exception.GetType().Name);
        }
        lock (job.Sync)
        {
            interrupted |= stoppingToken.IsCancellationRequested;
            if (job.CancellationRequested || interrupted) error = "Scrape cancelled.";
            job.DepthOutcomeKnown = true;
            job.DepthError = error;
            job.DepthInterrupted = interrupted;
            job.Finalizing = true;
            job.ExecutionState = "finalizing";
        }
        while (!await TryFinalizeDepthAsync(job, error, interrupted))
        {
            lock (job.Sync) job.ExecutionState = "finalization_pending";
            if (stoppingToken.IsCancellationRequested) return;
            try { await Task.Delay(TimeSpan.FromSeconds(5), _clock, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    private async Task<bool> TryFinalizeDepthAsync(Job job, string? error, bool interrupted)
    {
        await job.FinalizationGate.WaitAsync();
        try
        {
            if (job.Finished) return true;
            return await FinalizeDepthCoreAsync(job, error, interrupted);
        }
        finally { job.FinalizationGate.Release(); }
    }

    private async Task<bool> FinalizeDepthCoreAsync(Job job, string? error, bool interrupted)
    {
        try
        {
            lock (job.Sync)
            {
                job.Finalizing = true; job.DepthOutcomeKnown = true;
                job.DepthError = error; job.DepthInterrupted = interrupted;
            }
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var scope = _scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDepthChartService>()
                .CompleteAsync(job.RunId, error, interrupted, cleanup.Token);
            lock (job.Sync) { job.Finished = true; job.ExecutionState = "finished"; }
            Interlocked.CompareExchange(ref _active, null, job);
            return true;
        }
        catch (Exception exception)
        {
            _logger.LogError("Depth-chart finalization will be retried. RunId={RunId}; ErrorType={ErrorType}.", job.RunId, exception.GetType().Name);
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

    private sealed class Job
    {
        public Job(ScrapeRunContext context) { Context = context; RunId = context.RunId; JobType = ScrapeJobTypes.BoxScores; }
        public Job(long depthRunId) { RunId = depthRunId; JobType = ScrapeJobTypes.DepthCharts; }
        public object Sync { get; } = new();
        public SemaphoreSlim FinalizationGate { get; } = new(1, 1);
        public long RunId { get; }
        public string JobType { get; }
        public ScrapeRunContext? Context { get; }
        public string? DepthError { get; set; }
        public bool DepthOutcomeKnown { get; set; }
        public bool DepthInterrupted { get; set; }
        public CancellationTokenSource Cancellation { get; } = new();
        public ScrapeProgress Progress { get; set; } = new("queued", 0, 0, 0, 0, null, "Waiting for the worker.");
        public string ExecutionState { get; set; } = "queued";
        public bool CancellationRequested { get; set; }
        public bool Finalizing { get; set; }
        public bool Finished { get; set; }
        public ScrapeRunOutcome? Outcome { get; set; }
    }
}

public sealed record ActiveScrapeRunResponse(long RunId, string JobType, string Status, string ExecutionState, bool CanCancel);

public sealed class ScrapeAlreadyActiveException(long runId, string jobType = "box_scores") : Exception("A scrape run is already active.")
{
    public long RunId { get; } = runId;
    public string JobType { get; } = jobType;
}

public sealed class ScrapeWorkerUnavailableException : Exception
{
    public ScrapeWorkerUnavailableException() : base("The scrape worker is initializing or stopping.") { }
}
