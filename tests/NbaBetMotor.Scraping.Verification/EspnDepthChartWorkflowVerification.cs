using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.DepthCharts.Espn;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DepthCharts;
using NbaBetMotor.Infrastructure.Scraping.Espn;
using Npgsql;

/// <summary>Real PostgreSQL, identity bindings and depth publication; source bodies/charts are explicitly synthetic fixtures.</summary>
internal static class EspnDepthChartWorkflowVerification
{
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_", StringComparison.Ordinal) == true,
            "ESPN workflow verification requires an isolated database.");
        var database = "nba_scrape_workflow_test_espn_depth_" + Guid.NewGuid().ToString("N")[..10];
        var rawDirectory = Path.Combine(Path.GetTempPath(), "espn-depth-synthetic-" + Guid.NewGuid().ToString("N"));
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            Directory.CreateDirectory(rawDirectory);
            await using var db = Context(settings.ConnectionString);
            await db.Database.MigrateAsync();
            var state = new FixtureState(rawDirectory);
            var seed = await SeedAsync(db, state);
            await VerifyAsync(db, state, seed);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
            if (Directory.Exists(rawDirectory)) Directory.Delete(rawDirectory, true);
        }
        Console.WriteLine($"ESPN depth-chart workflow verification passed: {_checks} assertions, real PostgreSQL with synthetic source transport/charts.");
    }

    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        return new(options.Options);
    }

    private static DepthChartService Service(NbaDbContext db, FixtureState state) => new(db,
        new FixtureSource(db, state), new BrefCatalog(state), new BrefChart(), TimeProvider.System,
        new FixtureEspnParser(state), new EspnIdentityService(db));

    private static async Task VerifyAsync(NbaDbContext db, FixtureState state, Seed seed)
    {
        var service = Service(db, state);
        var layouts = new DepthChartLayoutService(db, TimeProvider.System);
        var identities = new EspnIdentityService(db);
        var foreignBefore = await ForeignFingerprintAsync(db, seed.OldTeamId);
        var legacySourceBefore = await SourceEntriesAsync(db, seed.LegacyVersionId);
        var legacyManualBefore = await ManualEntriesAsync(db, seed.LegacyManualId);
        var originalRunCount = await db.ScrapeRuns.CountAsync();
        await RejectAsync<ArgumentException>(() => service.StartAsync(new([2026], true, SourceProviders.Espn)), "ESPN historical season was accepted.");
        await RejectAsync<ArgumentException>(() => service.StartAsync(new([2028], true, SourceProviders.Espn)), "ESPN future season was accepted.");
        await RejectAsync<ArgumentException>(() => service.StartAsync(new([2027], true, SourceProviders.Nba)), "NBA box-score provider was accepted for depth charts.");
        await RejectAsync<ArgumentException>(() => service.StartAsync(new([2027], true, "unknown")), "Unknown source provider was accepted.");
        Check(await db.ScrapeRuns.CountAsync() == originalRunCount && state.Calls == 0, "Invalid starts created runs or source traffic.");

        var failedRun = await ExecuteAsync(service, new([2027], true, SourceProviders.Espn));
        var failed = (await service.GetRunAsync(failedRun))!;
        Check(failed.Provider == SourceProviders.Espn && failed.Seasons.Single() is { DiscoveryStatus: "succeeded", ValidatedTeamCount: 30 }
            && failed.Progress.TotalTargets == 30 && failed.Progress.FailedTargets == 30,
            "A complete catalog did not produce all 30 targets while players remained unresolved. Actual: "
                + JsonSerializer.Serialize(new { failed.Status, failed.Progress, failed.Seasons }));
        Check(await db.TeamSeasonExternalIds.CountAsync(x => x.Provider == SourceProviders.Espn) == 30
            && !await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn),
            "Catalog discovery failed to bind distinct teams or guessed a player identity.");
        var attempt = await db.ScrapeRunTeamSeasons.SingleAsync(x => x.RunId == failedRun && x.TeamSeasonId == seed.LalTeamId);
        Check(attempt.ErrorCode == "identity_unresolved" && attempt.SourceSnapshotId is not null,
            "An unresolved player did not leave a retryable, source-backed target.");
        var captured = await db.SourceSnapshots.SingleAsync(x => x.SnapshotId == attempt.SourceSnapshotId);
        var body = await File.ReadAllBytesAsync(captured.RawHtmlPath!);
        Check(captured.Provider == SourceProviders.Espn && captured.HttpStatus == 200 && captured.BodySha256 == Hash(body)
            && Encoding.UTF8.GetString(body).Contains("SYNTHETIC ESPN", StringComparison.Ordinal),
            "Unresolved source evidence was lost or represented as an actual external page.");
        var untouched = await db.TeamDepthCharts.SingleAsync(x => x.TeamSeasonId == seed.LalTeamId);
        Check(untouched.CurrentVersionId == seed.LegacyVersionId && untouched.CurrentLayoutRevisionId == seed.LegacyManualId
            && await db.TeamDepthCharts.CountAsync() == 2 && await SourceEntriesAsync(db, seed.LegacyVersionId) == legacySourceBefore
            && await ManualEntriesAsync(db, seed.LegacyManualId) == legacyManualBefore,
            "Unresolved ESPN data replaced a legacy chart/manual layout or partially published another team.");

        var sourceTeam = state.Teams.Single(x => x.Code == "LAL");
        var teamIdentity = new EspnTeamIdentity(sourceTeam.EspnTeamId, sourceTeam.Code, sourceTeam.Name);
        EspnPlayerIdentity[] sourcePlayers = [new("800001", "Synthetic ESPN Player A"), new("800002", "Synthetic ESPN Player B")];
        var report = await identities.InspectAsync(2027, teamIdentity, sourcePlayers);
        Check(report.TeamIsBound && !report.IsResolved && report.Players.All(x => x.PlayerId is null && x.Candidates.Count == 1),
            "Name-only player candidates were silently bound.");
        var bound = await identities.BindAsync(2027, teamIdentity, sourcePlayers,
            new(seed.LalTeamId, [new("800001", seed.PlayerAId), new("800002", seed.PlayerBId)], "Explicit synthetic workflow identity verification."));
        Check(bound.IsResolved && await db.Players.CountAsync() == 2, "Explicit player mappings created duplicates or remained unresolved.");

        // A new scoped service must reconstruct the reused catalog from saved, hash-verified evidence.
        service = Service(db, state);
        var retry = await service.CreateRetryAsync(failedRun, new(seed.LalTeamId));
        await service.ExecuteAsync(retry); await service.CompleteAsync(retry);
        var retried = (await service.GetRunAsync(retry))!;
        Check(retried.Provider == SourceProviders.Espn && retried.ParentRunId == failedRun && retried.Status == "succeeded"
            && retried.Seasons.Single().DiscoveryStatus == "reused" && retried.Progress.TotalTargets == 1,
            "Explicit identities did not publish through provider-preserving, single-team catalog-reuse retry.");
        var first = await layouts.GetAsync(seed.LalTeamId);
        var firstVersion = first.CurrentSourceVersionId;
        var firstHead = await db.TeamDepthChartLayoutRevisions.SingleAsync(x => x.RevisionId == first.LayoutRevisionId);
        Check(first.Provider == SourceProviders.Espn && first.Mode == "source" && firstHead.Kind == DepthChartLayoutKinds.Reset
            && firstHead.ParentRevisionId == seed.LegacyManualId && firstHead.BaseSourceVersionId == firstVersion,
            "First ESPN publication did not record a reset linked to the previous manual head.");
        Check(await ManualEntriesAsync(db, seed.LegacyManualId) == legacyManualBefore
            && await SourceEntriesAsync(db, seed.LegacyVersionId) == legacySourceBefore,
            "The first ESPN reset mutated historical source/manual entries.");
        var version = await db.TeamDepthChartVersions.SingleAsync(x => x.VersionId == firstVersion);
        var entries = await db.TeamDepthChartEntries.Where(x => x.VersionId == firstVersion).ToArrayAsync();
        Check(version.ChartKind == DepthChartKinds.CurrentSnapshot && entries.Length == 3
            && entries.Single(x => x.PositionCode == "SG").SourceOrder == 3
            && entries.Single(x => x.PositionCode == "PF").SourceOrder == 5
            && entries.Count(x => x.PlayerId == seed.PlayerAId) == 2
            && entries.All(x => x.MinutesPlayed is null && x.PointsPerGame is null && x.ReboundsPerGame is null
                && x.AssistsPerGame is null && x.WinShares is null && x.SourceStatsRaw is null),
            "ESPN publication lost empty source ranks, repeated players, current-snapshot kind or stats-free storage.");
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.SaveAsync(seed.LalTeamId,
            new(seed.LegacyManualId, seed.LegacyVersionId, seed.LegacyVersionId, [])), "A stale pre-ESPN draft overwrote the new source.");

        // Move, duplicate and delete are ordinary manual revisions after the initial ESPN reset.
        var card = first.Cards.First(x => x.PositionCode == "PG");
        var otherPosition = first.Cards.Single(x => x.PositionCode == "SG");
        DepthChartLayoutPlacement[] placements = [new(card.CardId, card.PlayerId, "C", 1),
            new(otherPosition.CardId, otherPosition.PlayerId, "SG", 1), new(Guid.NewGuid(), card.PlayerId, "PG", 1)];
        var manual = await layouts.SaveAsync(seed.LalTeamId,
            new(first.LayoutRevisionId, firstVersion, firstVersion, placements));
        Check(manual.Mode == "manual" && manual.Cards.Count == 3 && manual.Cards.All(x => x.PlayerId == seed.PlayerAId)
            && manual.Cards.Any(x => x.PositionCode == "C") && manual.SourceCards.Any(x => x.PlayerId == seed.PlayerBId),
            "Moving/copying/deleting ESPN source cards failed or changed source placements.");
        var manualBeforeRefresh = JsonSerializer.Serialize(manual.Cards);

        state.Revision = "B";
        var refresh = await ExecuteAsync(Service(db, state), new([2027], true, SourceProviders.Espn));
        Check((await Service(db, state).GetRunAsync(refresh)) is { Status: "succeeded", Progress.SavedTargets: 30 },
            "Resolved global player aliases did not permit a complete 30-team refresh.");
        var afterRefresh = await layouts.GetAsync(seed.LalTeamId);
        Check(afterRefresh.Mode == "manual" && afterRefresh.NewSourceAvailable && afterRefresh.LayoutRevisionId == manual.LayoutRevisionId
            && afterRefresh.BaseSourceVersionId == firstVersion && afterRefresh.CurrentSourceVersionId != firstVersion
            && JsonSerializer.Serialize(afterRefresh.Cards) == manualBeforeRefresh,
            "A later ESPN refresh replaced the user's manual layout or hid the new-source indication.");
        var sourceVersionCount = await db.TeamDepthChartVersions.CountAsync();
        var resetCount = await db.TeamDepthChartLayoutRevisions.CountAsync(x => x.Kind == DepthChartLayoutKinds.Reset);
        var replay = await ExecuteAsync(Service(db, state), new([2027], true, SourceProviders.Espn));
        var replayRun = (await Service(db, state).GetRunAsync(replay))!;
        Check(replayRun.Progress.UnchangedTargets == 30 && await db.TeamDepthChartVersions.CountAsync() == sourceVersionCount
            && await db.TeamDepthChartLayoutRevisions.CountAsync(x => x.Kind == DepthChartLayoutKinds.Reset) == resetCount
            && (await layouts.GetAsync(seed.LalTeamId)).LayoutRevisionId == manual.LayoutRevisionId,
            "An unchanged replay duplicated source/reset history or changed the manual head.");
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.SaveAsync(seed.LalTeamId,
            new(manual.LayoutRevisionId, firstVersion, firstVersion, placements)), "A source-stale manual save was accepted.");
        var missingOnly = await ExecuteAsync(Service(db, state), new([2027], false, SourceProviders.Espn));
        Check((await Service(db, state).GetRunAsync(missingOnly))!.Progress.SkippedTargets == 30,
            "Missing-only ESPN mode downloaded and reset already saved current-parser charts.");

        await RejectAsync<ArgumentException>(() => Service(db, state).StartAsync(new([2027], true)),
            "A new Basketball Reference run was allowed to overwrite the transitioned current season.");
        var currentVersion = afterRefresh.CurrentSourceVersionId;
        var brefService = Service(db, state);
        var oldRetry = await brefService.CreateRetryAsync(seed.LegacyRetryRunId, new(seed.LalTeamId));
        await brefService.ExecuteAsync(oldRetry); await brefService.CompleteAsync(oldRetry);
        var brefTarget = await db.ScrapeRunTeamSeasons.SingleAsync(x => x.RunId == oldRetry && x.TeamSeasonId == seed.LalTeamId);
        Check(brefTarget.Status == DepthChartTargetStatuses.Failed && brefTarget.ErrorCode == "provider_policy"
            && (await layouts.GetAsync(seed.LalTeamId)).CurrentSourceVersionId == currentVersion,
            "A pre-transition BRef retry replaced active ESPN source data.");
        Check(await ForeignFingerprintAsync(db, seed.OldTeamId) == foreignBefore,
            "ESPN depth migration changed another season or existing box-score/game data.");
        Check(await SourceEntriesAsync(db, seed.LegacyVersionId) == legacySourceBefore
            && await ManualEntriesAsync(db, seed.LegacyManualId) == legacyManualBefore,
            "Legacy source/manual history changed after repeated provider and manual operations.");
    }

    private static async Task<Seed> SeedAsync(NbaDbContext db, FixtureState state)
    {
        var old = new Season { StartYear = 2025, EndYear = 2026, Label = "2025-26" };
        var current = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var playerA = new Player { BrefPlayerId = "espnfixture01", FullName = "Synthetic ESPN Player A", HeightCm = 201m, Shoots = "left" };
        var playerB = new Player { BrefPlayerId = "espnfixture02", FullName = "Synthetic ESPN Player B" };
        var oldRun = new ScrapeRun { JobType = ScrapeJobTypes.DepthCharts, Mode = "manual", ParserVersion = BrefChart.Version,
            Status = ScrapeRunStatuses.Partial, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10), FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-9) };
        var scoreRun = new ScrapeRun { Mode = "manual", ParserVersion = "espn-workflow-existing-box-score", Status = ScrapeRunStatuses.Succeeded };
        db.AddRange(old, current, playerA, playerB, oldRun, scoreRun); await db.SaveChangesAsync();
        foreach (var item in state.Teams)
        {
            var franchise = new Franchise { Name = item.Name };
            db.Add(franchise); await db.SaveChangesAsync();
            var team = new TeamSeason { SeasonId = current.SeasonId, FranchiseId = franchise.FranchiseId,
                BrefCode = CanonicalCode(item.Code), Name = item.Name };
            db.Add(team); await db.SaveChangesAsync();
            if (item.Code == "LAL")
            {
                var oldTeam = new TeamSeason { SeasonId = old.SeasonId, FranchiseId = franchise.FranchiseId, BrefCode = "LAL", Name = item.Name };
                db.Add(oldTeam); await db.SaveChangesAsync();
            }
        }
        var lal = await db.TeamSeasons.SingleAsync(x => x.SeasonId == current.SeasonId && x.BrefCode == "LAL");
        var historical = await db.TeamSeasons.SingleAsync(x => x.SeasonId == old.SeasonId);
        var legacySource = new SourceSnapshot { RunId = oldRun.RunId, Url = "https://www.basketball-reference.com/teams/LAL/2027_depth.html",
            ParserVersion = BrefChart.Version, HttpStatus = 200, RawHtmlPath = "/synthetic/legacy-depth.html", BodySha256 = Hash("synthetic legacy source") };
        var catalogSource = new SourceSnapshot { RunId = oldRun.RunId, Url = "https://www.basketball-reference.com/leagues/NBA_2027.html",
            ParserVersion = BrefCatalog.Version, HttpStatus = 200, RawHtmlPath = "/synthetic/legacy-catalog.html", BodySha256 = Hash("synthetic legacy catalog") };
        var scoreSource = new SourceSnapshot { RunId = scoreRun.RunId, Url = "https://www.basketball-reference.com/boxscores/202610220LAL.html",
            ParserVersion = scoreRun.ParserVersion, HttpStatus = 200, RawHtmlPath = "/synthetic/existing-box-score.html", BodySha256 = Hash("existing box-score") };
        var game = new Game { SeasonId = current.SeasonId, GameDate = new(2026, 10, 22), GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
        db.AddRange(legacySource, catalogSource, scoreSource, game); await db.SaveChangesAsync();
        db.AddRange(new GameScope { GameId = game.GameId, ScopeNo = 0 },
            new GameTeam { GameId = game.GameId, SeasonId = current.SeasonId, TeamSeasonId = lal.TeamSeasonId, Side = "home" });
        await db.SaveChangesAsync();
        db.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = lal.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = scoreSource.SnapshotId, Pts = 123 });
        var legacy = new TeamDepthChartVersion { TeamSeasonId = lal.TeamSeasonId, SourceSnapshotId = legacySource.SnapshotId,
            ParserVersion = BrefChart.Version, ContentSha256 = Hash("synthetic legacy current chart") };
        var older = new TeamDepthChartVersion { TeamSeasonId = historical.TeamSeasonId, SourceSnapshotId = legacySource.SnapshotId,
            ParserVersion = BrefChart.Version, ContentSha256 = Hash("synthetic historical chart") };
        db.AddRange(legacy, older); await db.SaveChangesAsync();
        db.AddRange(new TeamDepthChartEntry { VersionId = legacy.VersionId, PositionCode = "PG", SourceOrder = 1,
                PlayerId = playerA.PlayerId, SourcePlayerName = playerA.FullName, PositionRaw = "Point Guard", PointsPerGame = 12.5m, SourceStatsRaw = "legacy statistic remains immutable" },
            new TeamDepthChartEntry { VersionId = older.VersionId, PositionCode = "C", SourceOrder = 1,
                PlayerId = playerB.PlayerId, SourcePlayerName = playerB.FullName, PositionRaw = "Center", PointsPerGame = 8m });
        var manual = new TeamDepthChartLayoutRevision { TeamSeasonId = lal.TeamSeasonId, BaseSourceVersionId = legacy.VersionId };
        db.Add(manual); await db.SaveChangesAsync();
        db.AddRange(new TeamDepthChartLayoutEntry { RevisionId = manual.RevisionId, CardId = Guid.NewGuid(), PlayerId = playerA.PlayerId, PositionCode = "SG", DisplayOrder = 1 },
            new TeamDepthChartLayoutEntry { RevisionId = manual.RevisionId, CardId = Guid.NewGuid(), PlayerId = playerA.PlayerId, PositionCode = "SG", DisplayOrder = 2 },
            new TeamDepthChart { TeamSeasonId = lal.TeamSeasonId, CurrentVersionId = legacy.VersionId, LastSuccessfulSnapshotId = legacySource.SnapshotId, CurrentLayoutRevisionId = manual.RevisionId },
            new TeamDepthChart { TeamSeasonId = historical.TeamSeasonId, CurrentVersionId = older.VersionId, LastSuccessfulSnapshotId = legacySource.SnapshotId },
            new ScrapeRunSeason { RunId = oldRun.RunId, SeasonId = current.SeasonId, ParserVersion = BrefCatalog.Version,
                DiscoveryStatus = SeasonDiscoveryStatuses.Succeeded, DiscoverySnapshotId = catalogSource.SnapshotId,
                ValidatedTeamCount = 30, CatalogSha256 = Hash("synthetic legacy catalog"), StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10), FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-9) },
            new ScrapeRunTeamSeason { RunId = oldRun.RunId, TeamSeasonId = lal.TeamSeasonId, Status = DepthChartTargetStatuses.Failed,
                Attempts = 1, ErrorCode = "source_http_error", ErrorText = "Synthetic pre-transition failed refresh." });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        return new(lal.TeamSeasonId, historical.TeamSeasonId, legacy.VersionId, manual.RevisionId, playerA.PlayerId, playerB.PlayerId, oldRun.RunId);
    }

    private static async Task<long> ExecuteAsync(DepthChartService service, StartDepthChartRequest request)
    {
        var run = await service.StartAsync(request); await service.ExecuteAsync(run); await service.CompleteAsync(run); return run;
    }
    private static Task<string> SourceEntriesAsync(NbaDbContext db, long version) => SerializeAsync(db.TeamDepthChartEntries.Where(x => x.VersionId == version).OrderBy(x => x.PositionCode).ThenBy(x => x.SourceOrder));
    private static Task<string> ManualEntriesAsync(NbaDbContext db, long revision) => SerializeAsync(db.TeamDepthChartLayoutEntries.Where(x => x.RevisionId == revision).OrderBy(x => x.DisplayOrder).ThenBy(x => x.CardId));
    private static async Task<string> SerializeAsync<T>(IQueryable<T> query) => JsonSerializer.Serialize(await query.ToArrayAsync());
    private static async Task<string> ForeignFingerprintAsync(NbaDbContext db, long oldTeamId) => JsonSerializer.Serialize(new
    {
        Chart = await db.TeamDepthCharts.Where(x => x.TeamSeasonId == oldTeamId).ToArrayAsync(),
        Versions = await db.TeamDepthChartVersions.Where(x => x.TeamSeasonId == oldTeamId).ToArrayAsync(),
        Entries = await db.TeamDepthChartEntries.Where(x => db.TeamDepthChartVersions.Any(v => v.VersionId == x.VersionId && v.TeamSeasonId == oldTeamId)).ToArrayAsync(),
        Games = await db.Games.OrderBy(x => x.GameId).ToArrayAsync(),
        Scopes = await db.GameScopes.OrderBy(x => x.GameId).ThenBy(x => x.ScopeNo).ToArrayAsync(),
        GameTeams = await db.GameTeams.OrderBy(x => x.GameId).ThenBy(x => x.TeamSeasonId).ToArrayAsync(),
        BoxScores = await db.TeamBoxScores.IgnoreQueryFilters().OrderBy(x => x.GameId).ThenBy(x => x.TeamSeasonId).ThenBy(x => x.ScopeNo).ToArrayAsync()
    });
    private static string CanonicalCode(string code) => code switch
    { "GS" => "GSW", "NY" => "NYK", "NO" => "NOP", "SA" => "SAS", "WSH" => "WAS", "UTAH" => "UTA", "BKN" => "BRK", "CHA" => "CHO", "PHX" => "PHO", _ => code };
    private static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); _checks++; }
    private static async Task RejectAsync<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { _checks++; return; } throw new InvalidOperationException(message); }
    private sealed record Seed(long LalTeamId, long OldTeamId, long LegacyVersionId, long LegacyManualId, long PlayerAId, long PlayerBId, long LegacyRetryRunId);

    private sealed class FixtureState(string rawDirectory)
    {
        public string RawDirectory { get; } = rawDirectory;
        public string Revision { get; set; } = "A";
        public int Calls { get; set; }
        public IReadOnlyList<ParsedEspnCatalogTeam> Teams { get; } = new EspnDepthChartParser()
            .ParseCatalog(EspnDepthChartParserVerification.Read(), EspnSourceAddress.CatalogSeed, 2027).Teams;
    }
    private sealed class FixtureEspnParser(FixtureState state) : IEspnDepthChartParser
    {
        public string ParserVersion => "espn-workflow-synthetic-v1";
        public ParsedEspnTeamCatalog ParseCatalog(string html, Uri sourceUrl, short seasonEndYear) => new(state.Teams, Hash("synthetic complete ESPN catalog"));
        public ParsedEspnDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string expectedTeamId, string expectedTeamName)
        {
            var revision = html.EndsWith("B", StringComparison.Ordinal) ? "B" : "A";
            return new(expectedTeamId, expectedTeamName, seasonEndYear,
                [new("800001", "Synthetic ESPN Player A", "PG", 1), new("800001", "Synthetic ESPN Player A", "SG", (short)(revision == "A" ? 3 : 2)),
                 new("800002", "Synthetic ESPN Player B", "PF", (short)(revision == "A" ? 5 : 4))], Hash($"synthetic:{expectedTeamId}:{revision}"));
        }
    }
    private sealed class BrefCatalog(FixtureState state) : ITeamCatalogHtmlParser
    {
        public const string Version = "espn-workflow-bref-catalog-v1";
        public string ParserVersion => Version;
        public ParsedTeamCatalog Parse(string html, Uri sourceUrl, short seasonEndYear) => new(
            state.Teams.Select(x => new ParsedCatalogTeam(CanonicalCode(x.Code), x.Name,
                $"https://www.basketball-reference.com/teams/{CanonicalCode(x.Code)}/{seasonEndYear}.html", "Western")).ToArray(), Hash("synthetic BRef catalog"));
    }
    private sealed class BrefChart : IDepthChartHtmlParser
    {
        public const string Version = "espn-workflow-bref-chart-v1";
        public string ParserVersion => Version;
        public ParsedDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string brefCode, string teamName) => new(
            [new("espnfixture01", "Synthetic ESPN Player A", "PG", 1, "Point Guard", 1m, 1m, 1m, 1m, 1m, "synthetic BRef stats")], [], Hash("synthetic forbidden BRef replacement"));
    }
    private sealed class FixtureSource(NbaDbContext db, FixtureState state) : ISourceDocumentService
    {
        public Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default) =>
            FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion, ScrapeJobTypes.BoxScores, context.Provider), url, cancellationToken);
        public async Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default)
        {
            state.Calls++;
            var body = Encoding.UTF8.GetBytes("SYNTHETIC ESPN workflow source revision " + state.Revision);
            var path = Path.Combine(state.RawDirectory, state.Calls.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".html");
            await File.WriteAllBytesAsync(path, body, cancellationToken);
            var snapshot = new SourceSnapshot { RunId = context.RunId, Provider = context.Provider, ParserVersion = context.ParserVersion,
                Url = url.AbsoluteUri, HttpStatus = 200, ContentType = "text/html", BodySha256 = Hash(body), RawHtmlPath = path };
            db.SourceSnapshots.Add(snapshot); await db.SaveChangesAsync(cancellationToken);
            return new(snapshot, body);
        }
    }
}
