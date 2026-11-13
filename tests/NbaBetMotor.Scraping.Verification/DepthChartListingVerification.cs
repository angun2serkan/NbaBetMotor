using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DepthCharts;
using NbaBetMotor.Infrastructure.Scraping.Parsing;
using Npgsql;

internal static class DepthChartListingVerification
{
    private const string Marker = "Depth listing fixture";

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Depth-chart listing verification requires an isolated database.");
        var name = "nba_scrape_workflow_test_depth_list_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var probe = new ListingProbe();
            var readProbe = new DepthChartReadPerformanceVerification.Probe();
            var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(settings.ConnectionString,
                postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"))
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).AddInterceptors(probe, readProbe);
            NbaDbContextOptions.AddDomainMappings(options);
            await using var db = new NbaDbContext(options.Options);
            await db.Database.MigrateAsync();
            var seed = await SeedAsync(db);
            db.ChangeTracker.Clear();
            var service = new DepthChartService(db, new NoSource(), new TeamCatalogHtmlParser(), new DepthChartHtmlParser(), TimeProvider.System);

            var first = await service.GetTeamsAsync(null, Marker, null, 1, 25);
            var second = await service.GetTeamsAsync(null, Marker, "all", 2, 25);
            var third = await service.GetTeamsAsync(null, Marker, "all", 3, 25);
            var expected = seed.Included.OrderByDescending(t => t.SeasonId == seed.FallbackSeasonId ? 1979 : 1978)
                .ThenBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.TeamSeasonId).Select(t => t.TeamSeasonId).ToArray();
            Check(first.Total == 63 && second.Total == 63 && third.Total == 63
                && first.Items.Count == 25 && second.Items.Count == 25 && third.Items.Count == 13
                && first.Items.Concat(second.Items).Concat(third.Items).Select(t => t.TeamSeasonId).SequenceEqual(expected),
                "SQL pagination changed complete-catalog membership, fallback teams, total count or deterministic ordering.");
            var full = await service.GetTeamsAsync(1978, null, "all", 1, 100);
            Check(full.Total == 60 && full.Items.All(t => seed.CatalogTeams.Take(60).Any(x => x.TeamSeasonId == t.TeamSeasonId)),
                "A newer failed/reused discovery or an older full catalog changed latest successful catalog membership.");
            Check((await service.GetTeamsAsync(1979, null, null, 1, 100)).Total == 3
                && (await service.GetTeamsAsync(1980, null, null, 1, 100)).Total == 0,
                "Unknown-catalog fallback or exclusion of a season without box scores changed.");
            var saved = await service.GetTeamsAsync(1978, null, "saved", 1, 100);
            var missing = await service.GetTeamsAsync(1978, null, "missing", 1, 100);
            var failed = await service.GetTeamsAsync(1978, null, "failed", 1, 100);
            Check(saved.Total == 30 && missing.Total == 30 && saved.Items.All(t => t.HasChart) && missing.Items.All(t => !t.HasChart),
                "Saved/missing filters ran after pagination or ignored catalog membership.");
            var expectedFailures = seed.CatalogTeams.Skip(3).Take(4).Select(t => t.TeamSeasonId).Order().ToArray();
            Check(failed.Total == 4 && failed.Items.Select(t => t.TeamSeasonId).Order().SequenceEqual(expectedFailures)
                && failed.Items.Count(t => t.HasChart) == 2,
                "Failed filtering used an old failure, included a pending/processing latest attempt, or hid preserved successful charts.");
            var firstTeam = full.Items.Single(t => t.TeamSeasonId == seed.CatalogTeams[0].TeamSeasonId);
            Check(firstTeam.PlayerCount == 2 && firstTeam.LastSuccessfulFetchedAt == seed.SourceFetchedAt
                && firstTeam.LastAttempt is { Status: DepthChartTargetStatuses.AlreadySaved },
                "Batched metadata lost distinct-player counting, source time or the newest attempt.");
            var emptyChart = full.Items.Single(t => t.TeamSeasonId == seed.CatalogTeams[2].TeamSeasonId);
            Check(emptyChart.HasChart && emptyChart.PlayerCount == 0 && emptyChart.LastAttempt?.Status == DepthChartTargetStatuses.Processing,
                "A published empty chart or a processing latest attempt lost its metadata.");
            foreach (var search in new[] { "%", "_", "\\", "LiTeRaL" })
                Check((await service.GetTeamsAsync(1978, search, null, 1, 25)).Total == 1,
                    "Case-insensitive substring search treated a literal character as a SQL wildcard.");

            probe.Start();
            var one = await service.GetTeamsAsync(null, Marker, null, 1, 1);
            var narrowQueryCount = probe.Commands.Count;
            Check(one.Items.Count == 1 && probe.TeamCount == 1 && probe.AttemptCount <= 1,
                "A one-row page materialized off-page team metadata.");
            probe.Start();
            var bounded = await service.GetTeamsAsync(null, Marker, null, 2, 25);
            Check(bounded.Items.Count == 25 && probe.TeamCount == 25 && probe.AttemptCount <= 25
                && probe.Commands.Count == narrowQueryCount && probe.Commands.Count <= 4
                && probe.Commands.Any(sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
                    && sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)),
                "Listing performed N+1 queries, loaded off-page teams, or paged outside PostgreSQL.");
            probe.Start();
            var beyond = await service.GetTeamsAsync(1978, null, null, 1000, 25);
            Check(beyond.Total == 60 && beyond.Items.Count == 0 && probe.Commands.Count == 2
                && probe.TeamCount == 0 && probe.AttemptCount == 0,
                "An empty page lost its total or queried metadata for off-page teams.");
            probe.Stop();
            await RejectAsync(() => service.GetTeamsAsync(null, null, null, 0, 25));
            await RejectAsync(() => service.GetTeamsAsync(null, null, null, 1, 101));
            await RejectAsync(() => service.GetTeamsAsync(null, null, "unknown", 1, 25));
            await DepthChartReadPerformanceVerification.RunAsync(db, service, readProbe);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Depth-chart listing verification passed: SQL count/filter/order/paging, latest catalog and attempt semantics, literal search, bounded metadata and constant query count.");
    }

    private static async Task<Seed> SeedAsync(NbaDbContext db)
    {
        var catalogSeason = new Season { StartYear = 1977, EndYear = 1978, Label = "1977-78" };
        var fallbackSeason = new Season { StartYear = 1978, EndYear = 1979, Label = "1978-79" };
        var ineligibleSeason = new Season { StartYear = 1979, EndYear = 1980, Label = "1979-80" };
        db.AddRange(catalogSeason, fallbackSeason, ineligibleSeason);
        var franchises = Enumerable.Range(0, 69).Select(i => new Franchise { Name = $"{Marker} franchise {i:00}" }).ToArray();
        db.AddRange(franchises);
        var players = new[] { new Player { BrefPlayerId = "depthlist01", FullName = "List player one" },
            new Player { BrefPlayerId = "depthlist02", FullName = "List player two" } };
        db.AddRange(players);
        await db.SaveChangesAsync();
        var teams = Enumerable.Range(0, 69).Select(i => new TeamSeason
        {
            SeasonId = i < 64 ? catalogSeason.SeasonId : i < 67 ? fallbackSeason.SeasonId : ineligibleSeason.SeasonId,
            FranchiseId = franchises[i].FranchiseId, BrefCode = $"L{i:00}",
            Name = i == 0 ? Marker + " %_\\ literal" : i is 1 or 2 ? Marker + " Same" : $"{Marker} {i:00}"
        }).ToArray();
        db.AddRange(teams);
        await db.SaveChangesAsync();
        async Task<ScrapeRun> RunAsync(string type = ScrapeJobTypes.DepthCharts)
        {
            var run = new ScrapeRun { JobType = type, Mode = ScrapeRunModes.Manual, ParserVersion = "listing-fixture", Status = ScrapeRunStatuses.Succeeded };
            db.Add(run); await db.SaveChangesAsync(); return run;
        }
        async Task<SourceSnapshot> SourceAsync(long runId)
        {
            var source = new SourceSnapshot { RunId = runId, Url = "https://www.basketball-reference.com/listing-fixture",
                ParserVersion = "listing-fixture", FetchedAt = new DateTimeOffset(2026, 10, 21, 12, 30, 0, TimeSpan.Zero) };
            db.Add(source); await db.SaveChangesAsync(); return source;
        }
        var seedRun = await RunAsync(ScrapeJobTypes.BoxScores);
        var seedSource = await SourceAsync(seedRun.RunId);
        foreach (var item in new[] { (Season: catalogSeason, Team: teams[0]), (Season: fallbackSeason, Team: teams[64]) })
        {
            var game = new Game { SeasonId = item.Season.SeasonId, GameDate = new DateOnly(item.Season.EndYear, 1, 1),
                GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
            db.Add(game); await db.SaveChangesAsync();
            db.AddRange(new GameScope { GameId = game.GameId, ScopeNo = 0 },
                new GameTeam { GameId = game.GameId, SeasonId = item.Season.SeasonId, TeamSeasonId = item.Team.TeamSeasonId, Side = "home" });
            await db.SaveChangesAsync();
            db.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = item.Team.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = seedSource.SnapshotId });
            await db.SaveChangesAsync();
        }
        var oldCatalog = await RunAsync();
        var oldSource = await SourceAsync(oldCatalog.RunId);
        var versions = new Dictionary<long, TeamDepthChartVersion>();
        foreach (var item in teams.Take(64).Where((_, i) => i % 2 == 0))
        {
            var version = new TeamDepthChartVersion { TeamSeasonId = item.TeamSeasonId, SourceSnapshotId = oldSource.SnapshotId,
                ParserVersion = "listing-fixture", ContentSha256 = new string('a', 64) };
            versions[item.TeamSeasonId] = version; db.Add(version);
        }
        await db.SaveChangesAsync();
        db.AddRange(versions.Values.Select(v => new TeamDepthChart { TeamSeasonId = v.TeamSeasonId,
            CurrentVersionId = v.VersionId, LastSuccessfulSnapshotId = oldSource.SnapshotId }));
        var firstVersion = versions[teams[0].TeamSeasonId].VersionId;
        db.AddRange(new TeamDepthChartEntry { VersionId = firstVersion, PositionCode = "PG", SourceOrder = 1,
                PlayerId = players[0].PlayerId, SourcePlayerName = "One", PositionRaw = "PG" },
            new TeamDepthChartEntry { VersionId = firstVersion, PositionCode = "SG", SourceOrder = 1,
                PlayerId = players[0].PlayerId, SourcePlayerName = "One", PositionRaw = "SG" },
            new TeamDepthChartEntry { VersionId = firstVersion, PositionCode = "C", SourceOrder = 1,
                PlayerId = players[1].PlayerId, SourcePlayerName = "Two", PositionRaw = "C" });
        void Catalog(ScrapeRun run, SourceSnapshot source, int count)
        {
            db.Add(new ScrapeRunSeason { RunId = run.RunId, SeasonId = catalogSeason.SeasonId,
                ParserVersion = "listing-fixture", DiscoveryStatus = SeasonDiscoveryStatuses.Succeeded,
                DiscoverySnapshotId = source.SnapshotId, ValidatedTeamCount = count, CatalogSha256 = new string('b', 64) });
            db.AddRange(teams.Take(count).Select(t => new ScrapeRunTeamSeason { RunId = run.RunId, TeamSeasonId = t.TeamSeasonId }));
        }
        Catalog(oldCatalog, oldSource, 64); await db.SaveChangesAsync();
        var currentCatalog = await RunAsync();
        var currentSource = await SourceAsync(currentCatalog.RunId);
        Catalog(currentCatalog, currentSource, 60); await db.SaveChangesAsync();
        var oldFailure = await RunAsync();
        db.AddRange(teams.Take(5).Select(t => new ScrapeRunTeamSeason { RunId = oldFailure.RunId,
            TeamSeasonId = t.TeamSeasonId, Status = DepthChartTargetStatuses.Failed }));
        await db.SaveChangesAsync();
        var latest = await RunAsync();
        var statuses = new[] { DepthChartTargetStatuses.AlreadySaved, DepthChartTargetStatuses.Pending,
            DepthChartTargetStatuses.Processing, DepthChartTargetStatuses.SourceUnavailable,
            DepthChartTargetStatuses.Failed, DepthChartTargetStatuses.Interrupted, DepthChartTargetStatuses.Cancelled };
        db.AddRange(statuses.Select((status, i) => new ScrapeRunTeamSeason { RunId = latest.RunId,
            TeamSeasonId = teams[i].TeamSeasonId, Status = status,
            ResultVersionId = status == DepthChartTargetStatuses.AlreadySaved ? versions[teams[i].TeamSeasonId].VersionId : null }));
        await db.SaveChangesAsync();
        var failedCatalog = await RunAsync();
        db.Add(new ScrapeRunSeason { RunId = failedCatalog.RunId, SeasonId = catalogSeason.SeasonId,
            ParserVersion = "listing-fixture", DiscoveryStatus = SeasonDiscoveryStatuses.Failed });
        await db.SaveChangesAsync();
        var reuse = await RunAsync();
        db.Add(new ScrapeRunSeason { RunId = reuse.RunId, SeasonId = catalogSeason.SeasonId,
            ParserVersion = "listing-fixture", DiscoveryStatus = SeasonDiscoveryStatuses.Reused,
            DiscoverySnapshotId = currentSource.SnapshotId, ValidatedTeamCount = 60, CatalogSha256 = new string('b', 64),
            CatalogSourceRunId = currentCatalog.RunId });
        db.Add(new ScrapeRunTeamSeason { RunId = reuse.RunId, TeamSeasonId = teams[12].TeamSeasonId,
            Status = DepthChartTargetStatuses.AlreadySaved, ResultVersionId = versions[teams[12].TeamSeasonId].VersionId });
        await db.SaveChangesAsync();
        return new(teams.Take(64).ToArray(), teams.Take(60).Concat(teams.Skip(64).Take(3)).ToArray(), fallbackSeason.SeasonId, oldSource.FetchedAt);
    }

    private sealed record Seed(TeamSeason[] CatalogTeams, TeamSeason[] Included, long FallbackSeasonId, DateTimeOffset SourceFetchedAt);

    private sealed class ListingProbe : DbCommandInterceptor, IMaterializationInterceptor
    {
        private bool _enabled;
        public List<string> Commands { get; } = [];
        public int TeamCount { get; private set; }
        public int AttemptCount { get; private set; }
        public void Start() { _enabled = true; Commands.Clear(); TeamCount = 0; AttemptCount = 0; }
        public void Stop() => _enabled = false;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_enabled) Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            if (_enabled && entity is TeamSeason) TeamCount++;
            if (_enabled && entity is ScrapeRunTeamSeason) AttemptCount++;
            return entity;
        }
    }

    private sealed class NoSource : ISourceDocumentService
    {
        public Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Listing must never request source HTML.");
        public Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Listing must never request source HTML.");
    }
    private static async Task RejectAsync(Func<Task> action)
    {
        try { await action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid listing pagination or state was accepted.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
