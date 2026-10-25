using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.DepthCharts.Espn;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.Scraping.Espn;

namespace NbaBetMotor.Infrastructure.DepthCharts;

public sealed partial class DepthChartService
{
    private readonly Dictionary<long, ParsedEspnCatalogTeam> _espnTeams = [];
    private IEspnDepthChartParser EspnParser => espnParser ?? throw new InvalidOperationException("ESPN parser is not configured.");
    private IEspnIdentityService EspnIdentities => espnIdentities ?? throw new InvalidOperationException("ESPN identity service is not configured.");

    private async Task DiscoverEspnAsync(ScrapeRun run, long seasonId, CancellationToken ct)
    {
        var season = await db.Seasons.SingleAsync(s => s.SeasonId == seasonId, ct);
        if (season.EndYear != 2027) throw new InvalidDataException("ESPN cannot update a historical season.");
        var tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == run.RunId && s.SeasonId == seasonId, ct);
        tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Processing; tracking.StartedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        long? snapshotId = null;
        try
        {
            var url = EspnSourceAddress.CatalogSeed;
            var captured = await sources.FetchAsync(new SourceCaptureContext(run.RunId, run.ParserVersion,
                ScrapeJobTypes.DepthCharts, SourceProviders.Espn), url, ct);
            snapshotId = captured.Snapshot.SnapshotId;
            ValidateSnapshot(captured.Snapshot, run.RunId, url);
            var catalog = EspnParser.ParseCatalog(ReadHtml(captured.Body), url, season.EndYear);
            if (catalog.Teams.Count != 30 || catalog.Teams.Select(t => t.EspnTeamId).Distinct().Count() != 30)
                throw new InvalidDataException("A complete ESPN catalog of 30 unique NBA teams is required.");
            var bindings = new List<(ParsedEspnCatalogTeam Team, long TeamSeasonId)>();
            foreach (var item in catalog.Teams)
            {
                var report = await EspnIdentities.InspectAsync(2027, Identity(item), [], ct);
                if (report.TeamSeasonId is not { } teamId)
                    throw new DepthChartSourceException("identity_unresolved", $"ESPN team identity is missing or ambiguous for {item.Name}.");
                bindings.Add((item, teamId));
            }
            if (bindings.Select(t => t.TeamSeasonId).Distinct().Count() != 30)
                throw new InvalidDataException("ESPN catalog teams must map to 30 distinct canonical season teams.");
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            foreach (var binding in bindings)
                await EspnIdentities.BindAsync(2027, Identity(binding.Team), [],
                    new(binding.TeamSeasonId, [], "ESPN catalog: unique canonical team name and verified abbreviation match."), ct);
            tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == run.RunId && s.SeasonId == seasonId, ct);
            db.ScrapeRunTeamSeasons.AddRange(bindings.Select(x => new ScrapeRunTeamSeason
                { RunId = run.RunId, TeamSeasonId = x.TeamSeasonId }));
            tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Succeeded;
            tracking.DiscoverySnapshotId = snapshotId; tracking.ValidatedTeamCount = bindings.Count;
            tracking.CatalogSha256 = catalog.ContentSha256; tracking.FinishedAt = clock.GetUtcNow();
            tracking.ErrorCode = null; tracking.ErrorText = null;
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            foreach (var binding in bindings) _espnTeams[binding.TeamSeasonId] = binding.Team;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { db.ChangeTracker.Clear(); throw; }
        catch (Exception error)
        {
            db.ChangeTracker.Clear();
            tracking = await db.ScrapeRunSeasons.AsTracking().SingleAsync(s => s.RunId == run.RunId && s.SeasonId == seasonId, ct);
            tracking.DiscoveryStatus = SeasonDiscoveryStatuses.Failed; tracking.DiscoverySnapshotId = snapshotId;
            tracking.FinishedAt = clock.GetUtcNow(); tracking.ErrorCode = ErrorCode(error); tracking.ErrorText = SafeError(error);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<ParsedEspnCatalogTeam> EspnTeamAsync(long runId, long teamId, CancellationToken ct)
    {
        if (_espnTeams.TryGetValue(teamId, out var known)) return known;
        var seasonId = await db.TeamSeasons.Where(t => t.TeamSeasonId == teamId).Select(t => t.SeasonId).SingleAsync(ct);
        var discovery = await db.ScrapeRunSeasons.SingleAsync(s => s.RunId == runId && s.SeasonId == seasonId, ct);
        var snapshot = await db.SourceSnapshots.SingleAsync(s => s.SnapshotId == discovery.DiscoverySnapshotId, ct);
        var body = await ReadEspnEvidenceAsync(snapshot, ct);
        var catalog = EspnParser.ParseCatalog(ReadHtml(body), new Uri(snapshot.Url), 2027);
        var ids = catalog.Teams.Select(t => t.EspnTeamId).ToArray();
        var aliases = await db.TeamSeasonExternalIds.Where(x => x.Provider == SourceProviders.Espn
            && x.SeasonId == seasonId && ids.Contains(x.ExternalId)).ToArrayAsync(ct);
        foreach (var alias in aliases) _espnTeams[alias.TeamSeasonId] = catalog.Teams.Single(t => t.EspnTeamId == alias.ExternalId);
        return _espnTeams.TryGetValue(teamId, out known) ? known
            : throw new DepthChartSourceException("identity_unresolved", "The ESPN team has no verified catalog identity.");
    }

    private async Task ImportEspnAsync(ScrapeRun run, long teamId, CancellationToken ct)
    {
        var tracking = await db.ScrapeRunTeamSeasons.AsTracking().SingleAsync(t => t.RunId == run.RunId && t.TeamSeasonId == teamId, ct);
        var team = await db.TeamSeasons.SingleAsync(t => t.TeamSeasonId == teamId, ct);
        var year = await db.Seasons.Where(s => s.SeasonId == team.SeasonId).Select(s => s.EndYear).SingleAsync(ct);
        if (year != 2027) throw new InvalidDataException("ESPN cannot update a historical season.");
        var current = await db.TeamDepthCharts.SingleOrDefaultAsync(c => c.TeamSeasonId == teamId, ct);
        if (!run.ForceRefresh && current is not null && await db.TeamDepthChartVersions.AnyAsync(v => v.VersionId == current.CurrentVersionId
            && v.ParserVersion == run.ParserVersion && db.SourceSnapshots.Any(s => s.SnapshotId == v.SourceSnapshotId && s.Provider == SourceProviders.Espn), ct))
        {
            tracking.Status = DepthChartTargetStatuses.AlreadySaved; tracking.ResultVersionId = current.CurrentVersionId;
            tracking.FinishedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct); return;
        }
        tracking.Status = DepthChartTargetStatuses.Processing; tracking.Attempts++; tracking.StartedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        long? snapshotId = null;
        try
        {
            var sourceTeam = await EspnTeamAsync(run.RunId, teamId, ct);
            var url = new Uri(sourceTeam.SourceUrl);
            var captured = await sources.FetchAsync(new SourceCaptureContext(run.RunId, run.ParserVersion,
                ScrapeJobTypes.DepthCharts, SourceProviders.Espn), url, ct);
            snapshotId = captured.Snapshot.SnapshotId;
            ValidateSnapshot(captured.Snapshot, run.RunId, url);
            var parsed = EspnParser.Parse(ReadHtml(captured.Body), url, year, sourceTeam.EspnTeamId, sourceTeam.Name);
            var identities = await EspnIdentities.InspectAsync(year, Identity(sourceTeam), Players(parsed), ct);
            if (!identities.IsResolved || identities.TeamSeasonId != teamId)
                throw new DepthChartSourceException("identity_unresolved", "ESPN oyuncu kimlikleri doğrulama bekliyor. Kaynak kaydedildi; eşleştirmeleri tamamlayıp bu takımı yeniden deneyin.");
            await PublishEspnAsync(run, team, parsed, identities, captured.Snapshot, ct);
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

    private async Task PublishEspnAsync(ScrapeRun run, TeamSeason team, ParsedEspnDepthChart parsed,
        EspnIdentityReport identities, SourceSnapshot snapshot, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"depth-chart:team:" + team.TeamSeasonId}, 0))", ct);
        var current = (await db.TeamDepthCharts.FromSqlInterpolated($"SELECT * FROM nba.team_depth_charts WHERE team_season_id={team.TeamSeasonId} FOR UPDATE")
            .AsTracking().ToArrayAsync(ct)).SingleOrDefault();
        if (current is not null) await db.Entry(current).ReloadAsync(ct);
        // This is a one-time transition, determined from immutable history rather than a transient head.
        var firstEspnVersion = !await db.TeamDepthChartVersions.AnyAsync(v => v.TeamSeasonId == team.TeamSeasonId
            && db.SourceSnapshots.Any(s => s.SnapshotId == v.SourceSnapshotId && s.Provider == SourceProviders.Espn), ct);
        var version = await db.TeamDepthChartVersions.SingleOrDefaultAsync(v => v.TeamSeasonId == team.TeamSeasonId
            && v.ParserVersion == run.ParserVersion && v.ContentSha256 == parsed.ContentSha256, ct);
        if (version is null)
        {
            version = new TeamDepthChartVersion { TeamSeasonId = team.TeamSeasonId, SourceSnapshotId = snapshot.SnapshotId,
                ParserVersion = run.ParserVersion, ContentSha256 = parsed.ContentSha256,
                ChartKind = DepthChartKinds.CurrentSnapshot, CreatedAt = clock.GetUtcNow() };
            db.TeamDepthChartVersions.Add(version); await db.SaveChangesAsync(ct);
            var playerIds = identities.Players.ToDictionary(x => x.EspnAthleteId, x => x.PlayerId!.Value);
            db.TeamDepthChartEntries.AddRange(parsed.Entries.Select(e => new TeamDepthChartEntry
            {
                VersionId = version.VersionId, PositionCode = e.PositionCode, SourceOrder = e.SourceOrder,
                PlayerId = playerIds[e.EspnAthleteId], SourcePlayerName = e.PlayerName, PositionRaw = e.PositionCode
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
        current.UpdatedAt = clock.GetUtcNow(); await db.SaveChangesAsync(ct);
        if (firstEspnVersion)
        {
            var revision = new TeamDepthChartLayoutRevision { TeamSeasonId = team.TeamSeasonId,
                BaseSourceVersionId = version.VersionId, ParentRevisionId = current.CurrentLayoutRevisionId,
                Kind = DepthChartLayoutKinds.Reset, CreatedAt = clock.GetUtcNow() };
            db.TeamDepthChartLayoutRevisions.Add(revision); await db.SaveChangesAsync(ct);
            current.CurrentLayoutRevisionId = revision.RevisionId;
        }
        var target = await db.ScrapeRunTeamSeasons.AsTracking().SingleAsync(t => t.RunId == run.RunId && t.TeamSeasonId == team.TeamSeasonId, ct);
        target.Status = unchanged ? DepthChartTargetStatuses.Unchanged : DepthChartTargetStatuses.Succeeded;
        target.SourceSnapshotId = snapshot.SnapshotId; target.ResultVersionId = version.VersionId;
        target.ErrorCode = null; target.ErrorText = null; target.FinishedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    internal static async Task<byte[]> ReadEspnEvidenceAsync(SourceSnapshot snapshot, CancellationToken ct)
    {
        if (snapshot.Provider != SourceProviders.Espn || snapshot.HttpStatus != 200 || snapshot.ErrorText is not null
            || string.IsNullOrWhiteSpace(snapshot.RawHtmlPath) || string.IsNullOrWhiteSpace(snapshot.BodySha256))
            throw new InvalidDataException("A successful saved ESPN source document is required.");
        byte[] body;
        try { body = await File.ReadAllBytesAsync(snapshot.RawHtmlPath, ct); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw new InvalidDataException("Stored ESPN source evidence could not be read.", error); }
        if (body.Length is 0 or > 10 * 1024 * 1024
            || Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant() != snapshot.BodySha256)
            throw new InvalidDataException("Stored ESPN source evidence is missing or has changed.");
        return body;
    }

    internal static EspnTeamIdentity Identity(ParsedEspnCatalogTeam team) => new(team.EspnTeamId, team.Code, team.Name);
    internal static IReadOnlyList<EspnPlayerIdentity> Players(ParsedEspnDepthChart chart) => chart.Entries
        .GroupBy(e => e.EspnAthleteId).Select(g => new EspnPlayerIdentity(g.Key, g.First().PlayerName)).ToArray();
}
