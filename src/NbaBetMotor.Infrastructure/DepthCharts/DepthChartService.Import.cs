using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DepthCharts;

public sealed partial class DepthChartService
{
    private async Task DiscoverAsync(long runId, long seasonId, CancellationToken ct)
    {
        var season = await db.Seasons.AsNoTracking().SingleAsync(s => s.SeasonId == seasonId, ct);
        var tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == runId && s.SeasonId == seasonId, ct);
        tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Processing; tracking.StartedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        long? snapshotId = null;
        try
        {
            var url = CatalogUrl(season.EndYear);
            var captured = await sources.FetchAsync(new SourceCaptureContext(runId, chartParser.ParserVersion, ScrapeJobTypes.DepthCharts), url, ct);
            snapshotId = captured.Snapshot.SnapshotId;
            ValidateSnapshot(captured.Snapshot, runId, url);
            var parsed = catalogParser.Parse(ReadHtml(captured.Body), url, season.EndYear);
            tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == runId && s.SeasonId == seasonId, ct);
            if (parsed.Teams.Count == 0 || parsed.Teams.Select(t => t.BrefCode).Distinct(StringComparer.Ordinal).Count() != parsed.Teams.Count)
                throw new InvalidDataException("A complete catalog with unique team identities is required.");
            var codes = parsed.Teams.Select(p => p.BrefCode).ToArray();
            var allAnchors = await db.TeamSeasons.AsNoTracking().Where(t => codes.Contains(t.BrefCode)).ToArrayAsync(ct);
            // Resolve every franchise before publishing any new team or target.
            var teams = new List<TeamSeason>();
            foreach (var item in parsed.Teams)
            {
                var existing = allAnchors.SingleOrDefault(t => t.SeasonId == seasonId && t.BrefCode == item.BrefCode);
                var anchors = allAnchors.Where(t => t.BrefCode == item.BrefCode).Select(t => t.FranchiseId).Distinct().ToArray();
                if (anchors.Length != 1 || existing is not null && !string.Equals(existing.Name.Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Franchise identity is missing or ambiguous for {item.BrefCode}.");
                teams.Add(existing ?? new TeamSeason
                {
                    SeasonId = seasonId, FranchiseId = anchors[0], BrefCode = item.BrefCode,
                    Name = item.Name, SourceUrl = item.SourceUrl, Conference = item.Conference
                });
            }
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            foreach (var team in teams.Where(t => t.TeamSeasonId == 0)) db.TeamSeasons.Add(team);
            await db.SaveChangesAsync(ct);
            db.ScrapeRunTeamSeasons.AddRange(teams.Select(t => new ScrapeRunTeamSeason
            { RunId = runId, TeamSeasonId = t.TeamSeasonId }));
            tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Succeeded;
            tracking.DiscoverySnapshotId = snapshotId; tracking.ValidatedTeamCount = teams.Count;
            tracking.CatalogSha256 = parsed.ContentSha256; tracking.FinishedAt = clock.GetUtcNow();
            tracking.ErrorCode = null; tracking.ErrorText = null;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { db.ChangeTracker.Clear(); throw; }
        catch (Exception error)
        {
            db.ChangeTracker.Clear();
            tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == runId && s.SeasonId == seasonId, ct);
            tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Failed; tracking.DiscoverySnapshotId = snapshotId;
            tracking.FinishedAt = clock.GetUtcNow(); tracking.ErrorCode = ErrorCode(error); tracking.ErrorText = SafeError(error);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task ImportAsync(ScrapeRun run, long teamId, CancellationToken ct)
    {
        var tracking = await db.ScrapeRunTeamSeasons.AsTracking().SingleAsync(t => t.RunId == run.RunId && t.TeamSeasonId == teamId, ct);
        var team = await db.TeamSeasons.AsNoTracking().SingleAsync(t => t.TeamSeasonId == teamId, ct);
        var year = await db.Seasons.Where(s => s.SeasonId == team.SeasonId).Select(s => s.EndYear).SingleAsync(ct);
        var current = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(c => c.TeamSeasonId == teamId, ct);
        if (!run.ForceRefresh && current is not null && await db.TeamDepthChartVersions.AnyAsync(v => v.VersionId == current.CurrentVersionId && v.ParserVersion == chartParser.ParserVersion, ct))
        {
            tracking.Status = DepthChartTargetStatuses.AlreadySaved; tracking.ResultVersionId = current.CurrentVersionId;
            tracking.FinishedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct); return;
        }
        tracking.Status = DepthChartTargetStatuses.Processing; tracking.Attempts++;
        tracking.StartedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct);
        long? snapshotId = null;
        try
        {
            var url = ChartUrl(team.BrefCode, year);
            var captured = await sources.FetchAsync(new SourceCaptureContext(run.RunId, run.ParserVersion, ScrapeJobTypes.DepthCharts), url, ct);
            snapshotId = captured.Snapshot.SnapshotId;
            ValidateSnapshot(captured.Snapshot, run.RunId, url);
            var parsed = chartParser.Parse(ReadHtml(captured.Body), url, year, team.BrefCode!, team.Name);
            await PublishAsync(run.RunId, team, parsed, captured.Snapshot, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { db.ChangeTracker.Clear(); throw; }
        catch (Exception error)
        {
            db.ChangeTracker.Clear();
            tracking = await db.ScrapeRunTeamSeasons.AsTracking().SingleAsync(t => t.RunId == run.RunId && t.TeamSeasonId == teamId, ct);
            tracking.Status = error is DepthChartSourceException { Code: "source_unavailable" }
                ? DepthChartTargetStatuses.SourceUnavailable : DepthChartTargetStatuses.Failed;
            tracking.SourceSnapshotId = snapshotId; tracking.FinishedAt = clock.GetUtcNow();
            tracking.ErrorCode = ErrorCode(error); tracking.ErrorText = SafeError(error);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task PublishAsync(long runId, TeamSeason team, ParsedDepthChart parsed, SourceSnapshot snapshot, CancellationToken ct)
    {
        ValidateSnapshot(snapshot, runId, ChartUrl(team.BrefCode,
            await db.Seasons.Where(s => s.SeasonId == team.SeasonId).Select(s => s.EndYear).SingleAsync(ct)));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"depth-chart:team:" + team.TeamSeasonId}, 0))", ct);
        var target = await db.ScrapeRunTeamSeasons.AsTracking().SingleAsync(t => t.RunId == runId && t.TeamSeasonId == team.TeamSeasonId, ct);
        var current = (await db.TeamDepthCharts.FromSqlInterpolated($"SELECT * FROM nba.team_depth_charts WHERE team_season_id={team.TeamSeasonId} FOR UPDATE")
            .AsTracking().ToArrayAsync(ct)).SingleOrDefault();
        if (current is not null) await db.Entry(current).ReloadAsync(ct);
        if (await db.TeamDepthChartVersions.AnyAsync(v => v.TeamSeasonId == team.TeamSeasonId
            && db.SourceSnapshots.Any(s => s.SnapshotId == v.SourceSnapshotId && s.Provider == NbaBetMotor.Domain.Constants.SourceProviders.Espn), ct))
            throw new DepthChartSourceException("provider_policy", "This season's chart has transitioned to ESPN; Basketball Reference cannot replace it.");
        var version = await db.TeamDepthChartVersions.SingleOrDefaultAsync(v => v.TeamSeasonId == team.TeamSeasonId
            && v.ParserVersion == chartParser.ParserVersion && v.ContentSha256 == parsed.ContentSha256, ct);
        if (version is null)
        {
            // Resolve by source identity only. Existing player profile fields are never overwritten.
            var identities = parsed.Entries.Select(e => e.PlayerBrefId).Distinct().ToArray();
            var players = await db.Players.Where(p => p.BrefPlayerId != null && identities.Contains(p.BrefPlayerId)).ToDictionaryAsync(p => p.BrefPlayerId!, ct);
            foreach (var entry in parsed.Entries)
                if (!players.ContainsKey(entry.PlayerBrefId))
                {
                    var player = new Player
                    {
                        BrefPlayerId = entry.PlayerBrefId, FullName = entry.PlayerName,
                        SourceUrl = $"https://www.basketball-reference.com/players/{entry.PlayerBrefId[0]}/{entry.PlayerBrefId}.html"
                    };
                    players.Add(entry.PlayerBrefId, player); db.Players.Add(player);
                }
            version = new TeamDepthChartVersion
            {
                TeamSeasonId = team.TeamSeasonId, SourceSnapshotId = snapshot.SnapshotId,
                ParserVersion = chartParser.ParserVersion, ContentSha256 = parsed.ContentSha256,
                WarningsJson = JsonSerializer.Serialize(parsed.Warnings), CreatedAt = clock.GetUtcNow()
            };
            db.TeamDepthChartVersions.Add(version);
            await db.SaveChangesAsync(ct);
            db.TeamDepthChartEntries.AddRange(parsed.Entries.Select(e => new TeamDepthChartEntry
            {
                VersionId = version.VersionId, PositionCode = e.PositionCode, SourceOrder = e.SourceOrder,
                PlayerId = players[e.PlayerBrefId].PlayerId, SourcePlayerName = e.PlayerName, PositionRaw = e.PositionRaw,
                MinutesPlayed = e.MinutesPlayed, PointsPerGame = e.PointsPerGame, ReboundsPerGame = e.ReboundsPerGame,
                AssistsPerGame = e.AssistsPerGame, WinShares = e.WinShares, SourceStatsRaw = e.SourceStatsRaw
            }));
            await db.SaveChangesAsync(ct);
        }
        var unchanged = current?.CurrentVersionId == version.VersionId;
        if (current is null)
        {
            current = new TeamDepthChart { TeamSeasonId = team.TeamSeasonId, CreatedAt = clock.GetUtcNow() };
            db.TeamDepthCharts.Add(current);
        }
        current.CurrentVersionId = version.VersionId; current.LastSuccessfulSnapshotId = snapshot.SnapshotId;
        current.UpdatedAt = clock.GetUtcNow();
        target.Status = unchanged ? DepthChartTargetStatuses.Unchanged : DepthChartTargetStatuses.Succeeded;
        target.SourceSnapshotId = snapshot.SnapshotId; target.ResultVersionId = version.VersionId;
        target.ErrorCode = null; target.ErrorText = null; target.FinishedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static string ErrorCode(Exception error) => error switch
    {
        DepthChartSourceException source => source.Code,
        EspnIdentityValidationException or EspnIdentityConflictException => "identity_unresolved",
        InvalidDataException => "invalid_source", DbUpdateException => "persistence_error", _ => "processing_error"
    };
    private static string SafeError(Exception error) => error is InvalidDataException or DepthChartSourceException or EspnIdentityValidationException or EspnIdentityConflictException
        ? error.Message : $"Depth-chart processing failed ({error.GetType().Name}).";
}
