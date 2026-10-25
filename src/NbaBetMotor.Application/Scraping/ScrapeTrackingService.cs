using System.Globalization;
using System.Text.RegularExpressions;
using NbaBetMotor.Application.Scraping.Nba;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
namespace NbaBetMotor.Application.Scraping;
public sealed class ScrapeTrackingService(IScrapeRunRepository runs, IScrapeRunGameRepository tracking,
    ISourceSnapshotRepository snapshots, ISeasonRepository seasons, IGameCompletionRepository completeGames,
    ISavedScheduleReader savedSchedules, IUnitOfWork unitOfWork, ILogger<ScrapeTrackingService> logger) : IScrapeTrackingService
{
    public async Task<ScrapeGamePage?> GetGamesAsync(long runId, string group, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        if (group is not ("saved" or "unsaved") || page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new ArgumentException("Invalid game filter or page.");
        if ((await runs.GetByIdAsync(runId, cancellationToken))?.JobType != ScrapeJobTypes.BoxScores) return null;
        var summary = await tracking.GetSummaryAsync(runId, cancellationToken);
        var items = await tracking.GetPageAsync(runId, group == "saved", page, pageSize, cancellationToken);
        return new(items, page, pageSize, group == "saved" ? summary.SavedTotal : summary.UnsavedTotal, summary);
    }
    public async Task<ScrapeRequest> CreateRetryAsync(long runId, string? gameKey, CancellationToken cancellationToken = default)
    {
        var run = await runs.GetByIdAsync(runId, cancellationToken) ?? throw new KeyNotFoundException("Scrape run was not found.");
        if (run.JobType != ScrapeJobTypes.BoxScores) throw new KeyNotFoundException("Box-score run was not found.");
        if (run.Status == ScrapeRunStatuses.Running) throw new ArgumentException("Stop the active run before retrying games.");
        if (run.SeasonEndYear is null) throw new ArgumentException("The source season is unavailable for this legacy run.");
        var games = await tracking.GetByRunAsync(runId, cancellationToken);
        // Fetch can fail before the source establishes its date/teams; retry the original URL without inventing a game row.
        if (run.Provider == SourceProviders.Nba && games.Count == 0 && gameKey is null)
        {
            NbaSourceAddress.Parse(run.SourceGameUrl);
            return new ScrapeRequest
            {
                SeasonEndYear = run.SeasonEndYear.Value, Mode = ScrapeRunModes.Manual,
                ParserVersion = "nba-next-game-v1", Provider = run.Provider, SourceGameUrl = run.SourceGameUrl,
                FromDate = run.FromDate, ToDate = run.ToDate, ParentRunId = run.RunId, ForceRefresh = run.ForceRefresh
            };
        }
        var targets = games.Where(g => g.Status is ScrapeGameStatuses.Failed or ScrapeGameStatuses.Interrupted or ScrapeGameStatuses.Pending)
            .Where(g => gameKey is null || g.GameKey == gameKey).ToArray();
        if (targets.Length == 0) throw new ArgumentException("There are no retryable games in this selection.");
        return new ScrapeRequest
        {
            SeasonEndYear = run.SeasonEndYear.Value,
            Mode = ScrapeRunModes.Manual,
            ParserVersion = run.Provider == SourceProviders.Nba ? "nba-next-game-v1" : "bref-html-v1",
            Provider = run.Provider,
            SourceGameUrl = run.SourceGameUrl,
            FromDate = targets.Min(g => g.GameDate),
            ToDate = targets.Max(g => g.GameDate),
            TargetGameKeys = targets.Select(g => g.GameKey).ToArray(),
            ParentRunId = runId
        };
    }
    public async Task BackfillHistoryAsync(CancellationToken cancellationToken = default)
    {
        // Legacy request bounds were not persisted. Label inferred histories explicitly rather than claiming exact old requests.
        foreach (var run in await runs.GetRecentAsync(200, cancellationToken))
        {
            if (run.Provider != SourceProviders.BasketballReference) continue;
            if (run.Status == ScrapeRunStatuses.Running) continue;
            var stopped = run.ErrorText == "Scrape cancelled." || run.ErrorText == "Scrape interrupted by a backend restart.";
            if ((await tracking.GetSummaryAsync(run.RunId, cancellationToken)).Total > 0)
            {
                if (run.HistoryInferred && stopped)
                {
                    var lastSource = (await snapshots.GetByRunAsync(run.RunId, cancellationToken))
                        .Where(source => Regex.IsMatch(source.Url, @"/boxscores/[0-9]{9}[A-Z]{3}\.html$", RegexOptions.CultureInvariant))
                        .OrderBy(source => source.SnapshotId).LastOrDefault();
                    var lastKey = lastSource is null ? null : Path.GetFileNameWithoutExtension(new Uri(lastSource.Url).AbsolutePath);
                    var last = (await tracking.GetByRunAsync(run.RunId, cancellationToken)).SingleOrDefault(g => g.GameKey == lastKey);
                    if (last?.Status == ScrapeGameStatuses.Failed && last.ErrorText == "Legacy import did not complete; the exact error was not persisted.")
                        await tracking.SetStateAsync(run.RunId, last.GameKey, ScrapeGameStatuses.Interrupted,
                            error: "Legacy run stopped during its last unresolved game; the exact outcome is unavailable.", cancellationToken: cancellationToken);
                }
                continue;
            }
            var sources = await snapshots.GetByRunAsync(run.RunId, cancellationToken);
            var scheduleSources = sources.Where(s => Regex.IsMatch(s.Url, @"/leagues/NBA_[0-9]{4}_games(?:-[a-z]+)?\.html$", RegexOptions.CultureInvariant)).ToArray();
            var years = scheduleSources.Select(s => short.Parse(Regex.Match(s.Url, @"NBA_([0-9]{4})_games", RegexOptions.CultureInvariant).Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().ToArray();
            if (years.Length != 1) continue;
            var season = await seasons.GetByEndYearAsync(years[0], cancellationToken);
            if (season is null) continue;
            var rows = new Dictionary<string, ParsedScheduleGame>(StringComparer.Ordinal);
            DateOnly? firstPostseason = null, regularEnd = null;
            foreach (var source in scheduleSources)
            {
                var page = await savedSchedules.ReadAsync(source, years[0], cancellationToken);
                if (page is null) continue;
                if (page.FirstPostseasonDate is { } first) firstPostseason = firstPostseason is null || first < firstPostseason ? first : firstPostseason;
                if (page.RegularSeasonEndDate is { } end) regularEnd = regularEnd is null || end < regularEnd ? end : regularEnd;
                foreach (var row in page.Games) rows.TryAdd(ScrapeScheduleSelection.Key(row), row);
            }
            if (rows.Count == 0) continue;
            var bySource = sources.Where(s => Regex.IsMatch(s.Url, @"/boxscores/[0-9]{9}[A-Z]{3}\.html$", RegexOptions.CultureInvariant))
                .GroupBy(s => Path.GetFileNameWithoutExtension(new Uri(s.Url).AbsolutePath), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.OrderBy(s => s.SnapshotId).Last(), StringComparer.Ordinal);
            var lastSourceId = bySource.Count == 0 ? (long?)null : bySource.Values.Max(source => source.SnapshotId);
            var inferred = run.SeasonEndYear is null;
            if (inferred && run.Mode is ScrapeRunModes.Daily or ScrapeRunModes.Manual)
            {
                var dates = bySource.Keys.Select(key => DateOnly.ParseExact(key[..8], "yyyyMMdd", CultureInfo.InvariantCulture)).ToArray();
                if (dates.Length == 0) continue;
                run.FromDate = dates.Min(); run.ToDate = dates.Max();
            }
            run.SeasonEndYear = years[0]; run.HistoryInferred = inferred;
            var context = new ScrapeRunContext(run.RunId, season.SeasonId, years[0], run.Mode, run.ParserVersion, run.FromDate, run.ToDate, run.ForceRefresh, run.TargetGameKeys);
            var completed = (await completeGames.GetBySeasonAsync(season.SeasonId, cancellationToken)).ToDictionary(g => g.BrefGameId, StringComparer.Ordinal);
            var entries = rows.Values.Where(row => ScrapeScheduleSelection.Includes(row, context, firstPostseason, regularEnd)).Select(row =>
            {
                var item = ScrapeScheduleSelection.Tracked(run.RunId, row);
                var explicitError = run.ErrorText?.Split('\n').FirstOrDefault(line => line.StartsWith(item.GameKey + ":", StringComparison.Ordinal));
                if (bySource.TryGetValue(item.GameKey, out var source))
                {
                    item.SourceSnapshotId = source.SnapshotId; item.Attempts = 1;
                    if (source.ErrorText is not null || source.HttpStatus != 200 || explicitError is not null)
                    {
                        item.Status = ScrapeGameStatuses.Failed; item.ErrorText = explicitError ?? source.ErrorText ?? $"HTTP {source.HttpStatus}: source unavailable.";
                    }
                    else if (completed.TryGetValue(item.GameKey, out var complete) && complete.Matches(row))
                    {
                        item.GameId = complete.GameId;
                        item.Status = complete.SourceRunId == run.RunId ? ScrapeGameStatuses.Succeeded : ScrapeGameStatuses.AlreadySaved;
                        if (complete.SourceRunId != run.RunId) item.ErrorText = "Legacy outcome is unavailable; this game is currently stored.";
                    }
                    else if (stopped && source.SnapshotId == lastSourceId)
                    { item.Status = ScrapeGameStatuses.Interrupted; item.ErrorText = "Legacy run stopped during its last unresolved game; the exact outcome is unavailable."; }
                    else { item.Status = ScrapeGameStatuses.Failed; item.ErrorText = "Legacy import did not complete; the exact error was not persisted."; }
                }
                else if (row.Game.Status != GameStatuses.Final) { item.Status = ScrapeGameStatuses.NotReady; item.ErrorText = "The game was not final in the retained schedule."; }
                else { item.Status = ScrapeGameStatuses.Interrupted; item.ErrorText = "This legacy run ended before the box score was fetched."; }
                return item;
            }).ToArray();
            await unitOfWork.ExecuteAsync(async ct => { await tracking.RegisterAsync(entries, ct); await runs.UpdateAsync(run, ct); }, cancellationToken);
            logger.LogInformation("Legacy scrape game history restored. RunId={RunId}; Games={Games}.", run.RunId, entries.Length);
        }
    }
}
