using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Application.Scraping;

public sealed class ScrapeRunService : IScrapeRunService
{
    private readonly IScrapeRunGameRepository _tracking;
    private readonly ISeasonRepository _seasons;
    private readonly IScrapeRunRepository _runs;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _clock;
    private readonly ILogger<ScrapeRunService> _logger;

    public ScrapeRunService(ISeasonRepository seasons, IScrapeRunRepository runs, IScrapeRunGameRepository tracking,
        IUnitOfWork unitOfWork, TimeProvider clock, ILogger<ScrapeRunService> logger)
    {
        _tracking = tracking;
        _seasons = seasons;
        _runs = runs;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _logger = logger;
    }

    public async Task<ScrapeRunContext> StartAsync(ScrapeRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ParserVersion);
        if (request.SeasonEndYear is < 1947 or > 9999)
            throw new ArgumentOutOfRangeException(nameof(request), "NBA season end year must be between 1947 and 9999.");
        if (request.Mode is not (ScrapeRunModes.Historical or ScrapeRunModes.Daily or ScrapeRunModes.Manual))
            throw new ArgumentException("Unknown scrape mode.", nameof(request));
        if (!SourceProviders.IsAllowedForJob(request.Provider, ScrapeJobTypes.BoxScores))
            throw new ArgumentException("Unknown source provider.", nameof(request));
        if (request.Provider == SourceProviders.Nba)
        {
            var address = NbaSourceAddress.Parse(request.SourceGameUrl);
            if (request.Mode != ScrapeRunModes.Manual)
                throw new ArgumentException("NBA için ilk sürüm tek maç URL'siyle manuel çekimi destekliyor.");
            if (request.ParserVersion != "nba-next-game-v1")
                throw new ArgumentException("NBA parser version does not match this provider.");
            if (NbaSourceAddress.GameId(address).Substring(3, 2) != ((request.SeasonEndYear - 1) % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture))
                throw new ArgumentException("NBA maç kimliği seçilen sezona ait değil.");
        }
        else if (!string.IsNullOrWhiteSpace(request.SourceGameUrl))
            throw new ArgumentException("Source game URL is only supported for NBA runs.");
        if (request.FromDate > request.ToDate)
            throw new ArgumentException("The start date must not be after the end date.", nameof(request));
        if (request.Mode == ScrapeRunModes.Daily &&
            (request.FromDate is null || request.ToDate != request.FromDate))
            throw new ArgumentException("Daily scraping requires one explicit source-calendar date.", nameof(request));

