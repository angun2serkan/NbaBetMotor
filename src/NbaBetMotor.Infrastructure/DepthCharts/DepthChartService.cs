using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>Persists discovery and chart publication atomically; source snapshots survive failed publication.</summary>
public sealed partial class DepthChartService(NbaDbContext db, ISourceDocumentService sources,
    ITeamCatalogHtmlParser catalogParser, IDepthChartHtmlParser chartParser, TimeProvider clock) : IDepthChartService
{
    private static readonly string[] SavedStatuses = [DepthChartTargetStatuses.Succeeded,
        DepthChartTargetStatuses.Unchanged, DepthChartTargetStatuses.AlreadySaved];
    private static bool DiscoverySaved(string status) => status is SeasonDiscoveryStatuses.Succeeded or SeasonDiscoveryStatuses.Reused;
    private IQueryable<long> EligibleSeasonIds() =>
        (from score in db.TeamBoxScores.IgnoreQueryFilters()
         join game in db.Games on score.GameId equals game.GameId
         where game.CountsTowardRegularSeason && score.ScopeNo == 0
         select game.SeasonId).Distinct();

    public async Task<long> StartAsync(StartDepthChartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SeasonEndYears is not { Length: > 0 and <= 100 })
            throw new ArgumentException("Select between 1 and 100 eligible seasons.");
        var years = request.SeasonEndYears.Distinct().ToArray();
        var eligibleSeasonIds = EligibleSeasonIds();
        var seasons = await db.Seasons.Where(s => eligibleSeasonIds.Contains(s.SeasonId) && years.Contains(s.EndYear))
            .ToArrayAsync(cancellationToken);
        if (seasons.Length != years.Length)
            throw new ArgumentException("Every selected season must contain a saved regular-season box score.");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var run = NewRun(request.ForceRefresh);
        db.ScrapeRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        db.ScrapeRunSeasons.AddRange(seasons.Select(s => new ScrapeRunSeason
        { RunId = run.RunId, SeasonId = s.SeasonId, ParserVersion = catalogParser.ParserVersion }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run.RunId;
    }

    private ScrapeRun NewRun(bool forceRefresh, long? parentRunId = null) => new()
    {
        JobType = ScrapeJobTypes.DepthCharts, Mode = ScrapeRunModes.Manual,
        ParserVersion = chartParser.ParserVersion, ForceRefresh = forceRefresh,
        ParentRunId = parentRunId, StartedAt = clock.GetUtcNow()
    };

    public async Task<long> CreateRetryAsync(long runId, RetryDepthChartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TeamSeasonId is not null && request.SeasonEndYear is not null)
            throw new ArgumentException("Choose a team or a failed season discovery, not both.");
        var parent = await RequireRunAsync(runId, cancellationToken);
        if (parent.Status == ScrapeRunStatuses.Running) throw new ArgumentException("A running job cannot be retried.");
        var parentSeasons = await db.ScrapeRunSeasons.AsNoTracking().Where(s => s.RunId == runId).ToArrayAsync(cancellationToken);
        var teamRows = await (from t in db.ScrapeRunTeamSeasons.AsNoTracking()
            join team in db.TeamSeasons on t.TeamSeasonId equals team.TeamSeasonId
            where t.RunId == runId select new { Target = t, team.SeasonId }).ToArrayAsync(cancellationToken);
        var seasonYears = await db.Seasons.ToDictionaryAsync(s => s.SeasonId, s => s.EndYear, cancellationToken);
        var selected = teamRows.Where(t => request.TeamSeasonId is { } teamId
            ? t.Target.TeamSeasonId == teamId : request.SeasonEndYear is null && !SavedStatuses.Contains(t.Target.Status)).ToArray();
        if (request.TeamSeasonId is not null && selected.Length != 1)
            throw new ArgumentException("The selected team must belong to the parent run.");
        if (selected.Any(t => SavedStatuses.Contains(t.Target.Status)))
            throw new ArgumentException("Saved targets must be refreshed with a new season run rather than retried.");
        var rediscover = parentSeasons.Where(s => !DiscoverySaved(s.DiscoveryStatus)
            && request.TeamSeasonId is null && (request.SeasonEndYear is null || seasonYears[s.SeasonId] == request.SeasonEndYear)).ToArray();
        if (request.SeasonEndYear is not null && rediscover.Length != 1)
            throw new ArgumentException("Select a failed discovery from the parent run.");
        if (selected.Length == 0 && rediscover.Length == 0) throw new ArgumentException("This run has no retryable targets.");
        var reused = new List<(ScrapeRunSeason Parent, ScrapeRunSeason Origin)>();
        foreach (var seasonId in selected.Select(t => t.SeasonId).Distinct())
        {
            var season = parentSeasons.Single(s => s.SeasonId == seasonId);
            if (!DiscoverySaved(season.DiscoveryStatus)) throw new InvalidDataException("Retry targets require a complete catalog.");
            var origin = season.CatalogSourceRunId is { } originRun
                ? await db.ScrapeRunSeasons.AsNoTracking().SingleAsync(s => s.RunId == originRun && s.SeasonId == seasonId, cancellationToken)
                : season;
            if (origin.DiscoveryStatus != SeasonDiscoveryStatuses.Succeeded)
                throw new InvalidDataException("Catalog reuse must reference the original complete discovery.");
            reused.Add((season, origin));
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var run = NewRun(true, runId);
        db.ScrapeRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        db.ScrapeRunSeasons.AddRange(rediscover.Select(s => new ScrapeRunSeason
        { RunId = run.RunId, SeasonId = s.SeasonId, ParserVersion = catalogParser.ParserVersion }));
        db.ScrapeRunSeasons.AddRange(reused.Select(x => new ScrapeRunSeason
        {
            RunId = run.RunId, SeasonId = x.Origin.SeasonId, DiscoveryStatus = SeasonDiscoveryStatuses.Reused,
            ParserVersion = x.Origin.ParserVersion, DiscoverySnapshotId = x.Origin.DiscoverySnapshotId,
            ValidatedTeamCount = x.Origin.ValidatedTeamCount, CatalogSha256 = x.Origin.CatalogSha256,
            CatalogSourceRunId = x.Origin.RunId, StartedAt = clock.GetUtcNow(), FinishedAt = clock.GetUtcNow()
        }));
        db.ScrapeRunTeamSeasons.AddRange(selected.Select(t => new ScrapeRunTeamSeason
        { RunId = run.RunId, TeamSeasonId = t.Target.TeamSeasonId }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return run.RunId;
    }

    public async Task ExecuteAsync(long runId, Action<DepthChartProgress>? report = null, CancellationToken cancellationToken = default)
    {
        var run = await RequireRunAsync(runId, cancellationToken);
        if (run.Status != ScrapeRunStatuses.Running || run.ParserVersion != chartParser.ParserVersion)
            throw new InvalidOperationException("The depth-chart run is inactive or uses a different parser.");
        var seasonIds = await db.ScrapeRunSeasons.Where(s => s.RunId == runId && s.DiscoveryStatus == SeasonDiscoveryStatuses.Pending)
            .OrderBy(s => s.SeasonId).Select(s => s.SeasonId).ToArrayAsync(cancellationToken);
        foreach (var seasonId in seasonIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await DiscoverAsync(runId, seasonId, cancellationToken);
            if (report is not null) report(await BuildProgressAsync(runId, cancellationToken));
        }
        // Discovery must finish for every requested season before any chart HTTP request.
        var targets = await db.ScrapeRunTeamSeasons.Where(t => t.RunId == runId && t.Status == DepthChartTargetStatuses.Pending)
            .OrderBy(t => t.TeamSeasonId).Select(t => t.TeamSeasonId).ToArrayAsync(cancellationToken);
        foreach (var teamId in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ImportAsync(run, teamId, cancellationToken);
            if (report is not null) report(await BuildProgressAsync(runId, cancellationToken));
        }
    }

    public async Task CompleteAsync(long runId, string? errorText = null, bool interrupted = false, CancellationToken cancellationToken = default)
    {
        var run = await RequireRunAsync(runId, cancellationToken);
        if (run.Status != ScrapeRunStatuses.Running) return;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var seasons = await db.ScrapeRunSeasons.AsTracking().Where(s => s.RunId == runId).ToArrayAsync(cancellationToken);
        var targets = await db.ScrapeRunTeamSeasons.AsTracking().Where(s => s.RunId == runId).ToArrayAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var cancelled = errorText?.Contains("cancel", StringComparison.OrdinalIgnoreCase) == true;
        foreach (var season in seasons.Where(s => s.DiscoveryStatus is SeasonDiscoveryStatuses.Pending or SeasonDiscoveryStatuses.Processing))
        {
            season.DiscoveryStatus = interrupted ? SeasonDiscoveryStatuses.Interrupted : cancelled ? SeasonDiscoveryStatuses.Cancelled : SeasonDiscoveryStatuses.Failed;
            season.ErrorCode = interrupted ? "interrupted" : cancelled ? "cancelled" : "incomplete";
            season.ErrorText = errorText ?? "Run ended before discovery completed."; season.FinishedAt = now;
        }
        foreach (var target in targets.Where(t => t.Status is DepthChartTargetStatuses.Pending or DepthChartTargetStatuses.Processing))
        {
            target.Status = interrupted ? DepthChartTargetStatuses.Interrupted : cancelled ? DepthChartTargetStatuses.Cancelled : DepthChartTargetStatuses.Failed;
            target.ErrorCode = interrupted ? "interrupted" : cancelled ? "cancelled" : "incomplete";
            target.ErrorText = errorText ?? "Run ended before this chart was processed."; target.FinishedAt = now;
        }
        var failed = seasons.Count(s => !DiscoverySaved(s.DiscoveryStatus)) + targets.Count(t => !SavedStatuses.Contains(t.Status));
        if ((errorText is not null || interrupted) && failed == 0) failed = 1;
        var saved = targets.Count(t => SavedStatuses.Contains(t.Status));
        run.Status = cancelled || interrupted ? ScrapeRunStatuses.Failed
            : failed == 0 ? ScrapeRunStatuses.Succeeded : saved > 0 ? ScrapeRunStatuses.Partial : ScrapeRunStatuses.Failed;
        run.FinishedAt = now >= run.StartedAt ? now : run.StartedAt;
        run.ErrorText = failed == 0 ? null : errorText ?? $"{failed} discovery or chart target(s) failed.";
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<ScrapeRun> RequireRunAsync(long runId, CancellationToken ct) =>
        await db.ScrapeRuns.AsTracking().SingleOrDefaultAsync(r => r.RunId == runId && r.JobType == ScrapeJobTypes.DepthCharts, ct)
        ?? throw new KeyNotFoundException("Depth-chart run was not found.");

    private static Uri CatalogUrl(short year) => new($"https://www.basketball-reference.com/leagues/NBA_{year}.html");
    private static Uri ChartUrl(string? code, short year)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new DepthChartSourceException("identity_unresolved", "This team has no verified Basketball Reference identity for depth-chart scraping.");
        return new($"https://www.basketball-reference.com/teams/{code}/{year}_depth.html");
    }
    private static string ReadHtml(byte[] body) => Encoding.UTF8.GetString(body);
    private static void ValidateSnapshot(SourceSnapshot snapshot, long runId, Uri url)
    {
        if (snapshot.RunId != runId || !Uri.TryCreate(snapshot.Url, UriKind.Absolute, out var actual) || actual != url)
            throw new InvalidDataException("Source snapshot does not match the requested run and URL.");
        if (snapshot.HttpStatus != 200 || string.IsNullOrWhiteSpace(snapshot.RawHtmlPath)
            || string.IsNullOrWhiteSpace(snapshot.BodySha256) || !string.IsNullOrWhiteSpace(snapshot.ErrorText))
            throw new DepthChartSourceException(snapshot.HttpStatus == 404 ? "source_unavailable" : snapshot.HttpStatus == 403 ? "access_denied" : snapshot.HttpStatus == 429 ? "rate_limited" : "source_http_error",
                snapshot.ErrorText ?? $"Source returned HTTP {snapshot.HttpStatus?.ToString() ?? "unknown"}.");
    }
    private sealed class DepthChartSourceException(string code, string message) : Exception(message)
    { public string Code { get; } = code; }
}
