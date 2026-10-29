using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class EfCoreVerification
{
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("EF verification requires an isolated database.");

        // Adopt an existing schema containing data. The row must survive both applications.
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand("INSERT INTO nba.seasons(start_year,end_year,label) VALUES(1998,1999,'EF baseline sentinel');", connection);
            await insert.ExecuteNonQueryAsync();
            await using var legacyRun = new NpgsqlCommand("INSERT INTO nba.scrape_runs(mode,parser_version,status) VALUES('manual','EF legacy job-type sentinel','succeeded');", connection);
            await legacyRun.ExecuteNonQueryAsync();
        }
        await using (var db = Context(connectionString))
        {
            await db.Database.MigrateAsync();
            await db.Database.MigrateAsync();
            Check((await db.Database.GetAppliedMigrationsAsync()).Count() == db.Database.GetMigrations().Count(), "Baseline was applied more than once.");
            Check(!db.Database.HasPendingModelChanges(), "Model snapshot differs from the runtime EF model.");
            Check(await db.Seasons.CountAsync(x => x.EndYear == 1999 && x.Label == "EF baseline sentinel") == 1,
                "Adoption changed the existing record.");
            Check(await db.ScrapeRuns.CountAsync(x => x.ParserVersion == "EF legacy job-type sentinel" && x.JobType == "box_scores" && x.Status == "succeeded") == 1,
                "Existing runs were not preserved with the box-score job type.");
            await VerifyMappingsAsync(db);
            await db.ScrapeRuns.Where(x => x.ParserVersion == "EF legacy job-type sentinel").ExecuteDeleteAsync();
            await db.Seasons.Where(x => x.EndYear == 1999).ExecuteDeleteAsync();
        }

        // Also prove that migration alone installs a completely empty database.
        var freshName = "nba_scrape_workflow_test_ef_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {freshName} TEMPLATE template0;", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = freshName;
        try
        {
            await using (var db = Context(settings.ConnectionString))
            {
                await db.Database.MigrateAsync();
                await db.Database.MigrateAsync();
                await VerifyMappingsAsync(db);
                Check(!db.Database.HasPendingModelChanges(), "Fresh installation differs from the snapshot.");
                Check((await db.Database.GetAppliedMigrationsAsync()).Count() == db.Database.GetMigrations().Count(), "Fresh migration is not repeatable.");

                // Mutate the model's domain fields through EF, preserving decimal precision and nullable counts.
                var season = new Season { StartYear = 2024, EndYear = 2025, Label = "2024-25" };
                var franchise = new Franchise { Name = "EF fixture" };
                db.AddRange(season, franchise);
                await db.SaveChangesAsync();
                var team = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchise.FranchiseId,
                    BrefCode = "TST", Name = "EF fixture" };
                var player = new Player { BrefPlayerId = "efplayer01", FullName = "EF fixture" };
                var run = new ScrapeRun { Mode = "manual", ParserVersion = "ef-test", SeasonEndYear = season.EndYear };
                db.AddRange(team, player, run);
                await db.SaveChangesAsync();
                var game = new Game { SeasonId = season.SeasonId, GameDate = new DateOnly(2025, 1, 1) };
                var source = new SourceSnapshot { RunId = run.RunId, Url = "https://example.invalid/fixture", ParserVersion = "ef-test" };
                db.AddRange(game, source);
                await db.SaveChangesAsync();
                db.GameTeams.Add(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId,
                    TeamSeasonId = team.TeamSeasonId, Side = "home" });
                db.GameScopes.Add(new GameScope { GameId = game.GameId, ScopeNo = 0 });
                await db.SaveChangesAsync();
                db.GamePlayers.Add(new GamePlayer { GameId = game.GameId, PlayerId = player.PlayerId,
                    TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "played" });
                await db.SaveChangesAsync();
                db.PlayerBoxScores.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = player.PlayerId,
                    TeamSeasonId = team.TeamSeasonId, ScopeNo = 0, Pts = 7, GameScore = 12.345m, SourceSnapshotId = source.SnapshotId });
                await db.SaveChangesAsync();
                db.PlayerBoxScoreAdvanced.Add(new PlayerBoxScoreAdvanced { GameId = game.GameId, PlayerId = player.PlayerId,
                    ScopeNo = 0, TsRatio = 1.234567m, ThreePaRate = 0.123456m, SourceSnapshotId = source.SnapshotId });
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                var basic = await db.PlayerBoxScores.SingleAsync();
                var advanced = await db.PlayerBoxScoreAdvanced.SingleAsync();
                Check(basic.Pts == 7 && basic.Ast is null && basic.GameScore == 12.345m
                    && advanced.TsRatio == 1.234567m && advanced.ThreePaRate == 0.123456m,
                    "Domain values or nullable source statistics changed in an EF round trip.");
                Check((await db.GameScopes.SingleAsync()).Label == "GAME", "Generated scope label mapping failed.");

                var rejected = false;
                try { await db.PlayerBoxScores.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Pts, -1)); }
                catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
                Check(rejected && (await db.PlayerBoxScores.SingleAsync()).Pts == 7, "stat_count no longer enforces nonnegative values.");
                rejected = false;
                try { await db.PlayerBoxScoreAdvanced.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ThreePaRate, 1.1m)); }
                catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
                Check(rejected, "stat_ratio no longer enforces its upper bound.");

                // Migration metadata must retain the domain when future model changes are generated.
                var designModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
                Check(designModel.FindEntityType(typeof(Game))!.FindProperty(nameof(Game.Attendance))!.GetColumnType() == "nba.stat_count",
                    "Migration model discarded PostgreSQL domains.");

                // The additive card migration must also roll back without touching canonical fixtures.
                var previousMigration = db.Database.GetMigrations().TakeWhile(migration => !migration.EndsWith("_AddPlayerCardStorage", StringComparison.Ordinal)).Last();
                await db.GetService<IMigrator>().MigrateAsync(previousMigration);
                Check(await db.Database.SqlQueryRaw<int>("SELECT count(*)::integer AS \"Value\" FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE'").SingleAsync() == 0
                    && await db.Players.CountAsync() == 1 && await db.PlayerBoxScores.CountAsync() == 1,
                    "Card migration rollback changed canonical data or left ML tables behind.");
                await db.Database.MigrateAsync();
                await VerifyMappingsAsync(db);
                Check(await db.Players.CountAsync() == 1 && await db.PlayerBoxScores.CountAsync() == 1,
                    "Reapplying the card migration changed canonical fixtures.");
            }

            // Never register a baseline for an incompatible existing schema.
            await using (var connection = new NpgsqlConnection(settings.ConnectionString))
            {
                await connection.OpenAsync();
                await using var change = new NpgsqlCommand("DELETE FROM nba.\"__EFMigrationsHistory\"; ALTER TABLE nba.players ADD COLUMN incompatible_column integer;", connection);
                await change.ExecuteNonQueryAsync();
            }
            await using (var db = Context(settings.ConnectionString))
            {
                var rejected = false;
                try { await db.Database.MigrateAsync(); }
                catch (PostgresException exception) when (exception.SqlState == "P0001") { rejected = true; }
                Check(rejected && !(await db.Database.GetAppliedMigrationsAsync()).Any(), "An incompatible schema was adopted silently.");
                Check(await db.Players.CountAsync() == 1, "Rejected adoption changed existing records.");
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {freshName} WITH (FORCE);", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("EF Core verification passed: existing data adoption, legacy job types, fresh installation, repeatable migration, 32 NBA + 14 ML tables/14 views, snapshot, identity/FK/domain writes, nulls/precision and incompatible schema rejection.");
    }

    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>();
        options.UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options);
        return new NbaDbContext(options.Options);
    }

    private static async Task VerifyMappingsAsync(NbaDbContext db)
    {
        Check(db.Model.GetEntityTypes().Count(x => x.GetViewName() is null && x.GetSchema() == "nba") == 32, "An NBA table is missing from EF.");
        Check(db.Model.GetEntityTypes().Count(x => x.GetViewName() is null && x.GetSchema() == "ml") == 14, "An ML table is missing from EF.");
        Check(db.Model.GetEntityTypes().Count(x => x.GetViewName() is not null) == 14, "A view is missing from EF.");
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var method = typeof(EfCoreVerification).GetMethod(nameof(ReadSetAsync), BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(entity.ClrType);
            await (Task)method.Invoke(null, [db])!;
        }
    }

    private static async Task ReadSetAsync<TEntity>(NbaDbContext db) where TEntity : class =>
        await db.Set<TEntity>().AsNoTracking().Take(1).ToListAsync();

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
