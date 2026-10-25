using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.Scraping.Nba;
using Npgsql;

internal static class NbaSourceImportVerification
{
    private static int checks;
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var name = "nba_scrape_workflow_test_nba_import_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString }).Build();
            var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
            // Exercise adoption/backfill as well as a fresh installation.
            await db.GetService<IMigrator>().MigrateAsync("20261022195448_AddDepthChartLayouts");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO nba.seasons(start_year,end_year,label) VALUES(1979,1980,'Legacy alias fixture');
                INSERT INTO nba.franchises(name) VALUES('Legacy alias franchise');
                INSERT INTO nba.team_seasons(season_id,franchise_id,bref_code,name)
                    SELECT season_id,franchise_id,'LEG','Legacy alias team' FROM nba.seasons CROSS JOIN nba.franchises;
                INSERT INTO nba.players(bref_player_id,full_name) VALUES('legacyalias01','Legacy alias player');
                INSERT INTO nba.games(season_id,bref_game_id,game_date)
                    SELECT season_id,'198001010LEG','1980-01-01' FROM nba.seasons;
                """);
            await db.Database.MigrateAsync();
            Check(!db.Database.HasPendingModelChanges(), "NBA migration and runtime model must agree.");
            Check(await db.GameExternalIds.AnyAsync(x => x.Provider == SourceProviders.BasketballReference && x.ExternalId == "198001010LEG")
                && await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.BasketballReference && x.ExternalId == "legacyalias01")
                && await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.BasketballReference && x.ExternalId == "LEG"), "Legacy BRef identities must be backfilled.");
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NbaSourceFixtures.cle-phi-0022600006.next-data.json")!;
            using var reader = new StreamReader(stream); var raw = await reader.ReadToEndAsync();
            var source = new NbaPageParser().Parse(raw, Url("0022600006"), "0022600006", 2027);
            var fixture = await SeedAsync(db, source);
            var service = scope.ServiceProvider.GetRequiredService<INbaSourceImportService>();
            var first = await CaptureAsync(scope.ServiceProvider, service, source);
            Check(first.Status == "pending_identity" && first.GameId is null, "Unknown identities must not be matched by name or published.");
            Check(await db.Games.CountAsync() == 1 && await db.Players.CountAsync() == 2, "Capture must not create canonical players or games before human resolution.");
            var detail = (await service.GetAsync(first.ImportId))!;
            Check(detail.Players.Single(x => x.SourcePlayerId == source.AwayTeam.Players[0].SourcePlayerId).Candidates.Any(x => x.Id == fixture.PlayerId), "Normalized name suggestions must be display-only and include Jr aliases.");
            var snapshotId = (await db.BoxScoreSourceImports.SingleAsync(x => x.ImportId == first.ImportId)).SourceSnapshotId;
            var runId = (await db.SourceSnapshots.SingleAsync(x => x.SnapshotId == snapshotId)).RunId;
            var repeated = await service.CaptureAsync(source, snapshotId, runId);
            Check(repeated.ImportId == first.ImportId && await db.BoxScoreSourceImports.CountAsync() == 1, "The same source snapshot must be idempotent.");
            var playerChoices = new[] { source.AwayTeam, source.HomeTeam }.SelectMany(x => x.Players)
                .Select(x => x.SourcePlayerId == source.AwayTeam.Players[0].SourcePlayerId
                    ? new SourcePlayerMapping(x.SourcePlayerId, fixture.PlayerId) : new SourcePlayerMapping(x.SourcePlayerId, null, true)).ToArray();
            var resolved = await service.ResolveAsync(first.ImportId, new(first.Version, playerChoices,
                [new(source.AwayTeam.SourceTeamId, fixture.AwayId), new(source.HomeTeam.SourceTeamId, fixture.HomeId)], "Explicit fixture identities"));
            Check(resolved.Summary.Status == "published" && resolved.Summary.Version == 2 && resolved.Summary.GameId is > 0,
                "Human resolution must atomically persist publication and the new version despite warning-repository tracker clearing.");
            var gameId = resolved.Summary.GameId!.Value;
            Check((await db.Games.SingleAsync(x => x.GameId == gameId)).BrefGameId is null, "NBA games must not fabricate BRef IDs.");
            Check(await db.TeamSeasonExternalIds.CountAsync(x => x.Provider == SourceProviders.Nba) == 2
                && await db.PlayerExternalIds.CountAsync(x => x.Provider == SourceProviders.Nba) == playerChoices.Length
                && await db.GameExternalIds.CountAsync(x => x.Provider == SourceProviders.Nba) == 1, "Verified external identities must target canonical IDs.");
            Check(await db.BoxScoreWarnings.IgnoreQueryFilters().AnyAsync(x => x.GameId == gameId), "The captured real source's unavailable team TOV must retain a warning.");
            Check((await db.TeamBoxScores.SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId)).Tov is null,
                "Unavailable NBA turnovers must stay null, never zero.");
            var firstFacts = await FingerprintAsync(db, gameId);
            var matched = await CaptureAsync(scope.ServiceProvider, service, source);
            Check(matched.Status == "matched" && matched.GameId == gameId && firstFacts == await FingerprintAsync(db, gameId), "Equal provider observations must preserve canonical rows and provenance.");
            await ExpectAsync<SourceImportConflictException>(() => service.ResolveAsync(first.ImportId,
                new(1, [], [], "Stale decision")), "Stale import decisions must be rejected.");
            var aliasPlayerSource = source.AwayTeam.Players[1].SourcePlayerId;
            var aliasPlayer = await db.PlayerExternalIds.Where(x => x.Provider == SourceProviders.Nba && x.ExternalId == aliasPlayerSource).Select(x => x.PlayerId).SingleAsync();
            var aliasResult = await service.ResolveAsync(first.ImportId, new(resolved.Summary.Version,
                [new(aliasPlayerSource, aliasPlayer, false, "explicitnba01")], [], "Explicit BRef alias for future reverse import"));
            Check(aliasResult.Summary.Status == "published" && aliasResult.Summary.Version == 3
                && (await db.Players.SingleAsync(x => x.PlayerId == aliasPlayer)).BrefPlayerId == "explicitnba01"
                && await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.BasketballReference && x.ExternalId == "explicitnba01" && x.PlayerId == aliasPlayer),
                "Terminal alias-only resolution must preserve publication and maintain a verified BRef alias atomically.");
            Check(firstFacts == await FingerprintAsync(db, gameId), "Alias-only changes must not republish canonical facts.");
            var changed = source with { AwayTeam = source.AwayTeam with { Statistics = source.AwayTeam.Statistics with { Ast = source.AwayTeam.Statistics.Ast + 1 } } };
            var conflict = await CaptureAsync(scope.ServiceProvider, service, changed);
            Check(conflict.Status == "conflict" && conflict.GameId == gameId && firstFacts == await FingerprintAsync(db, gameId), "Different existing source values must preserve the canonical facts and remain visible as a conflict.");
            var published = await service.ResolveAsync(conflict.ImportId, new(conflict.Version, [], [], "Confirm complete NBA-only count correction", true));
            Check(published.Summary.Status == "published" && (await db.TeamBoxScores.SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId)).Ast == changed.AwayTeam.Statistics.Ast,
                "An explicit conflict decision may replace a complete unreviewed NBA-only dataset.");
            await VerifyPreservationAsync(scope.ServiceProvider, service, db, source, changed, fixture, gameId);
            var neutralSource = source with { SourceGameId = "0022600007", GameDate = source.GameDate.AddDays(1),
                ScheduledStartAt = source.ScheduledStartAt.AddDays(1), NeutralSite = true };
            var neutral = await CaptureAsync(scope.ServiceProvider, service, neutralSource);
            Check(neutral.Status == "published" && (await db.Games.SingleAsync(x => x.GameId == neutral.GameId)).NeutralSite,
                "A new NBA canonical game must retain the observed neutral-site flag.");
            await VerifyDatabaseGuardsAsync(db, first.ImportId, fixture);
            await VerifySnapshotGuardsAsync(scope.ServiceProvider, service, source);
            var page = await service.ListAsync(new(Status: "conflict", PageSize: 1));
            Check(page.Items.Count == 1 && page.Total >= 1 && page.Items.All(x => x.Status == "conflict"), "Source import filtering/counting/pagination must agree.");
            var cancelled = new CancellationToken(true); var count = await db.BoxScoreSourceImports.CountAsync();
            await ExpectAsync<OperationCanceledException>(() => service.CaptureAsync(source, snapshotId, runId, cancelled), "Cancelled capture must not write.");
            Check(await db.BoxScoreSourceImports.CountAsync() == count, "Cancellation must leave source observation counts unchanged.");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"NBA source import verification passed: {checks} checks, captured real source, identity-only mappings, canonical deduplication, idempotent evidence, coherent fill, protected BRef/manual data, stale versions, alias/backfill and snapshot guards.");
    }

    private sealed record Fixture(long SeasonId, long AwayId, long HomeId, long PlayerId);
    private static async Task<Fixture> SeedAsync(NbaDbContext db, ParsedNbaGame source)
    {
        var season = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var away = new Franchise { Name = "Cleveland Cavaliers" }; var home = new Franchise { Name = "Philadelphia 76ers" };
        var player = new Player { FullName = source.AwayTeam.Players[0].FullName + " Jr.", BrefPlayerId = "verifiednba01" };
        db.AddRange(season, away, home, player); await db.SaveChangesAsync();
        var awayTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = away.FranchiseId, Name = away.Name, BrefCode = "CLE" };
        var homeTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = home.FranchiseId, Name = home.Name, BrefCode = "PHI" };
        db.AddRange(awayTeam, homeTeam); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        return new(season.SeasonId, awayTeam.TeamSeasonId, homeTeam.TeamSeasonId, player.PlayerId);
    }
    private static Uri Url(string id) => new($"https://www.nba.com/game/cle-vs-phi-{id}/box-score");
    private static async Task<SourceImportSummary> CaptureAsync(IServiceProvider services, INbaSourceImportService service, ParsedNbaGame source)
    {
        var runs = services.GetRequiredService<IScrapeRunRepository>(); var snapshots = services.GetRequiredService<ISourceSnapshotRepository>();
        var run = await runs.AddAsync(new ScrapeRun { Provider = SourceProviders.Nba, Mode = ScrapeRunModes.Manual,
            JobType = ScrapeJobTypes.BoxScores, ParserVersion = NbaPageParser.ParserVersion, SourceGameUrl = Url(source.SourceGameId).AbsoluteUri, SeasonEndYear = source.SeasonEndYear });
        Check(run.Provider == SourceProviders.Nba && run.SourceGameUrl == Url(source.SourceGameId).AbsoluteUri, "Run repository must round-trip provider and source URL.");
        var snapshot = await snapshots.AddAsync(new SourceSnapshot { RunId = run.RunId, Provider = SourceProviders.Nba, ContentType = "text/html",
            Url = run.SourceGameUrl!, ParserVersion = run.ParserVersion, HttpStatus = 200, RawHtmlPath = "fixture/nba.html", BodySha256 = new string('a', 64) });
        Check(snapshot.Provider == SourceProviders.Nba && snapshot.ContentType == "text/html", "Snapshot repository must round-trip provider and format.");
        return await service.CaptureAsync(source, snapshot.SnapshotId, run.RunId);
    }
    private static async Task VerifyPreservationAsync(IServiceProvider services, INbaSourceImportService service, NbaDbContext db,
        ParsedNbaGame original, ParsedNbaGame changed, Fixture fixture, long gameId)
    {
        var run = new ScrapeRun { Mode = ScrapeRunModes.Manual, ParserVersion = "bref-preservation", Status = ScrapeRunStatuses.Succeeded };
        db.Add(run); await db.SaveChangesAsync();
        var snapshot = new SourceSnapshot { RunId = run.RunId, Url = "https://www.basketball-reference.com/boxscores/202610210PHI.html", ParserVersion = run.ParserVersion };
        db.Add(snapshot); await db.SaveChangesAsync();
        var basic = await db.TeamBoxScores.AsTracking().SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId && x.ScopeNo == 0);
        basic.Tov = 17; basic.SourceSnapshotId = snapshot.SnapshotId;
        var playedSourcePlayerId = original.AwayTeam.Players.First(x => x.Statistics != null).SourcePlayerId;
        var playerId = await db.PlayerExternalIds.Where(x => x.Provider == SourceProviders.Nba && x.ExternalId == playedSourcePlayerId).Select(x => x.PlayerId).SingleAsync();
        var player = await db.PlayerBoxScores.AsTracking().SingleAsync(x => x.GameId == gameId && x.PlayerId == playerId && x.ScopeNo == 0);
        player.GameScore = 12.5m; player.SourceSnapshotId = snapshot.SnapshotId;
        db.Add(new TeamBoxScoreAdvanced { GameId = gameId, TeamSeasonId = fixture.AwayId, ScopeNo = 0, SourceSnapshotId = snapshot.SnapshotId, Pace = 97.5m });
        db.Add(new PlayerBoxScoreAdvanced { GameId = gameId, PlayerId = playerId, ScopeNo = 0, SourceSnapshotId = snapshot.SnapshotId, Bpm = 1.5m });
        db.Add(new TeamBoxScore { GameId = gameId, TeamSeasonId = fixture.AwayId, ScopeNo = 1, SourceSnapshotId = snapshot.SnapshotId, Pts = original.AwayTeam.Periods[0].Score });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        // Entirely absent player dataset may be filled without replacing other source groups.
        await db.PlayerBoxScores.Where(x => x.GameId == gameId && x.TeamSeasonId == fixture.HomeId && x.ScopeNo == 0).ExecuteDeleteAsync();
        var awaySnapshot = (await db.TeamBoxScores.SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId && x.ScopeNo == 0)).SourceSnapshotId;
        var fill = await CaptureAsync(services, service, changed);
        Check(fill.Status == "published" && await db.PlayerBoxScores.AnyAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.HomeId && x.ScopeNo == 0), "An absent complete dataset may be filled coherently.");
        Check((await db.TeamBoxScores.SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId && x.ScopeNo == 0)).SourceSnapshotId == awaySnapshot
            && await db.TeamBoxScoreAdvanced.IgnoreQueryFilters().AnyAsync(x => x.GameId == gameId && x.SourceSnapshotId == snapshot.SnapshotId)
            && await db.TeamBoxScores.AnyAsync(x => x.GameId == gameId && x.ScopeNo == 1 && x.SourceSnapshotId == snapshot.SnapshotId), "Filling one dataset must retain old full-game/period/advanced provenance.");
        var before = await FingerprintAsync(db, gameId);
        var protectedSource = changed with { AwayTeam = changed.AwayTeam with { Statistics = changed.AwayTeam.Statistics with { Ast = changed.AwayTeam.Statistics.Ast + 1 } } };
        var held = await CaptureAsync(services, service, protectedSource);
        Check(held.Status == "conflict", "A replacement that loses known TOV or invalidates advanced data must be a conflict.");
        await ExpectAsync<SourceImportConflictException>(() => service.ResolveAsync(held.ImportId,
            new(held.Version, [], [], "Attempt unsafe source replacement", true)), "Even explicit publication must not erase unknown-to-NBA counts or invalidate derived values.");
        Check(before == await FingerprintAsync(db, gameId) && (await db.TeamBoxScores.SingleAsync(x => x.GameId == gameId && x.TeamSeasonId == fixture.AwayId && x.ScopeNo == 0)).Tov == 17
            && (await db.PlayerBoxScores.SingleAsync(x => x.GameId == gameId && x.PlayerId == playerId && x.ScopeNo == 0)).GameScore == 12.5m,
            "Blocked publication must preserve BRef turnovers, GameScore, advanced/period rows and snapshots.");
        var playerSourceId = original.AwayTeam.Players.First(x => x.Statistics != null).SourcePlayerId;
        var changedPlayer = changed with { AwayTeam = changed.AwayTeam with { Players = changed.AwayTeam.Players.Select(x => x.SourcePlayerId == playerSourceId
            ? x with { Statistics = x.Statistics! with { Ast = x.Statistics!.Ast + 1 } } : x).ToArray() } };
        var playerHeld = await CaptureAsync(services, service, changedPlayer);
        await ExpectAsync<SourceImportConflictException>(() => service.ResolveAsync(playerHeld.ImportId,
            new(playerHeld.Version, [], [], "Attempt to invalidate player GameScore/advanced", true)), "Player GameScore and advanced statistics must block changing their source inputs.");
        Check(before == await FingerprintAsync(db, gameId), "A blocked player correction must retain the old derived values and provenance.");
        async Task<bool> ConcurrentDecision()
        {
            await using var child = services.CreateAsyncScope();
            try
            {
                await child.ServiceProvider.GetRequiredService<INbaSourceImportService>().ResolveAsync(held.ImportId,
                    new(held.Version, [], [], "Concurrent explicit source review"));
                return true;
            }
            catch (SourceImportConflictException) { return false; }
        }
        var decisions = await Task.WhenAll(ConcurrentDecision(), ConcurrentDecision());
        Check(decisions.Count(x => x) == 1 && (await service.GetAsync(held.ImportId))!.Summary.Version == held.Version + 1,
            "Concurrent same-version resolutions must commit exactly one decision.");
        db.Add(new DataReviewCase { GameId = gameId, SourceSnapshotId = snapshot.SnapshotId, SourceJson = "{}", SourceFingerprint = new string('b', 64), Status = "approved", ApprovedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var approvedSource = changed with { HomeTeam = changed.HomeTeam with { Statistics = changed.HomeTeam.Statistics with { Ast = changed.HomeTeam.Statistics.Ast + 1 } } };
        var approved = await CaptureAsync(services, service, approvedSource);
        Check(approved.Status == "conflict" && (await service.GetAsync(approved.ImportId))!.HasApprovedReview, "Approved manual data must stay visible as protected source review.");
        await ExpectAsync<SourceImportConflictException>(() => service.ResolveAsync(approved.ImportId,
            new(approved.Version, [], [], "Attempt approved data replacement", true)), "Approved manual facts cannot be replaced by source conflict publication.");
        Check(before == await FingerprintAsync(db, gameId), "Approved canonical facts must remain untouched.");
    }
    private static async Task VerifyDatabaseGuardsAsync(NbaDbContext db, long importId, Fixture fixture)
    {
        await ExpectSqlAsync(db, $"UPDATE nba.box_score_source_imports SET parsed_nba_game_json='{{}}'::jsonb WHERE source_import_id={importId}", "23514");
        await ExpectSqlAsync(db, $"INSERT INTO nba.team_season_external_ids(provider,season_id,external_id,team_season_id) SELECT 'nba',season_id,'wrong-season',{fixture.AwayId} FROM nba.seasons WHERE end_year=1980", "23503");
        Check(await db.BoxScoreSourceImports.AnyAsync(x => x.ImportId == importId && x.ParsedNbaGameJson != "{}"), "Source evidence must be immutable in PostgreSQL.");
    }
    private static async Task VerifySnapshotGuardsAsync(IServiceProvider services, INbaSourceImportService service, ParsedNbaGame source)
    {
        var runs = services.GetRequiredService<IScrapeRunRepository>(); var snapshots = services.GetRequiredService<ISourceSnapshotRepository>();
        var run = await runs.AddAsync(new ScrapeRun { Provider = SourceProviders.Nba, Mode = ScrapeRunModes.Manual, ParserVersion = NbaPageParser.ParserVersion });
        var snapshot = await snapshots.AddAsync(new SourceSnapshot { RunId = run.RunId, Provider = SourceProviders.Nba, ParserVersion = run.ParserVersion,
            Url = Url("0022600007").AbsoluteUri, HttpStatus = 200, RawHtmlPath = "fixture/wrong-game.html", BodySha256 = new string('a', 64) });
        await ExpectAsync<SourceImportValidationException>(() => service.CaptureAsync(source, snapshot.SnapshotId, run.RunId), "A successful response for another NBA game must be rejected.");
    }
    private static async Task<string> FingerprintAsync(NbaDbContext db, long gameId)
    {
        var rows = await db.TeamBoxScores.IgnoreQueryFilters().Where(x => x.GameId == gameId).OrderBy(x => x.TeamSeasonId).ThenBy(x => x.ScopeNo).ToArrayAsync();
        var players = await db.PlayerBoxScores.IgnoreQueryFilters().Where(x => x.GameId == gameId).OrderBy(x => x.PlayerId).ThenBy(x => x.ScopeNo).ToArrayAsync();
        var lines = await db.LineScores.Where(x => x.GameId == gameId).OrderBy(x => x.TeamSeasonId).ThenBy(x => x.ScopeNo).ToArrayAsync();
        return System.Text.Json.JsonSerializer.Serialize(new { rows, players, lines });
    }
    private static async Task ExpectSqlAsync(NbaDbContext db, string sql, string state)
    {
        try
        {
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        catch (PostgresException exception) when (exception.SqlState == state) { Check(true, "Expected SQL rejection"); return; }
        throw new InvalidOperationException("Expected database guard " + state);
    }
    private static async Task ExpectAsync<T>(Func<Task> operation, string message) where T : Exception
    {
        try { await operation(); }
        catch (T) { Check(true, message); return; }
        throw new InvalidOperationException(message);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); checks++; }
}
