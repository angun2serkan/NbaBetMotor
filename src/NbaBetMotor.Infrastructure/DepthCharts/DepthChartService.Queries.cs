using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DepthCharts;

public sealed partial class DepthChartService
{
    public async Task<IReadOnlyList<DepthChartCoverageResponse>> GetCoverageAsync(CancellationToken cancellationToken = default)
    {
        // Compute season coverage in batches. No per-season scans of the box-score archive.
        var boxCounts = await (from score in db.TeamBoxScores.IgnoreQueryFilters()
            join game in db.Games on score.GameId equals game.GameId
            where game.CountsTowardRegularSeason && score.ScopeNo == 0
            group score by game.SeasonId into season
            select new { SeasonId = season.Key, Count = season.Select(score => score.TeamSeasonId).Distinct().Count() })
            .ToDictionaryAsync(row => row.SeasonId, row => row.Count, cancellationToken);
        var seasonIds = boxCounts.Keys.ToArray();
        var seasons = await db.Seasons.AsNoTracking().Where(s => seasonIds.Contains(s.SeasonId))
            .OrderByDescending(s => s.EndYear).ToArrayAsync(cancellationToken);
        if (seasons.Length == 0) return [];
        var knownCounts = await db.TeamSeasons.Where(team => seasonIds.Contains(team.SeasonId))
            .GroupBy(team => team.SeasonId).Select(group => new { SeasonId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.SeasonId, row => row.Count, cancellationToken);
        var discoveries = await (from discovery in db.ScrapeRunSeasons.AsNoTracking()
            join run in db.ScrapeRuns on discovery.RunId equals run.RunId
            where seasonIds.Contains(discovery.SeasonId)
            orderby discovery.RunId descending
            select new { Row = discovery, run.Provider }).ToArrayAsync(cancellationToken);
        var complete = discoveries.Where(item => item.Row.DiscoveryStatus == SeasonDiscoveryStatuses.Succeeded)
            .GroupBy(item => item.Row.SeasonId).ToDictionary(group => group.Key, group => group.First());
        var latest = discoveries.GroupBy(item => item.Row.SeasonId).ToDictionary(group => group.Key, group => group.First().Row);
        var charts = await (from chart in db.TeamDepthCharts.AsNoTracking()
            join team in db.TeamSeasons on chart.TeamSeasonId equals team.TeamSeasonId
            join source in db.SourceSnapshots on chart.LastSuccessfulSnapshotId equals source.SnapshotId
            where seasonIds.Contains(team.SeasonId)
            select new { team.SeasonId, team.TeamSeasonId, source.Provider }).ToArrayAsync(cancellationToken);
        var catalogIds = complete.Values.Select(item => item.Row.RunId).Distinct().ToArray();
        var memberships = await db.ScrapeRunTeamSeasons.Where(item => catalogIds.Contains(item.RunId))
            .Select(item => new { item.RunId, item.TeamSeasonId }).ToArrayAsync(cancellationToken);
        var members = memberships.Select(item => (item.RunId, item.TeamSeasonId)).ToHashSet();
        return seasons.Select(season =>
        {
            complete.TryGetValue(season.SeasonId, out var catalog);
            latest.TryGetValue(season.SeasonId, out var last);
            var provider = catalog?.Provider ?? SourceProviders.BasketballReference;
            var count = charts.Count(chart => chart.SeasonId == season.SeasonId && chart.Provider == provider
                && (catalog is null || members.Contains((catalog.Row.RunId, chart.TeamSeasonId))));
            return new DepthChartCoverageResponse(season.SeasonId, season.EndYear, season.Label,
                boxCounts[season.SeasonId], knownCounts.GetValueOrDefault(season.SeasonId),
                catalog is null ? "unknown" : "complete", catalog?.Row.DiscoverySnapshotId,
                catalog?.Row.FinishedAt, catalog?.Row.ValidatedTeamCount, count,
                last is null ? null : Discovery(last, season.EndYear), provider);
        }).ToArray();
    }

    public async Task<DepthChartPage<DepthChartTeamResponse>> GetTeamsAsync(short? seasonEndYear, string? team,
        string? state, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ValidatePage(page, pageSize);
        if (state is not (null or "" or "all" or "saved" or "missing" or "failed"))
            throw new ArgumentException("State must be all, saved, missing, or failed.");
        var eligibleSeasonIds = EligibleSeasonIds();
        // A completed catalog defines membership; until then known teams remain visible as incomplete coverage.
        var query = from item in db.TeamSeasons.AsNoTracking()
            join season in db.Seasons.AsNoTracking() on item.SeasonId equals season.SeasonId
            where eligibleSeasonIds.Contains(season.SeasonId) && (seasonEndYear == null || season.EndYear == seasonEndYear)
            let catalogRunId = db.ScrapeRunSeasons.Where(s => s.SeasonId == season.SeasonId
                && s.DiscoveryStatus == SeasonDiscoveryStatuses.Succeeded).OrderByDescending(s => s.RunId)
                .Select(s => (long?)s.RunId).FirstOrDefault()
            where catalogRunId == null || db.ScrapeRunTeamSeasons.Any(t => t.RunId == catalogRunId && t.TeamSeasonId == item.TeamSeasonId)
            select new { Team = item, Year = season.EndYear };
        if (!string.IsNullOrWhiteSpace(team))
        {
            // Treat percent, underscore and backslash as literal search characters, just as string.Contains did.
            var pattern = "%" + team.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(row => EF.Functions.ILike(row.Team.Name, pattern, "\\")
                || (row.Team.BrefCode != null && EF.Functions.ILike(row.Team.BrefCode, pattern, "\\")));
        }
        var lastAttempts = db.ScrapeRunTeamSeasons.AsNoTracking().Where(attempt =>
            !db.ScrapeRunTeamSeasons.Any(newer => newer.TeamSeasonId == attempt.TeamSeasonId && newer.RunId > attempt.RunId));
        if (state == "saved")
            query = query.Where(row => db.TeamDepthCharts.Any(c => c.TeamSeasonId == row.Team.TeamSeasonId));
        else if (state == "missing")
            query = query.Where(row => !db.TeamDepthCharts.Any(c => c.TeamSeasonId == row.Team.TeamSeasonId));
        else if (state == "failed")
            query = query.Where(row => lastAttempts.Any(attempt => attempt.TeamSeasonId == row.Team.TeamSeasonId
                && !SavedStatuses.Contains(attempt.Status)
                && attempt.Status != DepthChartTargetStatuses.Pending && attempt.Status != DepthChartTargetStatuses.Processing));

        var total = await query.CountAsync(cancellationToken);
        var selected = await query.OrderByDescending(row => row.Year).ThenBy(row => EF.Functions.Collate(row.Team.Name, "C"))
            .ThenBy(row => row.Team.TeamSeasonId).Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(cancellationToken);
        if (selected.Length == 0) return new([], page, pageSize, total);

        var teamIds = selected.Select(row => row.Team.TeamSeasonId).ToArray();
        var charts = await (from chart in db.TeamDepthCharts.AsNoTracking()
            join source in db.SourceSnapshots.AsNoTracking() on chart.LastSuccessfulSnapshotId equals source.SnapshotId
            where teamIds.Contains(chart.TeamSeasonId)
            select new
            {
                chart.TeamSeasonId, chart.CurrentVersionId, source.FetchedAt, source.Provider, source.Url,
                PlayerCount = db.TeamDepthChartEntries.Where(e => e.VersionId == chart.CurrentVersionId)
                    .Select(e => e.PlayerId).Distinct().Count()
            }).ToDictionaryAsync(row => row.TeamSeasonId, cancellationToken);
        var attempts = await lastAttempts.Where(attempt => teamIds.Contains(attempt.TeamSeasonId))
            .ToDictionaryAsync(attempt => attempt.TeamSeasonId, cancellationToken);
        var rows = selected.Select(row =>
        {
            charts.TryGetValue(row.Team.TeamSeasonId, out var chart);
            attempts.TryGetValue(row.Team.TeamSeasonId, out var attempt);
            return new DepthChartTeamResponse(row.Team.TeamSeasonId, row.Year, row.Team.Name, row.Team.BrefCode,
                chart is not null, chart?.CurrentVersionId, chart?.PlayerCount ?? 0, chart?.FetchedAt,
                attempt is null ? null : Attempt(attempt), chart?.Provider ?? SourceProviders.BasketballReference, chart?.Url);
        }).ToArray();
        return new(rows, page, pageSize, total);
    }

    public async Task<DepthChartDetailResponse?> GetChartAsync(long teamSeasonId, long? versionId = null, CancellationToken cancellationToken = default)
    {
        var team = await db.TeamSeasons.AsNoTracking().SingleOrDefaultAsync(t => t.TeamSeasonId == teamSeasonId, cancellationToken);
        var current = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(c => c.TeamSeasonId == teamSeasonId, cancellationToken);
        if (team is null || current is null) return null;
        var selectedId = versionId ?? current.CurrentVersionId;
        var version = await db.TeamDepthChartVersions.AsNoTracking().SingleOrDefaultAsync(v => v.TeamSeasonId == teamSeasonId && v.VersionId == selectedId, cancellationToken);
        if (version is null) return null;
        var entries = await (from entry in db.TeamDepthChartEntries.AsNoTracking()
            join player in db.Players on entry.PlayerId equals player.PlayerId
            where entry.VersionId == selectedId
            select new DepthChartEntryResponse(entry.PositionCode, entry.SourceOrder, entry.PlayerId,
                player.BrefPlayerId, entry.SourcePlayerName, entry.PositionRaw, entry.MinutesPlayed,
                entry.PointsPerGame, entry.ReboundsPerGame, entry.AssistsPerGame, entry.WinShares, entry.SourceStatsRaw))
            .ToArrayAsync(cancellationToken);
        var year = await db.Seasons.Where(s => s.SeasonId == team.SeasonId).Select(s => s.EndYear).SingleAsync(cancellationToken);
        var source = await db.SourceSnapshots.AsNoTracking().SingleAsync(s => s.SnapshotId == version.SourceSnapshotId, cancellationToken);
        var latestSource = await db.SourceSnapshots.AsNoTracking().SingleAsync(s => s.SnapshotId == current.LastSuccessfulSnapshotId, cancellationToken);
        var positions = new[] { "PG", "SG", "SF", "PF", "C" };
        return new(await TeamResponseAsync(team, year, cancellationToken), Version(version, source),
            entries.OrderBy(e => Array.IndexOf(positions, e.PositionCode)).ThenBy(e => e.SourceOrder).ToArray(),
            JsonSerializer.Deserialize<DepthChartWarning[]>(version.WarningsJson) ?? [], Source(source), Source(latestSource));
    }

    public async Task<IReadOnlyList<DepthChartVersionResponse>?> GetVersionsAsync(long teamSeasonId, CancellationToken cancellationToken = default)
    {
        if (!await db.TeamSeasons.AnyAsync(t => t.TeamSeasonId == teamSeasonId, cancellationToken)) return null;
        var rows = await (from version in db.TeamDepthChartVersions.AsNoTracking()
            join source in db.SourceSnapshots.AsNoTracking() on version.SourceSnapshotId equals source.SnapshotId
            where version.TeamSeasonId == teamSeasonId
            orderby version.CreatedAt descending, version.VersionId descending
            select new { Version = version, Source = source }).ToArrayAsync(cancellationToken);
        return rows.Select(row => Version(row.Version, row.Source)).ToArray();
    }

    public async Task<IReadOnlyList<DepthChartRunResponse>> GetRunsAsync(int limit, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100) throw new ArgumentException("Limit must be between 1 and 100.");
        var runs = await db.ScrapeRuns.AsNoTracking().Where(r => r.JobType == ScrapeJobTypes.DepthCharts)
            .OrderByDescending(r => r.RunId).Take(limit).ToArrayAsync(cancellationToken);
        var summaries = await SummariesAsync(runs, cancellationToken);
        var ids = runs.Select(run => run.RunId).ToArray();
        var sources = await db.SourceSnapshots.AsNoTracking().Where(source => ids.Contains(source.RunId))
            .OrderBy(source => source.SnapshotId)
            .Select(source => new { source.RunId, Item = new DepthChartSourceResponse(source.SnapshotId, source.Url,
                source.FetchedAt, source.HttpStatus, source.ErrorText, source.Provider) }).ToArrayAsync(cancellationToken);
        var grouped = sources.ToLookup(source => source.RunId, source => source.Item);
        return summaries.Select(summary => FullRun(summary, grouped[summary.RunId].ToArray())).ToArray();
    }

