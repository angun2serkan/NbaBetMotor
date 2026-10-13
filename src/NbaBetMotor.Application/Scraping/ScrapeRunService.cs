using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

public sealed class ScrapeRunService : IScrapeRunService
{
    private readonly ISeasonRepository _seasons;
    private readonly IScrapeRunRepository _runs;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _clock;
    private readonly ILogger<ScrapeRunService> _logger;

    public ScrapeRunService(ISeasonRepository seasons, IScrapeRunRepository runs,
        IUnitOfWork unitOfWork, TimeProvider clock, ILogger<ScrapeRunService> logger)
    {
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
        if (request.FromDate > request.ToDate)
            throw new ArgumentException("The start date must not be after the end date.", nameof(request));
        if (request.Mode == ScrapeRunModes.Daily &&
            (request.FromDate is null || request.ToDate != request.FromDate))
            throw new ArgumentException("Daily scraping requires one explicit source-calendar date.", nameof(request));

        ScrapeRunContext? context = null;
        await _unitOfWork.ExecuteAsync(async ct =>
        {
            var season = await _seasons.UpsertAsync(new Season
            {
                StartYear = (short)(request.SeasonEndYear - 1), EndYear = request.SeasonEndYear,
                Label = $"{request.SeasonEndYear - 1}-{request.SeasonEndYear % 100:00}"
            }, ct);
            var run = await _runs.AddAsync(new ScrapeRun
                { Mode = request.Mode, ParserVersion = request.ParserVersion }, ct);
            context = new ScrapeRunContext(run.RunId, season.SeasonId, season.EndYear, run.Mode,
                run.ParserVersion, request.FromDate, request.ToDate);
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
        if (run.Mode != context.Mode || run.ParserVersion != context.ParserVersion)
            throw new InvalidOperationException("The scrape context does not match the stored run.");
        run.Status = outcome.FailedGames == 0 ? ScrapeRunStatuses.Succeeded
            : outcome.ImportedGames > 0 ? ScrapeRunStatuses.Partial : ScrapeRunStatuses.Failed;
        var now = _clock.GetUtcNow();
        run.FinishedAt = now >= run.StartedAt ? now : run.StartedAt;
        run.ErrorText = outcome.FailedGames == 0 ? null
            : outcome.ErrorText ?? $"{outcome.FailedGames} game(s) failed.";
        var stored = await _runs.UpdateAsync(run, cancellationToken);
        _logger.LogInformation("Scrape finished. RunId={RunId}; Status={Status}; Imported={Imported}; Skipped={Skipped}; Failed={Failed}.",
            run.RunId, stored.Status, outcome.ImportedGames, outcome.SkippedGames, outcome.FailedGames);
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
