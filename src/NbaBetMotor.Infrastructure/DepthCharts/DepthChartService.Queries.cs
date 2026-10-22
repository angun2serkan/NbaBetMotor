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
        var eligibleSeasonIds = EligibleSeasonIds();
        var seasons = await db.Seasons.AsNoTracking().Where(s => eligibleSeasonIds.Contains(s.SeasonId))
            .OrderByDescending(s => s.EndYear).ToArrayAsync(cancellationToken);
        var result = new List<DepthChartCoverageResponse>();
        foreach (var season in seasons)
        {
            var boxTeams = await (from score in db.TeamBoxScores.IgnoreQueryFilters()
                join game in db.Games on score.GameId equals game.GameId
                where game.SeasonId == season.SeasonId && game.CountsTowardRegularSeason && score.ScopeNo == 0
                select score.TeamSeasonId).Distinct().CountAsync(cancellationToken);
            var knownCount = await db.TeamSeasons.CountAsync(t => t.SeasonId == season.SeasonId, cancellationToken);
            var discoveries = await db.ScrapeRunSeasons.AsNoTracking().Where(s => s.SeasonId == season.SeasonId)
                .OrderByDescending(s => s.RunId).ToArrayAsync(cancellationToken);
            var complete = discoveries.FirstOrDefault(s => s.DiscoveryStatus == SeasonDiscoveryStatuses.Succeeded);
            var latest = discoveries.FirstOrDefault();
            var chartIds = db.TeamDepthCharts.Select(c => c.TeamSeasonId);
            var chartCount = complete is null
                ? await db.TeamSeasons.CountAsync(t => t.SeasonId == season.SeasonId && chartIds.Contains(t.TeamSeasonId), cancellationToken)
                : await db.ScrapeRunTeamSeasons.CountAsync(t => t.RunId == complete.RunId
                    && db.TeamSeasons.Any(team => team.TeamSeasonId == t.TeamSeasonId && team.SeasonId == season.SeasonId)
                    && chartIds.Contains(t.TeamSeasonId), cancellationToken);
            result.Add(new(season.SeasonId, season.EndYear, season.Label, boxTeams, knownCount,
                complete is null ? "unknown" : "complete", complete?.DiscoverySnapshotId,
                complete?.FinishedAt, complete?.ValidatedTeamCount, chartCount,
                latest is null ? null : Discovery(latest, season.EndYear)));
        }
        return result;
    }

    public async Task<DepthChartPage<DepthChartTeamResponse>> GetTeamsAsync(short? seasonEndYear, string? team,
        string? state, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ValidatePage(page, pageSize);
        if (state is not (null or "" or "all" or "saved" or "missing" or "failed"))
            throw new ArgumentException("State must be all, saved, missing, or failed.");
        var eligibleSeasonIds = EligibleSeasonIds();
        var seasons = await db.Seasons.AsNoTracking().Where(s => eligibleSeasonIds.Contains(s.SeasonId)
            && (seasonEndYear == null || s.EndYear == seasonEndYear)).ToDictionaryAsync(s => s.SeasonId, cancellationToken);
        var ids = seasons.Keys.ToArray();
        var teams = await db.TeamSeasons.AsNoTracking().Where(t => ids.Contains(t.SeasonId)).ToArrayAsync(cancellationToken);
        // A completed catalog defines membership; until then known teams remain visible as incomplete coverage.
        var allowed = new HashSet<long>();
        foreach (var seasonId in ids)
        {
            var catalog = await db.ScrapeRunSeasons.AsNoTracking().Where(s => s.SeasonId == seasonId
                && s.DiscoveryStatus == SeasonDiscoveryStatuses.Succeeded).OrderByDescending(s => s.RunId).FirstOrDefaultAsync(cancellationToken);
            if (catalog is null) allowed.UnionWith(teams.Where(t => t.SeasonId == seasonId).Select(t => t.TeamSeasonId));
            else allowed.UnionWith(await db.ScrapeRunTeamSeasons.Where(t => t.RunId == catalog.RunId
                && db.TeamSeasons.Any(x => x.TeamSeasonId == t.TeamSeasonId && x.SeasonId == seasonId))
                .Select(t => t.TeamSeasonId).ToArrayAsync(cancellationToken));
        }
        var rows = new List<DepthChartTeamResponse>();
        foreach (var item in teams.Where(t => allowed.Contains(t.TeamSeasonId)
            && (string.IsNullOrWhiteSpace(team) || t.Name.Contains(team, StringComparison.OrdinalIgnoreCase)
                || t.BrefCode.Contains(team, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(t => seasons[t.SeasonId].EndYear).ThenBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.TeamSeasonId))
        {
            var row = await TeamResponseAsync(item, seasons[item.SeasonId].EndYear, cancellationToken);
            if (state == "saved" && !row.HasChart || state == "missing" && row.HasChart
                || state == "failed" && (row.LastAttempt is null || SavedStatuses.Contains(row.LastAttempt.Status)
                    || row.LastAttempt.Status is DepthChartTargetStatuses.Pending or DepthChartTargetStatuses.Processing)) continue;
            rows.Add(row);
        }
        return new(rows.Skip((page - 1) * pageSize).Take(pageSize).ToArray(), page, pageSize, rows.Count);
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
        return new(await TeamResponseAsync(team, year, cancellationToken), Version(version),
            entries.OrderBy(e => Array.IndexOf(positions, e.PositionCode)).ThenBy(e => e.SourceOrder).ToArray(),
            JsonSerializer.Deserialize<DepthChartWarning[]>(version.WarningsJson) ?? [], Source(source), Source(latestSource));
    }

    public async Task<IReadOnlyList<DepthChartVersionResponse>?> GetVersionsAsync(long teamSeasonId, CancellationToken cancellationToken = default)
    {
        if (!await db.TeamSeasons.AnyAsync(t => t.TeamSeasonId == teamSeasonId, cancellationToken)) return null;
        return (await db.TeamDepthChartVersions.AsNoTracking().Where(v => v.TeamSeasonId == teamSeasonId)
            .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.VersionId).ToArrayAsync(cancellationToken)).Select(Version).ToArray();
    }

    public async Task<IReadOnlyList<DepthChartRunResponse>> GetRunsAsync(int limit, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100) throw new ArgumentException("Limit must be between 1 and 100.");
        var ids = await db.ScrapeRuns.Where(r => r.JobType == ScrapeJobTypes.DepthCharts).OrderByDescending(r => r.RunId)
            .Take(limit).Select(r => r.RunId).ToArrayAsync(cancellationToken);
        var rows = new List<DepthChartRunResponse>();
        foreach (var id in ids) if (await GetRunAsync(id, cancellationToken) is { } row) rows.Add(row);
        return rows;
    }

    public async Task<DepthChartRunResponse?> GetRunAsync(long runId, CancellationToken cancellationToken = default)
    {
        var run = await db.ScrapeRuns.AsNoTracking().SingleOrDefaultAsync(r => r.RunId == runId && r.JobType == ScrapeJobTypes.DepthCharts, cancellationToken);
        if (run is null) return null;
        var seasons = await (from row in db.ScrapeRunSeasons.AsNoTracking()
            join season in db.Seasons on row.SeasonId equals season.SeasonId
            where row.RunId == runId orderby season.EndYear select new { Row = row, Year = season.EndYear }).ToArrayAsync(cancellationToken);
        var snapshots = await db.SourceSnapshots.AsNoTracking().Where(s => s.RunId == runId)
            .OrderBy(s => s.SnapshotId).ToArrayAsync(cancellationToken);
        return new(run.RunId, run.JobType, run.Status, run.ParserVersion, run.ForceRefresh, run.ParentRunId,
            run.StartedAt, run.FinishedAt, run.ErrorText, await BuildProgressAsync(runId, cancellationToken),
            seasons.Select(s => Discovery(s.Row, s.Year)).ToArray(), snapshots.Select(Source).ToArray());
    }

    public async Task<DepthChartPage<DepthChartRunTeamResponse>?> GetRunTeamsAsync(long runId, string group,
        int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ValidatePage(page, pageSize);
        if (group is not ("all" or "saved" or "unsaved")) throw new ArgumentException("Group must be all, saved, or unsaved.");
        var selectedGroup = group;
        if (!await db.ScrapeRuns.AnyAsync(r => r.RunId == runId && r.JobType == ScrapeJobTypes.DepthCharts, cancellationToken)) return null;
        var query = from target in db.ScrapeRunTeamSeasons.AsNoTracking()
            join team in db.TeamSeasons on target.TeamSeasonId equals team.TeamSeasonId
            join season in db.Seasons on team.SeasonId equals season.SeasonId
            where target.RunId == runId && (selectedGroup == "all" || (selectedGroup == "saved") == SavedStatuses.Contains(target.Status))
            orderby season.EndYear, team.Name, team.TeamSeasonId
            select new { Target = target, Team = team, Year = season.EndYear };
        var total = await query.CountAsync(cancellationToken);
        var selected = await query.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(cancellationToken);
        var rows = new List<DepthChartRunTeamResponse>();
        foreach (var row in selected)
            rows.Add(new(await TeamResponseAsync(row.Team, row.Year, cancellationToken), Attempt(row.Target), ChartUrl(row.Team.BrefCode, row.Year).AbsoluteUri));
        return new(rows, page, pageSize, total);
    }

    private async Task<DepthChartProgress> BuildProgressAsync(long runId, CancellationToken ct)
    {
        var run = await db.ScrapeRuns.AsNoTracking().SingleAsync(r => r.RunId == runId, ct);
        var seasons = await (from row in db.ScrapeRunSeasons.AsNoTracking()
            join season in db.Seasons on row.SeasonId equals season.SeasonId
            where row.RunId == runId select new { Row = row, Year = season.EndYear }).ToArrayAsync(ct);
        var targets = await db.ScrapeRunTeamSeasons.AsNoTracking().Where(t => t.RunId == runId).ToArrayAsync(ct);
        var discovering = seasons.Any(s => s.Row.DiscoveryStatus is SeasonDiscoveryStatuses.Pending or SeasonDiscoveryStatuses.Processing);
        var running = run.Status == ScrapeRunStatuses.Running;
        return new(seasons.Length, seasons.Count(s => DiscoverySaved(s.Row.DiscoveryStatus)),
            seasons.Count(s => s.Row.DiscoveryStatus is SeasonDiscoveryStatuses.Failed or SeasonDiscoveryStatuses.Interrupted or SeasonDiscoveryStatuses.Cancelled),
            seasons.FirstOrDefault(s => s.Row.DiscoveryStatus == SeasonDiscoveryStatuses.Processing)?.Year,
            targets.Length, discovering ? null : targets.Length,
            targets.Count(t => t.Status == DepthChartTargetStatuses.Succeeded),
            targets.Count(t => t.Status == DepthChartTargetStatuses.Unchanged),
            targets.Count(t => t.Status == DepthChartTargetStatuses.AlreadySaved),
            targets.Count(t => !SavedStatuses.Contains(t.Status) && t.Status is not (DepthChartTargetStatuses.Pending or DepthChartTargetStatuses.Processing)),
            targets.FirstOrDefault(t => t.Status == DepthChartTargetStatuses.Processing)?.TeamSeasonId,
            running ? discovering ? "discovery" : "charts" : "finished", running, running ? "running" : "finished");
    }

    private async Task<DepthChartTeamResponse> TeamResponseAsync(TeamSeason team, short year, CancellationToken ct)
    {
        var chart = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(c => c.TeamSeasonId == team.TeamSeasonId, ct);
        var last = await db.ScrapeRunTeamSeasons.AsNoTracking().Where(t => t.TeamSeasonId == team.TeamSeasonId)
            .OrderByDescending(t => t.RunId).FirstOrDefaultAsync(ct);
        int players = 0; DateTimeOffset? fetched = null;
        if (chart is not null)
        {
            players = await db.TeamDepthChartEntries.Where(e => e.VersionId == chart.CurrentVersionId).Select(e => e.PlayerId).Distinct().CountAsync(ct);
            fetched = await db.SourceSnapshots.Where(s => s.SnapshotId == chart.LastSuccessfulSnapshotId).Select(s => (DateTimeOffset?)s.FetchedAt).SingleAsync(ct);
        }
        return new(team.TeamSeasonId, year, team.Name, team.BrefCode, chart is not null,
            chart?.CurrentVersionId, players, fetched, last is null ? null : Attempt(last));
    }
    private static DepthChartAttemptResponse Attempt(ScrapeRunTeamSeason target) => new(target.RunId, target.Status,
        target.Attempts, target.SourceSnapshotId, target.ResultVersionId, target.ErrorCode, target.ErrorText, target.StartedAt, target.FinishedAt);
    private static DepthChartDiscoveryResponse Discovery(ScrapeRunSeason row, short year) => new(year, row.DiscoveryStatus,
        row.DiscoverySnapshotId, row.ValidatedTeamCount, row.CatalogSourceRunId, row.ErrorCode, row.ErrorText, row.StartedAt, row.FinishedAt);
    private static DepthChartSourceResponse Source(SourceSnapshot snapshot) => new(snapshot.SnapshotId, snapshot.Url,
        snapshot.FetchedAt, snapshot.HttpStatus, snapshot.ErrorText);
    private static DepthChartVersionResponse Version(TeamDepthChartVersion version) => new(version.VersionId, version.ParserVersion,
        version.ContentSha256, version.ChartKind, version.CreatedAt, version.SourceSnapshotId);
    private static void ValidatePage(int page, int pageSize)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 100) throw new ArgumentException("Page must be positive and page size must be between 1 and 100.");
    }
}