    public async Task<DepthChartPage<DepthChartRunSummaryResponse>> GetRunSummariesAsync(int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        ValidatePage(page, pageSize);
        var query = db.ScrapeRuns.AsNoTracking().Where(run => run.JobType == ScrapeJobTypes.DepthCharts);
        var total = await query.CountAsync(cancellationToken);
        var runs = await query.OrderByDescending(run => run.RunId).Skip((page - 1) * pageSize).Take(pageSize)
            .ToArrayAsync(cancellationToken);
        return new(await SummariesAsync(runs, cancellationToken), page, pageSize, total);
    }

    public async Task<DepthChartRunSummaryResponse?> GetRunStatusAsync(long runId, CancellationToken cancellationToken = default)
    {
        var run = await db.ScrapeRuns.AsNoTracking().SingleOrDefaultAsync(r => r.RunId == runId
            && r.JobType == ScrapeJobTypes.DepthCharts, cancellationToken);
        return run is null ? null : (await SummariesAsync([run], cancellationToken)).Single();
    }

    public async Task<DepthChartRunResponse?> GetRunAsync(long runId, CancellationToken cancellationToken = default)
    {
        var summary = await GetRunStatusAsync(runId, cancellationToken);
        if (summary is null) return null;
        var sources = await db.SourceSnapshots.AsNoTracking().Where(source => source.RunId == runId)
            .OrderBy(source => source.SnapshotId)
            .Select(source => new DepthChartSourceResponse(source.SnapshotId, source.Url,
                source.FetchedAt, source.HttpStatus, source.ErrorText, source.Provider)).ToArrayAsync(cancellationToken);
        return FullRun(summary, sources);
    }

