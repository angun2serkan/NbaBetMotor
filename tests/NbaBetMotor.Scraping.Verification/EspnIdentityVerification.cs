using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DepthCharts;
using Npgsql;

internal static class EspnIdentityVerification
{
    private static int checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var name = "nba_scrape_workflow_test_espn_identity_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var options = new DbContextOptionsBuilder<NbaDbContext>();
            options.UseNpgsql(settings.ConnectionString, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            NbaDbContextOptions.AddDomainMappings(options);
            await using var db = new NbaDbContext(options.Options);
            await db.Database.MigrateAsync();
            Check(!db.Database.HasPendingModelChanges(), "ESPN runtime model must match the migration snapshot.");
            var current = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
            var old = new Season { StartYear = 2025, EndYear = 2026, Label = "2025-26" };
            var lakers = new Franchise { Name = "Los Angeles Lakers" };
            var clippers = new Franchise { Name = "Los Angeles Clippers" };
            var hornets = new Franchise { Name = "Charlotte Hornets" };
            var suns = new Franchise { Name = "Phoenix Suns" };
            var nets = new Franchise { Name = "Brooklyn Nets" };
            var wizards = new Franchise { Name = "Washington Wizards" };
            var luka = new Player { FullName = "Luka Dončić", BrefPlayerId = "doncilu01", BirthDate = new(1999, 2, 28) };
            var other = new Player { FullName = "Other canonical player", BrefPlayerId = "fixture01" };
            db.AddRange(current, old, lakers, clippers, hornets, suns, nets, wizards, luka, other,
                new Player { FullName = "Ambiguous Player", BrefPlayerId = "ambiguous01" },
                new Player { FullName = "Ambiguous Player", BrefPlayerId = "ambiguous02" });
            await db.SaveChangesAsync();
            var lal = new TeamSeason { SeasonId = current.SeasonId, FranchiseId = lakers.FranchiseId, BrefCode = "LAL", Name = lakers.Name };
            db.AddRange(lal,
                new TeamSeason { SeasonId = old.SeasonId, FranchiseId = lakers.FranchiseId, BrefCode = "LAL", Name = lakers.Name },
                new TeamSeason { SeasonId = current.SeasonId, FranchiseId = clippers.FranchiseId, BrefCode = "LAC", Name = clippers.Name },
                new TeamSeason { SeasonId = current.SeasonId, FranchiseId = hornets.FranchiseId, BrefCode = "CHO", Name = hornets.Name },
                new TeamSeason { SeasonId = current.SeasonId, FranchiseId = suns.FranchiseId, BrefCode = "PHO", Name = suns.Name },
                new TeamSeason { SeasonId = current.SeasonId, FranchiseId = nets.FranchiseId, BrefCode = "BRK", Name = nets.Name },
                new TeamSeason { SeasonId = current.SeasonId, FranchiseId = wizards.FranchiseId, BrefCode = "WAS", Name = wizards.Name });
            await db.SaveChangesAsync();
            db.Add(new PlayerExternalId { Provider = SourceProviders.Nba, ExternalId = "100", PlayerId = other.PlayerId });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            IEspnIdentityService service = new EspnIdentityService(db);
            var team = new EspnTeamIdentity("13", "LAL", "Los Angeles Lakers");
            EspnPlayerIdentity[] players = [new("100", "New ESPN Player"), new("200", "Luka Doncic Jr.", luka.BirthDate)];
            var inspected = await service.InspectAsync(2027, team, players);
            Check(inspected.TeamSeasonId == lal.TeamSeasonId && !inspected.TeamIsBound && !inspected.IsResolved,
                "Validated team code/name may identify only the current team; player names never auto-bind.");
            Check(inspected.Players.All(x => x.PlayerId is null) && inspected.Players[1].Candidates.Single().PlayerId == luka.PlayerId
                && inspected.Players[1].Candidates.Single().BirthDate == luka.BirthDate,
                "Diacritics and suffixes provide display-only candidates with canonical DOB.");
            Check(!await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn)
                && !await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn), "Inspect must be read-only.");
            var beforePlayers = await db.Players.CountAsync();
            await ExpectAsync<EspnIdentityConflictException>(() => service.BindAsync(2027, team, players,
                new(null, [new("100", null, true), new("200", null, true)], "Attempt duplicate canonical creation")),
                "Creating an existing name must fail even after an earlier new-player binding.");
            Check(await db.Players.CountAsync() == beforePlayers && !await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn)
                && !await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn), "A rejected binding batch must roll back players, aliases and the team together.");
            await using (var ambient = await db.Database.BeginTransactionAsync())
            {
                var parentPlayer = new Player { FullName = "Parent transaction player" };
                db.Add(parentPlayer); await db.SaveChangesAsync();
                await ExpectAsync<EspnIdentityConflictException>(() => service.BindAsync(2027, team, players,
                    new(null, [new("100", null, true), new("200", null, true)], "Rejected binding inside parent transaction")),
                    "A rejected ambient binding must roll back to its own savepoint.");
                Check(await db.Players.AnyAsync(x => x.PlayerId == parentPlayer.PlayerId)
                    && !await db.Players.AnyAsync(x => x.FullName == "New ESPN Player")
                    && !await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn),
                    "Binding failure must preserve earlier parent-transaction writes while removing every binding write.");
                await ambient.RollbackAsync(); db.ChangeTracker.Clear();
            }
            var bound = await service.BindAsync(2027, team, players,
                new(null, [new("100", null, true), new("200", luka.PlayerId)], "Explicit source identity verification"));
            Check(bound.IsResolved && bound.TeamIsBound && bound.Players[1].PlayerId == luka.PlayerId, "Explicit choices must persist canonical aliases.");
            var newPlayerId = bound.Players[0].PlayerId!.Value;
            Check((await db.Players.SingleAsync(x => x.PlayerId == newPlayerId)).BrefPlayerId is null
                && await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Nba && x.ExternalId == "100" && x.PlayerId == other.PlayerId)
                && await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn && x.ExternalId == "100" && x.PlayerId == newPlayerId),
                "Provider IDs must stay distinct and ESPN-only players must not fabricate BRef IDs.");
            var repeat = await service.BindAsync(2027, team, players,
                new(lal.TeamSeasonId, [new("100", newPlayerId), new("200", luka.PlayerId)], "Repeat verified choices"));
            Check(repeat.IsResolved && await db.PlayerExternalIds.CountAsync(x => x.Provider == SourceProviders.Espn) == 2,
                "The same verified bindings must be idempotent.");
            await ExpectAsync<EspnIdentityConflictException>(() => service.BindAsync(2027, team, players,
                new(null, [new("100", other.PlayerId)], "Attempt alias reassignment")), "Known aliases must never be rebound.");
            await ExpectAsync<EspnIdentityConflictException>(() => service.BindAsync(2027, team, [new("300", "Luka Doncic")],
                new(null, [new("300", luka.PlayerId)], "Attempt another ESPN ID for one player")), "One canonical player cannot acquire two ESPN athlete IDs.");
            await ExpectAsync<EspnIdentityConflictException>(() => service.BindAsync(2027, team with { EspnTeamId = "130" }, players,
                new(lal.TeamSeasonId, [], "Attempt another ESPN ID for one team")), "One current team cannot acquire two ESPN team IDs.");
            await ExpectAsync<EspnIdentityConflictException>(() => service.InspectAsync(2027, team,
                [new("200", "Luka Doncic", new(2000, 2, 28))]), "Known aliases with conflicting source DOB must fail.");
            await ExpectAsync<EspnIdentityValidationException>(() => service.InspectAsync(2026, team, players), "ESPN must not resolve historical season teams.");
            await ExpectAsync<EspnIdentityValidationException>(() => service.BindAsync(2027, team, players,
                new(null, [], "")), "Explicit binding requires a reason.");
            await ExpectAsync<EspnIdentityValidationException>(() => service.InspectAsync(2027, team, [players[0], players[0]]),
                "Repeated position appearances must be deduplicated into unique player identities before resolution.");
            var ambiguous = await service.InspectAsync(2027, team, [new("400", "Ambiguous Player")]);
            Check(ambiguous.Players.Single().PlayerId is null && ambiguous.Players.Single().Candidates.Count == 2, "Ambiguous names must remain explicit choices.");
            foreach (var aliasTeam in new[]
            {
                new EspnTeamIdentity("12", "LAC", "LA Clippers"), new("30", "CHA", "Charlotte Hornets"),
                new("21", "PHX", "Phoenix Suns"), new("17", "BKN", "Brooklyn Nets"),
                new("27", "WSH", "Washington Wizards")
            })
                Check((await service.InspectAsync(2027, aliasTeam, players)).TeamSeasonId is > 0,
                    "Explicit provider team abbreviation/name aliases must resolve to the canonical current team.");
            var wrong = await service.InspectAsync(2027, new("19", "LAL", "Orlando Magic"), players);
            Check(wrong.TeamSeasonId is null && wrong.TeamCandidates.Count == 0, "An abbreviation alone must not resolve an unrelated name.");
            var catalogTeam = new EspnTeamIdentity("12", "LAC", "LA Clippers");
            var catalogBound = await service.BindAsync(2027, catalogTeam, [], new(null, [], "Verified catalog team identity"));
            Check(catalogBound.TeamIsBound && catalogBound.IsResolved && catalogBound.Players.Count == 0,
                "Catalog discovery may bind a verified team without any player identities.");
            await VerifyDatabaseGuardsAsync(db, current, lal);
            var cancelled = new CancellationToken(true);
            await ExpectAsync<OperationCanceledException>(() => service.BindAsync(2027, team, players,
                new(null, [], "Cancelled identity verification"), cancelled), "Cancellation must propagate before writes.");
            Check(SourceProviders.IsAllowedForJob(SourceProviders.Espn, ScrapeJobTypes.DepthCharts)
                && !SourceProviders.IsAllowedForJob(SourceProviders.Espn, ScrapeJobTypes.BoxScores)
                && !SourceProviders.IsAllowedForJob(SourceProviders.Nba, ScrapeJobTypes.DepthCharts)
                && SourceProviders.IsAllowedForJob(SourceProviders.BasketballReference, ScrapeJobTypes.BoxScores),
                "Provider availability must be scoped to supported jobs.");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"ESPN identity verification passed: {checks} checks, strict current-season/source boundaries, explicit candidates, atomic bindings, alias uniqueness/immutability, canonical duplicate prevention and DB migration guards.");
    }

    private static async Task VerifyDatabaseGuardsAsync(NbaDbContext db, Season season, TeamSeason team)
    {
        await ExpectSqlAsync(db, "INSERT INTO nba.scrape_runs(provider,job_type,mode,parser_version,season_end_year) VALUES('espn','box_scores','manual','fixture',2027)", "23514");
        await ExpectSqlAsync(db, "INSERT INTO nba.scrape_runs(provider,job_type,mode,parser_version,season_end_year) VALUES('espn','depth_charts','manual','fixture',2026)", "23514");
        await ExpectSqlAsync(db, "INSERT INTO nba.scrape_runs(provider,job_type,mode,parser_version) VALUES('espn','depth_charts','manual','fixture')", "23514");
        await ExpectSqlAsync(db, "INSERT INTO nba.scrape_runs(provider,job_type,mode,parser_version,season_end_year) VALUES('nba','depth_charts','manual','fixture',2027)", "23514");
        var run = new ScrapeRun { Provider = SourceProviders.Espn, JobType = ScrapeJobTypes.DepthCharts,
            SeasonEndYear = 2027, Mode = ScrapeRunModes.Manual, ParserVersion = "espn-identity-fixture" };
        db.Add(run); await db.SaveChangesAsync();
        var source = new SourceSnapshot { RunId = run.RunId, Provider = SourceProviders.Espn,
            Url = "https://www.espn.com/nba/team/depth/_/name/lal/los-angeles-lakers", ParserVersion = run.ParserVersion,
            HttpStatus = 200, BodySha256 = new string('a', 64), RawHtmlPath = "fixture/espn-lal.html" };
        db.Add(source); await db.SaveChangesAsync();
        var version = new TeamDepthChartVersion { TeamSeasonId = team.TeamSeasonId, SourceSnapshotId = source.SnapshotId,
            ChartKind = DepthChartKinds.CurrentSnapshot, ContentSha256 = new string('b', 64), ParserVersion = run.ParserVersion };
        db.Add(version); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Check(await db.TeamDepthChartVersions.AnyAsync(x => x.VersionId == version.VersionId && x.ChartKind == "current_snapshot"),
            "An ESPN snapshot must be accepted without creating new chart tables.");
        await ExpectSqlAsync(db, $"INSERT INTO nba.team_depth_chart_versions(team_season_id,source_snapshot_id,parser_version,content_sha256,chart_kind) SELECT team_season_id,{source.SnapshotId},'wrong-season',repeat('c',64),'current_snapshot' FROM nba.team_seasons WHERE season_id <> {season.SeasonId}", "23514");
        await ExpectSqlAsync(db, $"INSERT INTO nba.team_depth_chart_versions(team_season_id,source_snapshot_id,parser_version,content_sha256,chart_kind) VALUES({team.TeamSeasonId},{source.SnapshotId},'wrong-kind',repeat('d',64),'season_summary')", "23514");
        await ExpectSqlAsync(db, $"INSERT INTO nba.source_snapshots(run_id,provider,url,parser_version) VALUES({run.RunId},'nba','https://example.test','fixture')", "23503");
        await ExpectSqlAsync(db, $"INSERT INTO nba.team_season_external_ids(provider,season_id,external_id,team_season_id) SELECT 'espn',season_id,'bad-season',{team.TeamSeasonId} FROM nba.seasons WHERE end_year=2026", "23503");
    }

    private static async Task ExpectSqlAsync(NbaDbContext db, string sql, string state)
    {
        try
        {
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand(); command.CommandText = sql;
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