        if (request.TargetGameKeys is { } keys && (keys.Length is 0 or > 5000 || keys.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Retry must identify between 1 and 5000 games.", nameof(request));
        ScrapeRunContext? context = null;
        await _unitOfWork.ExecuteAsync(async ct =>
        {
            if (request.ParentRunId is { } parentRun)
            {
                var parent = await _runs.GetByIdAsync(parentRun, ct)
                    ?? throw new ArgumentException("Retry parent was not found.");
                if (parent.Provider != request.Provider || parent.JobType != ScrapeJobTypes.BoxScores ||
                    parent.SeasonEndYear != request.SeasonEndYear || parent.SourceGameUrl != request.SourceGameUrl)
                    throw new ArgumentException("Retry must retain its parent's provider and source scope.");
            }
            var season = await _seasons.UpsertAsync(new Season
            {
                StartYear = (short)(request.SeasonEndYear - 1),
                EndYear = request.SeasonEndYear,
                Label = $"{request.SeasonEndYear - 1}-{request.SeasonEndYear % 100:00}"
            }, ct);
            var run = await _runs.AddAsync(new ScrapeRun
            {
                Mode = request.Mode,
                ParserVersion = request.ParserVersion,
                SeasonEndYear = request.SeasonEndYear,
                FromDate = request.FromDate,
                ToDate = request.ToDate,
                ForceRefresh = request.ForceRefresh,
                TargetGameKeys = request.TargetGameKeys?.Distinct(StringComparer.Ordinal).ToArray(),
                ParentRunId = request.ParentRunId,
                Provider = request.Provider,
                SourceGameUrl = request.SourceGameUrl
            }, ct);
            if (request.ParentRunId is { } parentId && request.TargetGameKeys is { } targets)
            {
                var previous = await _tracking.GetByRunAsync(parentId, ct);
                var retryRows = previous.Where(g => targets.Contains(g.GameKey, StringComparer.Ordinal)).Select(g => new ScrapeRunGame
                {
                    RunId = run.RunId,
                    GameKey = g.GameKey,
                    BrefGameId = g.BrefGameId,
                    GameDate = g.GameDate,
                    AwayTeam = g.AwayTeam,
                    HomeTeam = g.HomeTeam,
                    AwayBrefCode = g.AwayBrefCode,
                    HomeBrefCode = g.HomeBrefCode,
                    SourceUrl = g.SourceUrl,
                    AwayScore = g.AwayScore,
                    HomeScore = g.HomeScore
                }).ToArray();
                if (retryRows.Length != targets.Distinct(StringComparer.Ordinal).Count())
                    throw new ArgumentException("Retry games must belong to the parent run.");
                await _tracking.RegisterAsync(retryRows, ct);
            }
            context = new ScrapeRunContext(run.RunId, season.SeasonId, season.EndYear, run.Mode,
                run.ParserVersion, request.FromDate, request.ToDate, run.ForceRefresh, run.TargetGameKeys,
                run.Provider, run.SourceGameUrl);
        }, cancellationToken);
        _logger.LogInformation("Scrape started. RunId={RunId}; Season={Season}; Mode={Mode}.",
            context!.RunId, context.SeasonEndYear, context.Mode);
        return context;
    }

    public async Task<ScrapeRun> CompleteAsync(ScrapeRunContext context, ScrapeRunOutcome outcome,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentOutOfRangeException.ThrowIfNegative(outcome.ImportedGames);
        ArgumentOutOfRangeException.ThrowIfNegative(outcome.SkippedGames);
        ArgumentOutOfRangeException.ThrowIfNegative(outcome.FailedGames);
        var run = await _runs.GetByIdAsync(context.RunId, cancellationToken)
            ?? throw new KeyNotFoundException("Scrape run was not found.");
        if (run.Status != ScrapeRunStatuses.Running)
            throw new InvalidOperationException("The scrape run has already finished.");
        if (run.Mode != context.Mode || run.ParserVersion != context.ParserVersion || run.Provider != context.Provider)
            throw new InvalidOperationException("The scrape context does not match the stored run.");
        run.Status = outcome.FailedGames == 0 ? ScrapeRunStatuses.Succeeded
            : outcome.ImportedGames + outcome.SkippedGames > 0 ? ScrapeRunStatuses.Partial : ScrapeRunStatuses.Failed;
        var now = _clock.GetUtcNow();
        run.FinishedAt = now >= run.StartedAt ? now : run.StartedAt;
        run.ErrorText = outcome.FailedGames == 0 ? null
            : outcome.ErrorText ?? $"{outcome.FailedGames} game(s) failed.";
        ScrapeRun? stored = null;
        await _unitOfWork.ExecuteAsync(async ct =>
        {
            await _tracking.FinishPendingAsync(run.RunId, outcome.ErrorText ?? "Scrape ended before this game was processed.", ct);
            stored = await _runs.UpdateAsync(run, ct);
        }, cancellationToken);
        _logger.LogInformation("Scrape finished. RunId={RunId}; Status={Status}; Imported={Imported}; Skipped={Skipped}; Failed={Failed}.",
            run.RunId, stored!.Status, outcome.ImportedGames, outcome.SkippedGames, outcome.FailedGames);
        return stored;
    }

    public async Task<ScrapeRunCompletion> ExecuteAsync(ScrapeRequest request,
        Func<ScrapeRunContext, CancellationToken, Task<ScrapeRunOutcome>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var context = await StartAsync(request, cancellationToken);
        try
        {
            var outcome = await operation(context, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return new ScrapeRunCompletion(await CompleteAsync(context, outcome, cancellationToken), outcome);
        }
        catch (Exception exception)
        {
            var reason = exception is OperationCanceledException ? "Scrape cancelled."
                : exception is InvalidDataException ? exception.Message
                : $"Scrape failed ({exception.GetType().Name}).";
            try
            {
                // A cancelled caller token must not leave a persisted run marked running.
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await CompleteAsync(context, new ScrapeRunOutcome(0, 0, 1, reason), cleanup.Token);
            }
            catch (Exception cleanupException)
            {
                _logger.LogError("Scrape finalization failed. RunId={RunId}; ErrorType={ErrorType}.",
                    context.RunId, cleanupException.GetType().Name);
            }
            throw;
        }
    }
}