    private static DepthChartRunResponse FullRun(DepthChartRunSummaryResponse summary, IReadOnlyList<DepthChartSourceResponse> sources) =>
        new(summary.RunId, summary.JobType, summary.Status, summary.ParserVersion, summary.ForceRefresh,
            summary.ParentRunId, summary.StartedAt, summary.FinishedAt, summary.ErrorText, summary.Progress,
            summary.Seasons, sources, summary.Provider);

    private async Task<IReadOnlyList<DepthChartRunSummaryResponse>> SummariesAsync(IReadOnlyList<ScrapeRun> runs, CancellationToken ct)
    {
        if (runs.Count == 0) return [];
        var ids = runs.Select(run => run.RunId).ToArray();
        var seasonRows = await (from row in db.ScrapeRunSeasons.AsNoTracking()
            join season in db.Seasons on row.SeasonId equals season.SeasonId
            where ids.Contains(row.RunId) orderby season.EndYear
            select new { row.RunId, Item = new DepthChartDiscoveryResponse(season.EndYear, row.DiscoveryStatus,
                row.DiscoverySnapshotId, row.ValidatedTeamCount, row.CatalogSourceRunId, row.ErrorCode,
                row.ErrorText, row.StartedAt, row.FinishedAt) }).ToArrayAsync(ct);
        // Group in PostgreSQL; polling must not materialize every target row.
        var targetCounts = await db.ScrapeRunTeamSeasons.Where(target => ids.Contains(target.RunId))
            .GroupBy(target => new { target.RunId, target.Status })
            .Select(group => new { group.Key.RunId, group.Key.Status, Count = group.Count(),
                FirstTeamSeasonId = group.Min(target => target.TeamSeasonId) }).ToArrayAsync(ct);
        var seasons = seasonRows.ToLookup(row => row.RunId, row => row.Item);
        var targets = targetCounts.ToLookup(row => row.RunId);
        return runs.Select(run =>
        {
            var items = seasons[run.RunId].ToArray();
            var counts = targets[run.RunId].ToArray();
            var discovering = items.Any(item => item.DiscoveryStatus is SeasonDiscoveryStatuses.Pending or SeasonDiscoveryStatuses.Processing);
            var running = run.Status == ScrapeRunStatuses.Running;
            var total = counts.Sum(item => item.Count);
            int Count(string status) => counts.Where(item => item.Status == status).Sum(item => item.Count);
            var progress = new DepthChartProgress(items.Length, items.Count(item => DiscoverySaved(item.DiscoveryStatus)),
                items.Count(item => item.DiscoveryStatus is SeasonDiscoveryStatuses.Failed or SeasonDiscoveryStatuses.Interrupted or SeasonDiscoveryStatuses.Cancelled),
                items.FirstOrDefault(item => item.DiscoveryStatus == SeasonDiscoveryStatuses.Processing)?.SeasonEndYear,
                total, discovering ? null : total, Count(DepthChartTargetStatuses.Succeeded),
                Count(DepthChartTargetStatuses.Unchanged), Count(DepthChartTargetStatuses.AlreadySaved),
                counts.Where(item => !SavedStatuses.Contains(item.Status)
                    && item.Status is not (DepthChartTargetStatuses.Pending or DepthChartTargetStatuses.Processing)).Sum(item => item.Count),
                counts.FirstOrDefault(item => item.Status == DepthChartTargetStatuses.Processing)?.FirstTeamSeasonId,
                running ? discovering ? "discovery" : "charts" : "finished", running, running ? "running" : "finished");
            return new DepthChartRunSummaryResponse(run.RunId, run.JobType, run.Status, run.ParserVersion,
                run.ForceRefresh, run.ParentRunId, run.StartedAt, run.FinishedAt, run.ErrorText, progress, items, run.Provider);
        }).ToArray();
    }

