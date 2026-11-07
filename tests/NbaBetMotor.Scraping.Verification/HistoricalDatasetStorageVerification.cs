using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class HistoricalDatasetStorageVerification
{
    private const string TestPrefix = "nba_scrape_workflow_test_";
    private static int _checks;
    private static readonly string[] GuardStates = ["P0001", "23514", "55000"];

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(TestPrefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical dataset verification requires an isolated database.");
        _checks = 0;
        var name = TestPrefix + "hist_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await VerifyMigrationAsync(isolated);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = isolated }).Build();
            var services = new ServiceCollection();
            services.AddLogging(); services.AddInfrastructure(configuration);
            await using var provider = services.BuildServiceProvider();
            var fixture = await SeedAsync(isolated, provider);
            var before = await ExistingFingerprintAsync(isolated);
            var sourceId = await VerifySourceAsync(isolated, fixture);
            var datasetId = await VerifyDatasetAsync(isolated, fixture, sourceId);
            await VerifyPlayerDaysAsync(isolated, fixture, datasetId);
            await VerifyJobsAsync(isolated, fixture, sourceId, datasetId);
            await VerifyRollbackGuardAsync(isolated);
            Check(await ExistingFingerprintAsync(isolated) == before,
                "Historical foundation checks changed existing annual/daily artifacts or canonical rows.");
            await VerifyExcludedSourceAsync(isolated, provider, fixture, sourceId, datasetId);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical dataset storage verification passed: {_checks} isolated checks for migration, shared frozen source, time boundaries, reference identity, typed values, lifecycle and existing-data preservation.");
    }

    private static async Task VerifyMigrationAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
        Check(!db.Database.HasPendingModelChanges(), "Historical EF snapshot differs from the runtime model.");
        Check(db.Model.GetEntityTypes().Count(entity => entity.GetSchema() == "ml") == 24,
            "Historical storage, cleanup receipts and durable cleanup jobs were not fully mapped with the existing fourteen ML tables.");
        // This test removes the historical foundation, even after later runtime migrations are added.
        await db.GetService<IMigrator>().MigrateAsync("20261029140337_AddAnnualCardManagement");
        Check(await ScalarAsync<long>(connectionString, "SELECT count(*) FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE'") == 14,
            "Empty historical rollback did not preserve all existing fourteen ML tables.");
        await db.Database.MigrateAsync();
        Check(!db.Database.HasPendingModelChanges(), "Historical migration reapplication changed its model.");
        Check(await ScalarAsync<long>(connectionString, """
            SELECT count(*) FROM pg_constraint c JOIN pg_class t ON t.oid=c.conrelid
            JOIN pg_namespace n ON n.oid=t.relnamespace
            WHERE n.nspname='ml' AND t.relname LIKE 'historical_%' AND c.contype='f'
                AND c.confdeltype NOT IN ('a','r')
            """) == 0, "Historical FKs permit destructive cascading or nulling.");
    }

    private static async Task<long> VerifySourceAsync(string connectionString, Fixture fixture)
    {
        await using var db = Context(connectionString);
        var source = new HistoricalCardSourceRecord { SeasonEndYear = 2024, SnapshotId = fixture.SnapshotId,
            SourceHash = fixture.SnapshotHash, GameCount = 2, ObservationCount = 4 };
        db.Add(source); await db.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_card_sources SET status='ready',sealed_at=now() WHERE source_id={source.SourceId}", GuardStates,
            "An incomplete source catalogue was sealed.");
        foreach (var (gameId, date) in new[] { (fixture.FirstGameId, Day(1)), (fixture.SecondGameId, Day(2)) })
            db.Add(new HistoricalCardSourceGameRecord { SourceId = source.SourceId, GameId = gameId,
                GameDate = date, RosterPlayerIds = [fixture.KnownPlayerId, fixture.NewPlayerId], RowHash = Hash('b') });
        await db.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_card_source_games SET game_date='2024-01-02'
            WHERE source_id={source.SourceId} AND game_id={fixture.FirstGameId}
            """, GuardStates, "A frozen source-game date was replaced during staging.");
        await SqlAsync(connectionString, $"UPDATE ml.historical_card_sources SET status='ready',sealed_at=now() WHERE source_id={source.SourceId}");
        Check(await ScalarAsync<string>(connectionString, $"SELECT status FROM ml.historical_card_sources WHERE source_id={source.SourceId}") == "ready",
            "A complete raw-season source could not be sealed without a target-season annual card.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_card_sources SET observation_count=0 WHERE source_id={source.SourceId}", GuardStates,
            "A sealed source header was mutable.");
        await RejectSqlAsync(connectionString, $"DELETE FROM ml.historical_card_source_games WHERE source_id={source.SourceId}", GuardStates,
            "A frozen source catalogue row was deletable.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_card_source_games(source_id,game_id,game_date,is_excluded,roster_player_ids,row_hash)
            VALUES({source.SourceId},{fixture.SecondGameId},'2024-01-02',false,ARRAY[{fixture.KnownPlayerId}]::bigint[],repeat('c',64))
            """, GuardStates.Concat(["23505"]).ToArray(), "A late source child entered an already sealed source.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_card_sources(season_end_year,snapshot_id,source_hash,status,game_count,observation_count)
            VALUES(2024,{fixture.SnapshotId},'{fixture.SnapshotHash}','capturing',2,4)
            """, ["23505"], "Duplicate source identity created a second record.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_card_sources(season_end_year,snapshot_id,source_hash,status,game_count,observation_count)
            VALUES(2023,{fixture.SnapshotId},'{fixture.SnapshotHash}','capturing',2,4)
            """, GuardStates, "A source accepted a frozen snapshot from a different season.");
        return source.SourceId;
    }

    private static async Task<long> VerifyDatasetAsync(string connectionString, Fixture fixture, long sourceId)
    {
        await using var db = Context(connectionString);
        var dataset = new HistoricalPlayerDatasetRecord { SourceId = sourceId,
            ReferencePublicationId = fixture.ReferencePublicationId, ProfileId = fixture.DailyProfileId,
            SeasonEndYear = 2024, FromDate = Day(1), ToDate = Day(2), DatasetHash = Hash('c'),
            ExpectedDayCount = 2, ExpectedPlayerDayCount = 3 };
        db.Add(dataset); await db.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_datasets(source_id,reference_publication_id,profile_id,season_end_year,
                from_date,to_date,contract_version,dataset_hash,status,expected_day_count,expected_player_day_count)
            VALUES({sourceId},{fixture.TargetPublicationId},{fixture.DailyProfileId},2024,'2024-01-01','2024-01-02',
                'historical-player-day-v1',repeat('1',64),'building',2,3)
            """, GuardStates,
            "A dataset accepted a target-season annual publication as its previous-season reference.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_datasets(source_id,reference_publication_id,profile_id,season_end_year,
                from_date,to_date,contract_version,dataset_hash,status,expected_day_count,expected_player_day_count)
            VALUES({sourceId},{fixture.ReferencePublicationId},{fixture.AnnualProfileId},2024,'2024-01-01','2024-01-02',
                'historical-player-day-v1',repeat('2',64),'building',2,3)
            """, GuardStates,
            "A historical dataset accepted an annual calculation profile.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_dataset_days(dataset_id,as_of_date_exclusive,status,expected_player_count)
            VALUES({dataset.DatasetId},'2024-01-03','pending',2)
            """, GuardStates, "A non-catalogue or out-of-range day entered the dataset.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_dataset_days(dataset_id,as_of_date_exclusive,status,expected_player_count)
            VALUES({dataset.DatasetId},'2024-01-01','pending',2)
            """, GuardStates, "The first day used the future full-season player universe.");
        db.AddRange(new HistoricalDatasetDayRecord { DatasetId = dataset.DatasetId, AsOfDateExclusive = Day(1),
                Status = "building", ExpectedPlayerCount = 1 },
            new HistoricalDatasetDayRecord { DatasetId = dataset.DatasetId, AsOfDateExclusive = Day(2),
                Status = "building", ExpectedPlayerCount = 2 });
        await db.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('e',64) WHERE dataset_id={dataset.DatasetId}", GuardStates,
            "A dataset published before its expected days were ready.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_datasets(source_id,reference_publication_id,profile_id,season_end_year,
                from_date,to_date,contract_version,dataset_hash,status,expected_day_count,expected_player_day_count)
            SELECT source_id,reference_publication_id,profile_id,season_end_year,from_date,to_date,contract_version,
                dataset_hash,'building',expected_day_count,expected_player_day_count
            FROM ml.historical_player_datasets WHERE dataset_id={dataset.DatasetId}
            """, ["23505"], "Duplicate dataset identity created an independent version.");
        return dataset.DatasetId;
    }

    private static async Task VerifyPlayerDaysAsync(string connectionString, Fixture fixture, long datasetId)
    {
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_days(dataset_id,as_of_date_exclusive,player_id,annual_card_id,status,
                included_player_games,excluded_player_games,coverage_status,input_hash,result_hash)
            VALUES({datasetId},'2024-01-01',{fixture.NewPlayerId},NULL,'empty_current_season',0,0,'complete',repeat('a',64),repeat('b',64))
            """, GuardStates, "A newcomer was leaked into a day before his first roster observation.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_days(dataset_id,as_of_date_exclusive,player_id,annual_card_id,status,
                included_player_games,excluded_player_games,coverage_status,input_hash,result_hash)
            VALUES({datasetId},'2024-01-01',{fixture.KnownPlayerId},NULL,'empty_current_season',0,0,'complete',repeat('a',64),repeat('b',64))
            """, GuardStates, "A known reference player was allowed to omit his pinned annual card.");
        await using var db = Context(connectionString);
        var first = PlayerDay(fixture.KnownPlayerId, Day(1), fixture.AnnualCardId, "empty_current_season", 0);
        var known = PlayerDay(fixture.KnownPlayerId, Day(2), fixture.AnnualCardId, "no_played_games", 1);
        var newcomer = PlayerDay(fixture.NewPlayerId, Day(2), null, "ready", 1);
        db.AddRange(first, known, newcomer); await db.SaveChangesAsync();
        Check(await db.Set<HistoricalPlayerDayRecord>().CountAsync() == 3,
            "The correct chronological player-day universe was not persistable.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_player_days(dataset_id,as_of_date_exclusive,player_id,annual_card_id,status,
                included_player_games,excluded_player_games,coverage_status,input_hash,result_hash)
            SELECT dataset_id,as_of_date_exclusive,player_id,annual_card_id,status,included_player_games,
                excluded_player_games,coverage_status,input_hash,result_hash
            FROM ml.historical_player_days WHERE player_day_id={first.PlayerDayId}
            """, ["23505"], "Duplicate dataset/player/day identity created another record.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_dataset_days SET status='ready',ready_at=now() WHERE dataset_id={datasetId} AND as_of_date_exclusive='2024-01-01'", GuardStates,
            "A day was ready before its complete numeric windows existed.");

        foreach (var playerDay in new[] { first, known, newcomer })
        foreach (short size in new short[] { 0, 5, 10, 20 })
        {
            var observed = playerDay.IncludedPlayerGames;
            var played = playerDay.PlayerId == fixture.NewPlayerId ? observed : 0;
            db.Add(new HistoricalPlayerWindowRecord { PlayerDayId = playerDay.PlayerDayId, WindowSize = size,
                HalfLife = size == 0 ? null : size, GamesObserved = observed, GamesPlayed = played,
                GamesParticipationKnown = observed, FirstObservedDate = observed == 0 ? null : Day(1),
                LatestObservedDate = observed == 0 ? null : Day(1), LatestPlayedDate = played == 0 ? null : Day(1),
                PlayedGameIds = size == 0 ? null : played == 0 ? [] : [fixture.FirstGameId],
                RosterGameIds = size == 0 ? null : observed == 0 ? [] : [fixture.FirstGameId] });
        }
        await db.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET roster_game_ids=ARRAY[{fixture.SecondGameId}]::bigint[]
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=5
            """, GuardStates, "A same-day game leaked into the stored previous-game window.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET latest_observed_date='2024-01-02'
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=0
            """, GuardStates, "A season window accepted its cutoff date as observed history.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET half_life=10
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=5
            """, GuardStates, "A form window accepted a half-life different from its approved size.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET half_life=NULL
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=5
            """, GuardStates, "A form window bypassed its mandatory half-life with SQL NULL.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET games_played=1,latest_played_date='2024-01-01',
                played_game_ids=ARRAY[{fixture.FirstGameId}]::bigint[]
            WHERE player_day_id={known.PlayerDayId} AND window_size=5
            """, GuardStates, "A known DNP roster observation entered the played-game form window.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_dataset_days SET status='ready',ready_at=now() WHERE dataset_id={datasetId} AND as_of_date_exclusive='2024-01-01'", GuardStates,
            "A day was ready before both halves of every window existed.");

        const decimal precise = 20.12345678901234567890123456m;
        foreach (var playerDay in new[] { first, known, newcomer })
        foreach (short size in new short[] { 0, 5, 10, 20 })
        foreach (var scope in new[] { "H1", "H2" })
        {
            var half = new HistoricalPlayerWindowHalfRecord { PlayerDayId = playerDay.PlayerDayId,
                WindowSize = size, Scope = scope };
            if (playerDay == newcomer && size == 5 && scope == "H1")
            {
                half.MinutesPlayed.Total = precise;
                half.MinutesPlayed.PerGame = precise;
                half.MinutesPlayed.WeightedPerGame = precise;
                half.MinutesPlayed.ValidGames = 1;
                half.MinutesPlayed.WeightSum = 1m;
                half.MinutesPlayed.EffectiveGames = 1m;
                half.Fg3m.Total = 0m; half.Fg3m.PerGame = 0m; half.Fg3m.ValidGames = 1;
                half.Ft.Raw.Value = 0.1234567890123456789012345678m;
                half.Ft.SmoothedValue = 0.2345678901234567890123456789m;
                half.Ft.MissingReason = "foundation precision fixture";
            }
            db.Add(half);
        }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var roundTrip = await db.Set<HistoricalPlayerWindowHalfRecord>().SingleAsync(half =>
            half.PlayerDayId == newcomer.PlayerDayId && half.WindowSize == 5 && half.Scope == "H1");
        Check(roundTrip.MinutesPlayed.Total == precise && roundTrip.MinutesPlayed.PerGame == precise
            && roundTrip.MinutesPlayed.WeightedPerGame == precise
            && roundTrip.Ft.Raw.Value == 0.1234567890123456789012345678m
            && roundTrip.Ft.SmoothedValue == 0.2345678901234567890123456789m,
            "Wide typed metric/ratio/shooting columns rounded approved decimal values.");
        Check(roundTrip.Fg3m.Total == 0m && roundTrip.Fg3m.ValidGames == 1
            && roundTrip.Fga.Total is null && roundTrip.Fga.ValidGames == 0
            && (await db.Set<HistoricalPlayerDayRecord>().SingleAsync(row => row.PlayerDayId == newcomer.PlayerDayId)).AnnualCardId is null,
            "Real zero, unknown metric or absent prior-season reference became indistinguishable.");
        Check(await db.Set<HistoricalPlayerWindowHalfRecord>().CountAsync() == 24
            && await db.Set<HistoricalPlayerWindowRecord>().CountAsync() == 12,
            "Player-day windows did not have exact four-window/two-half cardinality.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_window_halves SET ft_prior_attempts=19
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=5 AND scope='H1'
            """, GuardStates, "Stored shooting values accepted an unapproved smoothing prior.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_window_halves SET fga_valid_games=-1
            WHERE player_day_id={newcomer.PlayerDayId} AND window_size=5 AND scope='H1'
            """, GuardStates, "Negative metric support counts were accepted.");
        await SqlAsync(connectionString, $"UPDATE ml.historical_dataset_days SET status='ready',ready_at=now() WHERE dataset_id={datasetId} AND as_of_date_exclusive='2024-01-01'");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_player_days SET input_hash=repeat('f',64) WHERE player_day_id={first.PlayerDayId}", GuardStates,
            "A ready day's player identity/provenance could be replaced.");
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_window_halves SET minutes_played_total=0
            WHERE player_day_id={first.PlayerDayId} AND window_size=5 AND scope='H1'
            """, GuardStates, "A ready day's numeric result could be overwritten.");
        // FK RESTRICT can reject before the new statement-level DELETE guard executes.
        await RejectSqlAsync(connectionString, $"DELETE FROM ml.historical_player_windows WHERE player_day_id={first.PlayerDayId}", GuardStates.Concat(["23001"]).ToArray(),
            "A ready day's window could be deleted.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('e',64) WHERE dataset_id={datasetId}", GuardStates,
            "A partially ready dataset was published.");
        await SqlAsync(connectionString, $"UPDATE ml.historical_dataset_days SET status='ready',ready_at=now() WHERE dataset_id={datasetId} AND as_of_date_exclusive='2024-01-02'");
        await SqlAsync(connectionString, $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('e',64) WHERE dataset_id={datasetId}");
        Check(await ScalarAsync<string>(connectionString, $"SELECT status FROM ml.historical_player_datasets WHERE dataset_id={datasetId}") == "published",
            "A fully complete synthetic dataset could not be sealed.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_player_datasets SET manifest_hash=repeat('f',64) WHERE dataset_id={datasetId}", GuardStates,
            "An immutable published dataset manifest was changed.");
        await RejectSqlAsync(connectionString, $"DELETE FROM ml.historical_dataset_days WHERE dataset_id={datasetId}", GuardStates.Concat(["23001"]).ToArray(),
            "A published dataset lost its day manifest.");

        HistoricalPlayerDayRecord PlayerDay(long playerId, DateOnly date, long? annualId, string status, int included) =>
            new() { DatasetId = datasetId, AsOfDateExclusive = date, PlayerId = playerId, AnnualCardId = annualId,
                Status = status, IncludedPlayerGames = included, CoverageStatus = "complete", InputHash = Hash('d'),
                ResultHash = Hash('e'), DaysSinceLastObservation = included == 0 ? null : 1,
                DaysSinceLastParticipation = playerId == fixture.NewPlayerId && included > 0 ? 1 : null };
    }

    private static async Task VerifyJobsAsync(string connectionString, Fixture fixture, long sourceId, long datasetId)
    {
        await using var db = Context(connectionString);
        var job = new HistoricalDatasetJobRecord { SeasonEndYear = 2024, FromDate = Day(1), ToDate = Day(2),
            ReferencePublicationId = fixture.ReferencePublicationId, ProfileId = fixture.DailyProfileId,
            SourceId = sourceId, DatasetId = datasetId, IdempotencyKey = "historical-foundation-fixture" };
        db.Add(job); await db.SaveChangesAsync();
        Check(await db.Set<HistoricalDatasetJobRecord>().CountAsync() == 1,
            "Persisting a request skeleton scheduled or duplicated production.");
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,
                profile_id,idempotency_key,status)
            VALUES(2024,'2024-01-01','2024-01-02',{fixture.ReferencePublicationId},{fixture.DailyProfileId},
                'historical-foundation-fixture','queued')
            """, ["23505"], "A repeated job key created duplicate work.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_dataset_jobs SET last_completed_date='2024-01-03' WHERE job_id={job.JobId}", GuardStates,
            "A job accepted a checkpoint beyond its requested range.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.historical_dataset_jobs SET reference_publication_id={fixture.TargetPublicationId} WHERE job_id={job.JobId}", GuardStates,
            "A job accepted a different or invalid annual dependency.");
    }

    private static async Task VerifyRollbackGuardAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        var previous = "20261029140337_AddAnnualCardManagement";
        var rejected = false;
        try { await db.GetService<IMigrator>().MigrateAsync(previous); }
        catch (PostgresException exception) when (GuardStates.Contains(exception.SqlState)) { rejected = true; }
        Check(rejected && await db.Set<HistoricalCardSourceRecord>().CountAsync() == 1,
            "Historical rollback discarded stored source/dataset audit records.");
    }

    private static async Task VerifyExcludedSourceAsync(string connectionString, ServiceProvider provider,
        Fixture fixture, long originalSourceId, long originalDatasetId)
    {
        // The review and new raw capture are deliberate synthetic fixture preparation;
        // preservation is measured after setup and before the historical layer writes.
        await using (var db = Context(connectionString))
        {
            db.Add(new DataReviewCase { GameId = fixture.FirstGameId,
                SourceSnapshotId = (await db.SourceSnapshots.SingleAsync()).SnapshotId,
                SourceFingerprint = Hash('4'), SourceJson = "{}", DraftJson = "[]", Status = "pending",
                IsCurrent = true, KeepsApprovedData = true });
            await db.SaveChangesAsync();
        }
        var snapshot = await Store(provider, store => store.CaptureAsync(new("annual", 2024, null,
            [fixture.KnownPlayerId, fixture.NewPlayerId], [fixture.FirstGameId, fixture.SecondGameId],
            true, "historical-fixture-target-catalogue", true, [fixture.KnownPlayerId, fixture.NewPlayerId],
            "historical-fixture-target-universe", ReviewPolicy: "exclude_pending_reviews_v1")));
        Check(snapshot.SnapshotId != fixture.SnapshotId && snapshot.Capture.Rows.Count == 2
            && snapshot.Capture.Rows.All(row => row.Game.GameId == fixture.SecondGameId)
            && snapshot.Capture.ExcludedGames!.Single().PlayerIds.ToHashSet().SetEquals(
                [fixture.KnownPlayerId, fixture.NewPlayerId]),
            "Excluded review preparation lost its frozen whole-game roster or retained reviewed observations.");
        var before = await ExistingFingerprintAsync(connectionString);
        await using var context = Context(connectionString);
        var source = new HistoricalCardSourceRecord { SeasonEndYear = 2024, SnapshotId = snapshot.SnapshotId,
            SourceHash = snapshot.InputHash, GameCount = 2, ObservationCount = 2 };
        context.Add(source); await context.SaveChangesAsync();
        context.AddRange(new HistoricalCardSourceGameRecord { SourceId = source.SourceId,
                GameId = fixture.FirstGameId, GameDate = Day(1), IsExcluded = true,
                RosterPlayerIds = [fixture.KnownPlayerId, fixture.NewPlayerId], RowHash = Hash('5') },
            new HistoricalCardSourceGameRecord { SourceId = source.SourceId,
                GameId = fixture.SecondGameId, GameDate = Day(2), IsExcluded = false,
                RosterPlayerIds = [fixture.KnownPlayerId, fixture.NewPlayerId], RowHash = Hash('6') });
        await context.SaveChangesAsync();
        await SqlAsync(connectionString, $"UPDATE ml.historical_card_sources SET status='ready',sealed_at=now() WHERE source_id={source.SourceId}");
        var dataset = new HistoricalPlayerDatasetRecord { SourceId = source.SourceId, SeasonEndYear = 2024,
            ReferencePublicationId = fixture.ReferencePublicationId, ProfileId = fixture.DailyProfileId,
            FromDate = Day(1), ToDate = Day(2), DatasetHash = Hash('7'), ExpectedDayCount = 2,
            ExpectedPlayerDayCount = 3 };
        context.Add(dataset); await context.SaveChangesAsync();
        context.AddRange(new HistoricalDatasetDayRecord { DatasetId = dataset.DatasetId, AsOfDateExclusive = Day(1),
                Status = "pending", ExpectedPlayerCount = 1 },
            new HistoricalDatasetDayRecord { DatasetId = dataset.DatasetId, AsOfDateExclusive = Day(2),
                Status = "building", ExpectedPlayerCount = 2 });
        await context.SaveChangesAsync();
        var players = new[] { new HistoricalPlayerDayRecord { DatasetId = dataset.DatasetId,
                AsOfDateExclusive = Day(2), PlayerId = fixture.KnownPlayerId, AnnualCardId = fixture.AnnualCardId,
                Status = "no_usable_history", IncludedPlayerGames = 0, ExcludedPlayerGames = 1,
                CoverageStatus = "all_observed_games_excluded", InputHash = Hash('8'), ResultHash = Hash('9') },
            new HistoricalPlayerDayRecord { DatasetId = dataset.DatasetId,
                AsOfDateExclusive = Day(2), PlayerId = fixture.NewPlayerId, AnnualCardId = null,
                Status = "no_usable_history", IncludedPlayerGames = 0, ExcludedPlayerGames = 1,
                CoverageStatus = "all_observed_games_excluded", InputHash = Hash('a'), ResultHash = Hash('b') } };
        context.AddRange(players); await context.SaveChangesAsync();
        foreach (var player in players)
        foreach (short size in new short[] { 0, 5, 10, 20 })
            context.Add(new HistoricalPlayerWindowRecord { PlayerDayId = player.PlayerDayId,
                WindowSize = size, HalfLife = size == 0 ? null : size,
                PlayedGameIds = size == 0 ? null : [], RosterGameIds = size == 0 ? null : [] });
        await context.SaveChangesAsync();
        foreach (var player in players)
        foreach (short size in new short[] { 0, 5, 10, 20 })
        foreach (var scope in new[] { "H1", "H2" })
            context.Add(new HistoricalPlayerWindowHalfRecord { PlayerDayId = player.PlayerDayId,
                WindowSize = size, Scope = scope });
        await context.SaveChangesAsync();
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.historical_player_windows SET games_observed=1,roster_game_ids=ARRAY[{fixture.FirstGameId}]::bigint[],
                first_observed_date='2024-01-01',latest_observed_date='2024-01-01'
            WHERE player_day_id={players[1].PlayerDayId} AND window_size=5
            """, GuardStates, "An excluded game's roster visibility allowed its statistics into a historical form window.");
        await SqlAsync(connectionString, $"UPDATE ml.historical_dataset_days SET status='ready',ready_at=now() WHERE dataset_id={dataset.DatasetId} AND as_of_date_exclusive='2024-01-02'");
        context.ChangeTracker.Clear();
        var newcomer = await context.Set<HistoricalPlayerDayRecord>().SingleAsync(row =>
            row.DatasetId == dataset.DatasetId && row.PlayerId == fixture.NewPlayerId);
        Check(newcomer.Status == "no_usable_history" && newcomer.ExcludedPlayerGames == 1
            && newcomer.IncludedPlayerGames == 0 && newcomer.AnnualCardId is null
            && newcomer.CoverageStatus == "all_observed_games_excluded",
            "A newcomer known only through an excluded roster disappeared or became usable zero history.");
        Check((await context.Set<HistoricalDatasetDayRecord>().SingleAsync(row => row.DatasetId == dataset.DatasetId
                && row.AsOfDateExclusive == Day(2))).Status == "ready"
            && await context.Set<HistoricalPlayerDayRecord>().CountAsync(row => row.DatasetId == dataset.DatasetId) == 2,
            "An excluded-only prefix could not seal its complete expected player set.");
        Check(!(await context.Set<HistoricalCardSourceGameRecord>().SingleAsync(row =>
                row.SourceId == originalSourceId && row.GameId == fixture.FirstGameId)).IsExcluded
            && (await context.Set<HistoricalCardSourceRecord>().SingleAsync(row => row.SourceId == originalSourceId)).SnapshotId == fixture.SnapshotId
            && (await context.Set<HistoricalPlayerDatasetRecord>().SingleAsync(row => row.DatasetId == originalDatasetId)).Status == "published",
            "A new review/source version changed an older frozen source or published dataset.");
        Check(await ExistingFingerprintAsync(connectionString) == before,
            "Historical exclusion-layer writes changed canonical records, raw snapshots or existing card artifacts.");
    }

    private static async Task<Fixture> SeedAsync(string connectionString, ServiceProvider provider)
    {
        long knownId, newId, firstGameId, secondGameId;
        await using (var db = Context(connectionString))
        {
            var previous = new Season { StartYear = 2022, EndYear = 2023, Label = "Historical prior fixture" };
            var target = new Season { StartYear = 2023, EndYear = 2024, Label = "Historical target fixture" };
            var known = new Player { FullName = "Historical known fixture", BrefPlayerId = "histknown01" };
            var newcomer = new Player { FullName = "Historical newcomer fixture", BrefPlayerId = "histnew01" };
            var home = new Franchise { Name = "Historical home fixture" };
            var away = new Franchise { Name = "Historical away fixture" };
            var run = new ScrapeRun { Mode = "manual", ParserVersion = "historical-storage-fixture", Status = "succeeded" };
            db.AddRange(previous, target, known, newcomer, home, away, run); await db.SaveChangesAsync();
            var homeTeam = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = home.FranchiseId,
                BrefCode = "HSH", Name = home.Name };
            var awayTeam = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = away.FranchiseId,
                BrefCode = "HSA", Name = away.Name };
            var source = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion, HttpStatus = 200,
                Url = "https://example.invalid/historical-fixture", BodySha256 = Hash('a'), RawHtmlPath = "historical-fixture.html" };
            db.AddRange(homeTeam, awayTeam, source); await db.SaveChangesAsync();
            firstGameId = await AddGameAsync(db, target, homeTeam, awayTeam, source, known, newcomer, Day(1), true);
            secondGameId = await AddGameAsync(db, target, homeTeam, awayTeam, source, known, newcomer, Day(2), false);
            knownId = known.PlayerId; newId = newcomer.PlayerId;
        }
        var referenceSnapshot = await Store(provider, store => store.CaptureAsync(new("annual", 2023, null, [knownId], [],
            true, "historical-fixture-prior-catalogue", true, [knownId], "historical-fixture-prior-universe")));
        var annualCard = await Store(provider, store => store.CalculateSeasonAsync(referenceSnapshot.SnapshotId, knownId));
        var reference = await Store(provider, store => store.PublishAsync(new(referenceSnapshot.SnapshotId,
            [new(knownId, AnnualCardId: annualCard.CardId)])));
        var snapshot = await Store(provider, store => store.CaptureAsync(new("annual", 2024, null, [knownId, newId],
            [firstGameId, secondGameId], true, "historical-fixture-target-catalogue", true,
            [knownId, newId], "historical-fixture-target-universe")));
        // A target-season draft tests reference rejection without publishing or producing its annual cards.
        long targetPublicationId;
        await using (var db = Context(connectionString))
        {
            var annualProfile = await Store(provider, store => store.EnsureProfileAsync("annual"));
            var draft = new CardPublicationRecord { Kind = "annual", SeasonEndYear = 2024,
                ProfileId = annualProfile.ProfileId, SnapshotId = snapshot.SnapshotId,
                ExpectedPlayerIds = [knownId, newId], ManifestHash = Hash('f') };
            db.Add(draft); await db.SaveChangesAsync(); targetPublicationId = draft.PublicationId;
        }
        var dailyProfile = await Store(provider, store => store.EnsureProfileAsync("daily"));
        Check(snapshot.Capture.Rows.Count == 4 && snapshot.Capture.QualityStatus == "accepted",
            "The synthetic raw-season fixture is not a complete accepted source.");
        return new(knownId, newId, firstGameId, secondGameId, snapshot.SnapshotId,
            reference.PublicationId, annualCard.CardId, dailyProfile.ProfileId, annualCard.ProfileId, targetPublicationId, snapshot.InputHash);
    }

    private static async Task<long> AddGameAsync(NbaDbContext db, Season season, TeamSeason home, TeamSeason away,
        SourceSnapshot source, Player known, Player newcomer, DateOnly date, bool knownDnp)
    {
        var game = new Game { SeasonId = season.SeasonId, GameDate = date, Status = "final",
            GameType = "regular_season", CountsTowardRegularSeason = true, OvertimeCount = 0 };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home" },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away" });
        for (short scope = 0; scope <= 4; scope++)
            db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        db.AddRange(new GamePlayer { GameId = game.GameId, TeamSeasonId = home.TeamSeasonId, PlayerId = known.PlayerId,
                ParticipationStatus = knownDnp ? ParticipationStatuses.Dnp : ParticipationStatuses.Played, IsStarter = knownDnp ? null : true },
            new GamePlayer { GameId = game.GameId, TeamSeasonId = away.TeamSeasonId, PlayerId = newcomer.PlayerId,
                ParticipationStatus = ParticipationStatuses.Played, IsStarter = false });
        await db.SaveChangesAsync();
        foreach (var (player, team, dnp) in new[] { (known, home, knownDnp), (newcomer, away, false) })
        for (short scope = 1; scope <= 4; scope++)
            db.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = player.PlayerId,
                TeamSeasonId = team.TeamSeasonId, ScopeNo = scope, SourceSnapshotId = source.SnapshotId,
                ParticipatedInScope = !dnp, SecondsPlayed = dnp ? null : 600,
                Fgm = dnp ? null : 2, Fga = dnp ? null : 4, Fg3m = dnp ? null : 0, Fg3a = dnp ? null : 1,
                Ftm = dnp ? null : 1, Fta = dnp ? null : 2, Orb = dnp ? null : 0, Drb = dnp ? null : 0,
                Trb = dnp ? null : 0, Ast = dnp ? null : 0, Stl = dnp ? null : 0, Blk = dnp ? null : 0,
                Tov = dnp ? null : 0, Pf = dnp ? null : 0, Pts = dnp ? null : 5 });
        await db.SaveChangesAsync();
        return game.GameId;
    }

    private static async Task<string> ExistingFingerprintAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var list = new NpgsqlCommand("""
            SELECT table_schema,table_name FROM information_schema.tables
            WHERE table_type='BASE TABLE' AND (table_schema='nba'
                OR (table_schema='ml' AND table_name NOT LIKE 'historical_%'))
            ORDER BY table_schema,table_name
            """, connection);
        var tables = new List<(string Schema, string Table)>();
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var fingerprints = new List<string>();
        foreach (var (schema, table) in tables)
        {
            var identifier = '"' + schema.Replace("\"", "\"\"", StringComparison.Ordinal) + "\".\""
                + table.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
            await using var query = new NpgsqlCommand("SELECT count(*)::text || ':' || md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM "
                + identifier + " t) rows", connection);
            fingerprints.Add(schema + '.' + table + ':' + (string)(await query.ExecuteScalarAsync())!);
        }
        return string.Join('|', fingerprints);
    }

    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<T> Store<T>(ServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection); return (T)(await command.ExecuteScalarAsync())!;
    }
    private static async Task SqlAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection); await command.ExecuteNonQueryAsync();
    }
    private static async Task RejectSqlAsync(string connectionString, string sql, IReadOnlyList<string> states, string message)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var rejected = false;
        try { await using var command = new NpgsqlCommand(sql, connection, transaction); await command.ExecuteNonQueryAsync(); }
        catch (PostgresException exception) when (states.Contains(exception.SqlState)) { rejected = true; }
        finally { await transaction.RollbackAsync(); }
        Check(rejected, message);
    }
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static string Hash(char value) => new(value, 64);
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private sealed record Fixture(long KnownPlayerId, long NewPlayerId, long FirstGameId, long SecondGameId,
        long SnapshotId, long ReferencePublicationId, long AnnualCardId, long DailyProfileId, long AnnualProfileId,
        long TargetPublicationId, string SnapshotHash);
}
