using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Durable admission only: no historical consumer or real season generation is started.</summary>
internal static class HistoricalDatasetQueueVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical queue verification requires an isolated test database.");
        var name = Prefix + "hqueue_" + Guid.NewGuid().ToString("N")[..10];
        _checks = 0;
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var provider = Provider(isolated);
            var fixture = await SeedAsync(isolated, provider);
            var request = new EnqueueHistoricalDatasetRequest(2024, fixture.SourceId, fixture.ReferenceId,
                Day(1), Day(3), "historical-original");
            await InvalidRequestsAsync(isolated, provider, fixture, request);
            await AtomicFailureAsync(isolated, provider, request);
            var job = await OriginalAndReplayAsync(isolated, provider, fixture, request);
            await AdmissionAsync(isolated, provider, fixture, request, job);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical queue verification passed: {_checks} isolated checks for atomic durable requests, pinned calendars, replay, restart persistence, cross-kind admission and failure/cancellation rollback.");
    }

    private static async Task InvalidRequestsAsync(string connection, IServiceProvider provider, Fixture fixture,
        EnqueueHistoricalDatasetRequest request)
    {
        var before = await FingerprintAsync(connection);
        foreach (var invalid in new[]
        {
            request with { IdempotencyKey = " " }, request with { IdempotencyKey = new('x', 161) },
            request with { SourceId = 0 }, request with { SourceId = long.MaxValue },
            request with { SourceId = fixture.UnsealedSourceId }, request with { ReferencePublicationId = long.MaxValue },
            request with { ReferencePublicationId = fixture.DraftId }, request with { SeasonEndYear = 2023 },
            request with { SeasonEndYear = 2027 }, request with { FromDate = Day(3), ToDate = Day(1) },
            request with { FromDate = new(2022, 1, 1) }, request with { FromDate = Day(10), ToDate = Day(12) }
        }) await Rejected(() => Queue(provider, q => q.EnqueueAsync(invalid)), "An invalid historical request was admitted.");
        await Rejected(() => Queue(provider, q => q.GetJobAsync(long.MaxValue)), "An unknown historical request was returned.");
        Check(await FingerprintAsync(connection) == before,
            "Rejected historical selection wrote a profile, dataset, job or source artifact.");
    }

    private static async Task AtomicFailureAsync(string connection, IServiceProvider provider, EnqueueHistoricalDatasetRequest request)
    {
        var before = await FingerprintAsync(connection);
        await Sql(connection, """
            CREATE FUNCTION public.reject_hqueue_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Synthetic historical request insert failure' USING ERRCODE='P0001'; END; $$;
            CREATE TRIGGER reject_hqueue_fixture BEFORE INSERT ON ml.historical_dataset_jobs
            FOR EACH ROW EXECUTE FUNCTION public.reject_hqueue_fixture();
            """);
        try { await Throws<DbUpdateException>(() => Queue(provider, q => q.EnqueueAsync(request)), "Job insert failure was swallowed."); }
        finally { await Sql(connection, "DROP TRIGGER reject_hqueue_fixture ON ml.historical_dataset_jobs; DROP FUNCTION public.reject_hqueue_fixture();"); }
        Check(await FingerprintAsync(connection) == before, "Failed enqueue committed its newly prepared profile or dataset.");
        await Sql(connection, """
            CREATE FUNCTION public.pause_hqueue_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_sleep(5); RETURN NEW; END; $$;
            CREATE TRIGGER pause_hqueue_fixture BEFORE INSERT ON ml.historical_dataset_jobs
            FOR EACH ROW EXECUTE FUNCTION public.pause_hqueue_fixture();
            """);
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var writing = Queue(provider, q => q.EnqueueAsync(request, cancellation.Token));
            var paused = false; var deadline = DateTimeOffset.UtcNow.AddSeconds(7);
            while (!writing.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                paused = await Scalar<bool>(connection, "SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE datname=current_database() AND wait_event='PgSleep' AND query LIKE '%historical_dataset_jobs%')");
                if (paused) break;
                await Task.Delay(20);
            }
            cancellation.Cancel();
            await Throws<OperationCanceledException>(async () => await writing, "Enqueue ignored in-flight cancellation.");
            Check(paused, "The cancellation fixture did not reach the job insert after dataset/profile preparation.");
        }
        finally { await Sql(connection, "DROP TRIGGER pause_hqueue_fixture ON ml.historical_dataset_jobs; DROP FUNCTION public.pause_hqueue_fixture();"); }
        Check(await FingerprintAsync(connection) == before, "Cancelled enqueue left a dataset, calculation profile or job.");
    }

    private static async Task<HistoricalDatasetJobInfo> OriginalAndReplayAsync(string connection, IServiceProvider provider,
        Fixture fixture, EnqueueHistoricalDatasetRequest request)
    {
        var preserved = await FingerprintAsync(connection, outputsOnly: true);
        var pair = await Task.WhenAll(Queue(provider, q => q.EnqueueAsync(request)), Queue(provider, q => q.EnqueueAsync(request)));
        var job = pair[0];
        Check(pair.All(x => x.JobId == job.JobId && x.Dataset.DatasetId == job.Dataset.DatasetId),
            "Concurrent same-key admission created multiple historical requests or envelopes.");
        Check(job.Status == "queued" && job.IdempotencyKey == request.IdempotencyKey && job.ParentJobId is null
            && job.StartedAt is null && job.CompletedAt is null && job.LastCompletedDate is null,
            "A new durable request started production or fabricated progress.");
        Check(job.Dataset.SourceId == fixture.SourceId && job.Dataset.ReferencePublicationId == fixture.ReferenceId
            && job.Dataset.SeasonEndYear == 2024 && job.Dataset.FromDate == Day(1) && job.Dataset.ToDate == Day(3)
            && job.Dataset.Status == "building" && job.Dataset.ExpectedDayCount == 3 && job.Dataset.ExpectedPlayerDayCount == 5
            && job.Dataset.Days.Select(x => x.ExpectedPlayerCount).SequenceEqual([1, 2, 2])
            && job.Dataset.Days.All(x => x.Status == "pending"),
            "The durable receipt did not pin the exact source/reference/profile/range and prefix calendar.");
        await using (var db = Context(connection))
        {
            Check(await db.HistoricalDatasetJobs.CountAsync() == 1 && await db.HistoricalPlayerDatasets.CountAsync() == 1
                && await db.CardProfiles.CountAsync(x => x.Kind == "daily") == 1,
                "Admission duplicated the profile, dataset or durable request.");
            Check(await db.HistoricalDatasetDays.CountAsync() == 0 && await db.HistoricalPlayerDays.CountAsync() == 0
                && await db.PlayerDailyStates.CountAsync() == 0 && await db.DailyCardJobs.CountAsync() == 0
                && await db.AnnualCardJobs.CountAsync() == 0, "Admission produced day results or legacy jobs.");
        }
        Check(await FingerprintAsync(connection, outputsOnly: true) == preserved,
            "Enqueue modified raw snapshots, canonical rows, card results, publications or historical numeric layers.");
        var before = await FingerprintAsync(connection);
        var replay = await Queue(provider, q => q.EnqueueAsync(request));
        Check(JsonSerializer.Serialize(replay) == JsonSerializer.Serialize(job), "Same-key replay replaced the immutable request receipt.");
        await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(request with { ToDate = Day(2) })),
            "The same request key was rebound to a different range.");
        await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(request with { IdempotencyKey = "other-key-same-dataset" })),
            "A different key created a second original job for the same dataset.");
        await using (var restarted = Provider(connection))
            Check(JsonSerializer.Serialize(await Queue(restarted, q => q.GetJobAsync(job.JobId))) == JsonSerializer.Serialize(job),
                "The request disappeared or changed after creating a fresh service provider.");
        await Service(provider, async scope =>
        {
            Check(await scope.GetRequiredService<IAnnualCardJobProcessor>().ProcessNextAsync(CancellationToken.None) is null
                && await scope.GetRequiredService<IDailyCardJobProcessor>().ProcessNextAsync(CancellationToken.None) is null,
                "A legacy processor consumed a historical request before its worker implementation.");
            return true;
        });
        Check(await FingerprintAsync(connection) == before, "Replay, read, rejection or legacy polling wrote data.");
        await Sql(connection, $"UPDATE nba.games SET game_date='2024-01-08' WHERE game_id={fixture.LastGameId}");
        before = await FingerprintAsync(connection);
        Check(JsonSerializer.Serialize(await Queue(provider, q => q.GetJobAsync(job.JobId))) == JsonSerializer.Serialize(job),
            "Request browsing rebuilt the calendar from corrected current canonical dates.");
        Check(await FingerprintAsync(connection) == before, "Frozen request browsing wrote data after a canonical correction.");
        return job;
    }

    private static async Task AdmissionAsync(string connection, IServiceProvider provider, Fixture fixture,
        EnqueueHistoricalDatasetRequest original, HistoricalDatasetJobInfo first)
    {
        await StopHistorical(connection, first.JobId);
        var annualParent = await Annual(provider, a => a.StartAsync(new(2024, "annual-parent")));
        await Annual(provider, a => a.CancelAsync(annualParent.JobId));
        var dailyParent = await Daily(provider, d => d.StartAsync(new(2024, Day(1), Day(2), fixture.ReferenceId, "daily-parent")));
        await Daily(provider, d => d.CancelAsync(dailyParent.JobId));
        var second = await Queue(provider, q => q.EnqueueAsync(original with { FromDate = Day(2), IdempotencyKey = "historical-second" }));
        var terminalBusyBefore = await FingerprintAsync(connection);
        var terminalWhileBusy = await Queue(provider, q => q.EnqueueAsync(original));
        Check(terminalWhileBusy.JobId == first.JobId && terminalWhileBusy.Status == "cancelled"
            && await FingerprintAsync(connection) == terminalBusyBefore,
            "A terminal same-key receipt was replaced or rejected while another historical request was active.");
        foreach (var status in new[] { "queued", "capturing", "running", "cancel_requested" })
        {
            await Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='{status}' WHERE job_id={second.JobId}");
            var before = await FingerprintAsync(connection);
            await Throws<DailyCardJobConflictException>(() => Annual(provider, a => a.StartAsync(new(2024, "annual-blocked-" + status))), "Annual admission ignored an active historical request.");
            await Throws<DailyCardJobConflictException>(() => Daily(provider, d => d.StartAsync(new(2024, Day(1), Day(2), fixture.ReferenceId, "daily-blocked-" + status))), "Daily admission ignored an active historical request.");
            await Throws<DailyCardJobConflictException>(() => Annual(provider, a => a.RetryAsync(annualParent.JobId, new("annual-retry-blocked-" + status))), "Annual retry ignored historical admission.");
            await Throws<DailyCardJobConflictException>(() => Daily(provider, d => d.RetryAsync(dailyParent.JobId, new("daily-retry-blocked-" + status))), "Daily retry ignored historical admission.");
            await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(original with { FromDate = Day(3), IdempotencyKey = "historical-blocked-" + status })), "Historical admission allowed a second active job.");
            Check(await FingerprintAsync(connection) == before, "Rejected cross-kind admission wrote a job or partial dependencies.");
        }
        await StopHistorical(connection, second.JobId);
        var terminalBefore = await FingerprintAsync(connection);
        var terminal = await Queue(provider, q => q.EnqueueAsync(original));
        Check(terminal.JobId == first.JobId && terminal.Status == "cancelled" && terminal.CompletedAt.HasValue,
            "Terminal same-key replay silently started a replacement job.");
        await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(original with { IdempotencyKey = "terminal-new-key" })), "A stopped dataset was restarted as a fresh original instead of explicit retry.");
        Check(await FingerprintAsync(connection) == terminalBefore, "Terminal replay changed prior request audit.");
        var candidate = original with { FromDate = Day(3), IdempotencyKey = "while-legacy-active" };
        var annual = await Annual(provider, a => a.StartAsync(new(2024, "annual-blocker")));
        var terminalAnnualBefore = await FingerprintAsync(connection);
        var terminalWhileAnnualBusy = await Queue(provider, q => q.EnqueueAsync(original));
        Check(terminalWhileAnnualBusy.JobId == first.JobId && terminalWhileAnnualBusy.Status == "cancelled"
            && await FingerprintAsync(connection) == terminalAnnualBefore,
            "A terminal same-key receipt was blocked or rewritten while an annual request was active.");
        foreach (var status in new[] { "queued", "capturing", "running", "cancel_requested" })
        {
            await Sql(connection, $"UPDATE ml.annual_card_jobs SET status='{status}' WHERE job_id={annual.JobId}");
            var before = await FingerprintAsync(connection);
            await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(candidate)), "Historical admission ignored an active annual job.");
            Check(await FingerprintAsync(connection) == before, "Annual-blocked historical admission changed dependencies.");
        }
        await Sql(connection, $"UPDATE ml.annual_card_jobs SET status='cancelled',completed_at=now() WHERE job_id={annual.JobId}");
        var daily = await Daily(provider, d => d.StartAsync(new(2024, Day(1), Day(2), fixture.ReferenceId, "daily-blocker")));
        foreach (var status in new[] { "queued", "running", "cancel_requested" })
        {
            await Sql(connection, $"UPDATE ml.daily_card_jobs SET status='{status}' WHERE job_id={daily.JobId}");
            var before = await FingerprintAsync(connection);
            await Throws<DailyCardJobConflictException>(() => Queue(provider, q => q.EnqueueAsync(candidate)), "Historical admission ignored an active daily job.");
            Check(await FingerprintAsync(connection) == before, "Daily-blocked historical admission changed dependencies.");
        }
        await Sql(connection, $"UPDATE ml.daily_card_jobs SET status='cancelled',completed_at=now() WHERE job_id={daily.JobId}");
        await RaceAsync(connection, provider, original with { ToDate = Day(2), IdempotencyKey = "race-annual-historical" }, fixture.ReferenceId, annual: true);
        await RaceAsync(connection, provider, original with { ToDate = Day(1), IdempotencyKey = "race-daily-historical" }, fixture.ReferenceId, annual: false);
    }

    private static async Task RaceAsync(string connection, IServiceProvider provider, EnqueueHistoricalDatasetRequest request,
        long referenceId, bool annual)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Try(Func<Task> action) { await gate.Task; try { await action(); return true; } catch (DailyCardJobConflictException) { return false; } }
        var historical = Try(async () => await Queue(provider, q => q.EnqueueAsync(request)));
        var legacy = Try(async () =>
        {
            if (annual) await Annual(provider, a => a.StartAsync(new(2024, "race-annual")));
            else await Daily(provider, d => d.StartAsync(new(2024, Day(1), Day(2), referenceId, "race-daily")));
        });
        gate.SetResult();
        var results = await Task.WhenAll(historical, legacy);
        Check(results.Count(x => x) == 1 && await Scalar<long>(connection, "SELECT (SELECT count(*) FROM ml.historical_dataset_jobs WHERE status IN ('queued','capturing','running','cancel_requested')) + (SELECT count(*) FROM ml.annual_card_jobs WHERE status IN ('queued','capturing','running','cancel_requested')) + (SELECT count(*) FROM ml.daily_card_jobs WHERE status IN ('queued','running','cancel_requested'))") == 1,
            "Cross-kind concurrent admission queued two active production requests.");
        await Sql(connection, "UPDATE ml.historical_dataset_jobs SET status='cancelled',completed_at=now() WHERE status='queued'; UPDATE ml.annual_card_jobs SET status='cancelled',completed_at=now() WHERE status='queued'; UPDATE ml.daily_card_jobs SET status='cancelled',completed_at=now() WHERE status='queued';");
    }

    private static async Task<Fixture> SeedAsync(string connection, IServiceProvider provider)
    {
        long knownId, newcomerId; long[] gameIds;
        await using (var db = Context(connection))
        {
            var prior = new Season { StartYear = 2022, EndYear = 2023, Label = "Queue prior" };
            var season = new Season { StartYear = 2023, EndYear = 2024, Label = "Queue target" };
            var known = new Player { FullName = "Queue known", BrefPlayerId = "qknown01" };
            var newcomer = new Player { FullName = "Queue newcomer", BrefPlayerId = "qnew01" };
            var home = new Franchise { Name = "Queue home" }; var away = new Franchise { Name = "Queue away" };
            db.AddRange(prior, season, known, newcomer, home, away); await db.SaveChangesAsync();
            var homeTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "QHM", Name = home.Name };
            var awayTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "QAW", Name = away.Name };
            db.AddRange(homeTeam, awayTeam); await db.SaveChangesAsync();
            var games = new List<long>();
            foreach (var index in new[] { 1, 2, 3 })
            {
                var game = new Game { SeasonId = season.SeasonId, GameDate = Day(index), Status = "final", GameType = "regular_season", CountsTowardRegularSeason = true, OvertimeCount = 0 };
                db.Add(game); await db.SaveChangesAsync(); games.Add(game.GameId);
                db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = homeTeam.TeamSeasonId, Side = "home" },
                    new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = awayTeam.TeamSeasonId, Side = "away" });
                await db.SaveChangesAsync();
                db.Add(new GamePlayer { GameId = game.GameId, PlayerId = index == 1 ? newcomer.PlayerId : known.PlayerId,
                    TeamSeasonId = homeTeam.TeamSeasonId, ParticipationStatus = "unknown" });
                await db.SaveChangesAsync();
            }
            knownId = known.PlayerId; newcomerId = newcomer.PlayerId; gameIds = games.ToArray();
        }
        var priorSnapshot = await Cards(provider, s => s.CaptureAsync(new("annual", 2023, null, [knownId], [], true, "queue-prior-catalogue", true, [knownId], "queue-prior-players")));
        var card = await Cards(provider, s => s.CalculateSeasonAsync(priorSnapshot.SnapshotId, knownId));
        var reference = await Cards(provider, s => s.PublishAsync(new(priorSnapshot.SnapshotId, [new(knownId, AnnualCardId: card.CardId)])));
        var snapshot = await Cards(provider, s => s.CaptureAsync(new("annual", 2024, null, [knownId, newcomerId], gameIds, true,
            "queue-target-catalogue", true, [knownId, newcomerId], "queue-target-players", ReviewPolicy: "exclude_pending_reviews_v1")));
        await using var context = Context(connection);
        var source = new HistoricalCardSourceRecord { SeasonEndYear = 2024, SnapshotId = snapshot.SnapshotId, SourceHash = snapshot.InputHash, GameCount = 3, ObservationCount = 3 };
        context.Add(source); await context.SaveChangesAsync();
        foreach (var (gameId, index) in gameIds.Select((id, i) => (id, i)))
            context.Add(new HistoricalCardSourceGameRecord { SourceId = source.SourceId, GameId = gameId, GameDate = Day(index + 1),
                RosterPlayerIds = [index == 0 ? newcomerId : knownId], RowHash = new('b', 64) });
        await context.SaveChangesAsync();
        await Sql(connection, $"UPDATE ml.historical_card_sources SET status='ready',sealed_at=now() WHERE source_id={source.SourceId}");
        var unsealedSnapshot = await Cards(provider, s => s.CaptureAsync(new("annual", 2024, null, [knownId, newcomerId], gameIds, true,
            "queue-target-unsealed-catalogue", true, [knownId, newcomerId], "queue-target-players", ReviewPolicy: "exclude_pending_reviews_v1")));
        var unsealed = new HistoricalCardSourceRecord { SeasonEndYear = 2024, SnapshotId = unsealedSnapshot.SnapshotId,
            SourceHash = unsealedSnapshot.InputHash, GameCount = 3, ObservationCount = 3 };
        var draft = new CardPublicationRecord { Kind = "annual", SeasonEndYear = 2023, ProfileId = card.ProfileId,
            SnapshotId = priorSnapshot.SnapshotId, ExpectedPlayerIds = [knownId], ManifestHash = new('f', 64) };
        context.AddRange(unsealed, draft); await context.SaveChangesAsync();
        return new(source.SourceId, reference.PublicationId, draft.PublicationId, unsealed.SourceId, gameIds[^1]);
    }

    private static ServiceProvider Provider(string connection)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(configuration);
        services.AddSingleton<TimeProvider>(new Clock()); return services.BuildServiceProvider();
    }
    private sealed class Clock : TimeProvider { public override DateTimeOffset GetUtcNow() => new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero); }
    private sealed record Fixture(long SourceId, long ReferenceId, long DraftId, long UnsealedSourceId, long LastGameId);
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static NbaDbContext Context(string connection)
    {
        var builder = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(builder); return new(builder.Options);
    }
    private static async Task<T> Service<T>(IServiceProvider provider, Func<IServiceProvider, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static Task<T> Queue<T>(IServiceProvider p, Func<IHistoricalDatasetQueue, Task<T>> action) => Service(p, s => action(s.GetRequiredService<IHistoricalDatasetQueue>()));
    private static Task<T> Cards<T>(IServiceProvider p, Func<ICardPersistenceStore, Task<T>> action) => Service(p, s => action(s.GetRequiredService<ICardPersistenceStore>()));
    private static Task<T> Annual<T>(IServiceProvider p, Func<IAnnualCardManagementService, Task<T>> action) => Service(p, s => action(s.GetRequiredService<IAnnualCardManagementService>()));
    private static Task<T> Daily<T>(IServiceProvider p, Func<IDailyCardManagementService, Task<T>> action) => Service(p, s => action(s.GetRequiredService<IDailyCardManagementService>()));
    private static Task StopHistorical(string c, long id) => Sql(c, $"UPDATE ml.historical_dataset_jobs SET status='cancelled',completed_at=now() WHERE job_id={id}");
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
    private static async Task<T> Scalar<T>(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, c); return (T)(await cmd.ExecuteScalarAsync())!; }
    private static async Task<string> FingerprintAsync(string connection, bool outputsOnly = false)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var list = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_type='BASE TABLE' AND table_schema IN ('nba','ml') ORDER BY table_schema,table_name", c);
        var tables = new List<(string Schema, string Name)>();
        await using (var r = await list.ExecuteReaderAsync()) while (await r.ReadAsync()) tables.Add((r.GetString(0), r.GetString(1)));
        var excluded = new[] { "historical_dataset_jobs", "historical_player_datasets", "card_calculation_profiles" };
        var values = new List<string>();
        foreach (var (schema, name) in tables.Where(t => !outputsOnly || t.Schema != "ml" || !excluded.Contains(t.Name)))
        {
            await using var query = new NpgsqlCommand("SELECT count(*)::text||':'||md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM \"" + schema + "\".\"" + name + "\" t) rows", c);
            values.Add(schema + '.' + name + ':' + (string)(await query.ExecuteScalarAsync())!);
        }
        return string.Join('|', values);
    }
    private static async Task Rejected(Func<Task> action, string message)
    {
        var rejected = false; try { await action(); } catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException) { rejected = true; }
        Check(rejected, message);
    }
    private static async Task Throws<T>(Func<Task> action, string message) where T : Exception
    { var rejected = false; try { await action(); } catch (T) { rejected = true; } Check(rejected, message); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }
}