    public async Task<DepthChartPage<DepthChartRunTeamResponse>?> GetRunTeamsAsync(long runId, string group,
        int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ValidatePage(page, pageSize);
        if (group is not ("all" or "saved" or "unsaved")) throw new ArgumentException("Group must be all, saved, or unsaved.");
        var selectedGroup = group;
        var run = await db.ScrapeRuns.SingleOrDefaultAsync(r => r.RunId == runId && r.JobType == ScrapeJobTypes.DepthCharts, cancellationToken);
        if (run is null) return null;
        var query = from target in db.ScrapeRunTeamSeasons.AsNoTracking()
            join team in db.TeamSeasons on target.TeamSeasonId equals team.TeamSeasonId
            join season in db.Seasons on team.SeasonId equals season.SeasonId
            where target.RunId == runId && (selectedGroup == "all" || (selectedGroup == "saved") == SavedStatuses.Contains(target.Status))
            orderby season.EndYear, team.Name, team.TeamSeasonId
            select new { Target = target, Team = team, Year = season.EndYear };
        var total = await query.CountAsync(cancellationToken);
        var selected = await query.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(cancellationToken);
        if (selected.Length == 0) return new([], page, pageSize, total);
        var teamIds = selected.Select(row => row.Team.TeamSeasonId).ToArray();
        var charts = await (from chart in db.TeamDepthCharts.AsNoTracking()
            join source in db.SourceSnapshots on chart.LastSuccessfulSnapshotId equals source.SnapshotId
            where teamIds.Contains(chart.TeamSeasonId)
            select new
            {
                chart.TeamSeasonId, chart.CurrentVersionId, source.FetchedAt, source.Provider, source.Url,
                PlayerCount = db.TeamDepthChartEntries.Where(entry => entry.VersionId == chart.CurrentVersionId)
                    .Select(entry => entry.PlayerId).Distinct().Count()
            }).ToDictionaryAsync(row => row.TeamSeasonId, cancellationToken);
        var attempts = await db.ScrapeRunTeamSeasons.AsNoTracking().Where(attempt => teamIds.Contains(attempt.TeamSeasonId)
            && !db.ScrapeRunTeamSeasons.Any(newer => newer.TeamSeasonId == attempt.TeamSeasonId && newer.RunId > attempt.RunId))
            .ToDictionaryAsync(attempt => attempt.TeamSeasonId, cancellationToken);
        var rows = new List<DepthChartRunTeamResponse>();
        foreach (var row in selected)
        {
            charts.TryGetValue(row.Team.TeamSeasonId, out var chart);
            attempts.TryGetValue(row.Team.TeamSeasonId, out var attempt);
            var team = new DepthChartTeamResponse(row.Team.TeamSeasonId, row.Year, row.Team.Name, row.Team.BrefCode,
                chart is not null, chart?.CurrentVersionId, chart?.PlayerCount ?? 0, chart?.FetchedAt,
                attempt is null ? null : Attempt(attempt), chart?.Provider ?? SourceProviders.BasketballReference, chart?.Url);
            // ESPN's catalog is parsed once and cached by EspnTeamAsync for all selected teams.
            string? sourceUrl = run.Provider == SourceProviders.Espn
                ? (await EspnTeamAsync(runId, row.Team.TeamSeasonId, cancellationToken)).SourceUrl
                : row.Team.BrefCode is null ? null : ChartUrl(row.Team.BrefCode, row.Year).AbsoluteUri;
            rows.Add(new(team, Attempt(row.Target), sourceUrl));
        }
        return new(rows, page, pageSize, total);
    }

    private async Task<DepthChartProgress> BuildProgressAsync(long runId, CancellationToken ct)
    {
        var run = await db.ScrapeRuns.AsNoTracking().SingleAsync(row => row.RunId == runId, ct);
        return (await SummariesAsync([run], ct)).Single().Progress;
    }

    private async Task<DepthChartTeamResponse> TeamResponseAsync(TeamSeason team, short year, CancellationToken ct)
    {
        var chart = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(c => c.TeamSeasonId == team.TeamSeasonId, ct);
        var last = await db.ScrapeRunTeamSeasons.AsNoTracking().Where(t => t.TeamSeasonId == team.TeamSeasonId)
            .OrderByDescending(t => t.RunId).FirstOrDefaultAsync(ct);
        int players = 0; SourceSnapshot? source = null;
        if (chart is not null)
        {
            players = await db.TeamDepthChartEntries.Where(e => e.VersionId == chart.CurrentVersionId).Select(e => e.PlayerId).Distinct().CountAsync(ct);
            source = await db.SourceSnapshots.SingleAsync(s => s.SnapshotId == chart.LastSuccessfulSnapshotId, ct);
        }
        return new(team.TeamSeasonId, year, team.Name, team.BrefCode, chart is not null,
            chart?.CurrentVersionId, players, source?.FetchedAt, last is null ? null : Attempt(last),
            source?.Provider ?? SourceProviders.BasketballReference, source?.Url);
    }
    private static DepthChartAttemptResponse Attempt(ScrapeRunTeamSeason target) => new(target.RunId, target.Status,
        target.Attempts, target.SourceSnapshotId, target.ResultVersionId, target.ErrorCode, target.ErrorText, target.StartedAt, target.FinishedAt);
    private static DepthChartDiscoveryResponse Discovery(ScrapeRunSeason row, short year) => new(year, row.DiscoveryStatus,
        row.DiscoverySnapshotId, row.ValidatedTeamCount, row.CatalogSourceRunId, row.ErrorCode, row.ErrorText, row.StartedAt, row.FinishedAt);
    private static DepthChartSourceResponse Source(SourceSnapshot snapshot) => new(snapshot.SnapshotId, snapshot.Url,
        snapshot.FetchedAt, snapshot.HttpStatus, snapshot.ErrorText, snapshot.Provider);
    private static DepthChartVersionResponse Version(TeamDepthChartVersion version, SourceSnapshot source) => new(version.VersionId, version.ParserVersion,
        version.ContentSha256, version.ChartKind, version.CreatedAt, version.SourceSnapshotId, source.Provider, source.Url, source.FetchedAt);
    private static void ValidatePage(int page, int pageSize)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 100) throw new ArgumentException("Page must be positive and page size must be between 1 and 100.");
    }
}
