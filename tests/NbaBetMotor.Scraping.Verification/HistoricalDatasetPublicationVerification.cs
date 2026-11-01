using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Publishes only synthetic prepared datasets, with real guards and rollback in a disposable database.</summary>
internal static class HistoricalDatasetPublicationVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string RuntimeMigration = "20261031180808_AddHistoricalDatasetRuntime";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical publication checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hpublish_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await command.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await VerifyEmptyMigrationRoundtrip(isolated);
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using var provider = Provider(isolated, fixture);
            var source = await Call(provider, async s => (await s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(2024)).Source);
            await VerifyUnpreparedStates(isolated, provider, source.SourceId, fixture.PublicationId);
            var protectedInputs = await InputFingerprint(isolated);
            var prepared = await Prepare(provider, source.SourceId, fixture.PublicationId, 1, 5, "publication-main");
            await VerifyPublication(isolated, provider, prepared);
            var failure = await Prepare(provider, source.SourceId, fixture.PublicationId, 2, 5, "publication-failure");
            var cancellation = await Prepare(provider, source.SourceId, fixture.PublicationId, 2, 4, "publication-cancellation");
            await VerifyAtomicFailure(isolated, provider, failure);
            Check((await Job(provider, cancellation.JobId)).Status == "prepared",
                "Automatic finalization bypassed the oldest prepared job or consumed a later prepared result.");
            await VerifyCancellation(isolated, provider, cancellation);
            var alternate = await Prepare(provider, source.SourceId, fixture.PublicationId, 3, 5, "publication-sql-guards");
            await VerifySqlGuards(isolated, provider, alternate, prepared);
            await VerifyRetryPublication(isolated, provider, source.SourceId, fixture.PublicationId);
            await VerifyPublishedDowngradeRejected(isolated);
            Check(await InputFingerprint(isolated) == protectedInputs,
                "Publication changed raw sources, annual cards/publications, legacy heads or daily results.");
            var main = await Publish(provider, p => p.GetAsync(prepared.Dataset.DatasetId));
            await Sql(isolated, $"UPDATE nba.games SET game_date='2024-01-12' WHERE game_id={fixture.Games[1]}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId};");
            var beforeRead = await Fingerprint(isolated);
            await using var restarted = Provider(isolated, fixture);
            var loaded = await Publish(restarted, p => p.GetAsync(prepared.Dataset.DatasetId));
            Check(JsonSerializer.Serialize(loaded) == JsonSerializer.Serialize(main),
                "Published lookup switched to current canonical dates, review decisions or a different manifest after restart.");
            Check(await Fingerprint(isolated) == beforeRead, "Read-only published lookup modified stored rows.");
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical publication verification passed: {_checks} isolated checks for immutable manifests, automatic finalization, atomic rollback, cancellation, frozen references and migration downgrade safety.");
    }

    private static async Task VerifyEmptyMigrationRoundtrip(string connection)
    {
        await using var db = Context(connection);
        await db.Database.MigrateAsync();
        var latest = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Check(latest.Length > 0 && latest[^1] != RuntimeMigration,
            "The empty database did not install the publication migration.");
        await db.GetService<IMigrator>().MigrateAsync(RuntimeMigration);
        Check((await db.Database.GetAppliedMigrationsAsync()).Last() == RuntimeMigration,
            "The empty database could not remove the publication migration.");
        await db.Database.MigrateAsync();
        Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(latest),
            "The empty database publication migration did not survive an up/down/up roundtrip.");
    }

    private static async Task VerifyPublishedDowngradeRejected(string connection)
    {
        var before = await Fingerprint(connection);
        await using var db = Context(connection);
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var rejected = false;
        try { await db.GetService<IMigrator>().MigrateAsync(RuntimeMigration); }
        catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
        Check(rejected, "Migration downgrade removed publication integrity despite an existing publication audit.");
        Check(await Fingerprint(connection) == before
            && (await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(migrations),
            "A refused publication downgrade changed stored rows or migration history.");
    }

    private static async Task VerifyUnpreparedStates(string connection, IServiceProvider provider, long source, long reference)
    {
        var queued = await Enqueue(provider, source, reference, 1, 3, "publication-queued");
        var before = await Fingerprint(connection);
        await Reject(() => Publish(provider, p => p.PublishAsync(queued.JobId)), "An incomplete queued dataset was published.");
        await Reject(() => Publish(provider, p => p.GetAsync(queued.Dataset.DatasetId)), "An unpublished dataset was presented as a published manifest.");
        await Reject(() => Publish(provider, p => p.PublishAsync(long.MaxValue)), "An unknown job was published.");
        await Reject(() => Publish(provider, p => p.GetAsync(long.MaxValue)), "An unknown dataset had a publication manifest.");
        Check(await Fingerprint(connection) == before, "Rejected publication/read requests wrote data.");
        await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(queued.JobId));
        await Reject(() => Publish(provider, p => p.PublishAsync(queued.JobId)), "A cancelled preparation was published.");
        var running = await Enqueue(provider, source, reference, 1, 2, "publication-running");
        await Claim(connection, running.JobId);
        await Reject(() => Publish(provider, p => p.PublishAsync(running.JobId)), "A running preparation was published.");
        await Recover(provider);
        Check((await Job(provider, running.JobId)).Status == "interrupted", "Recovery did not retain the incomplete preparation boundary.");
        await Reject(() => Publish(provider, p => p.PublishAsync(running.JobId)), "An interrupted preparation was published.");
        var beforePoll = await Fingerprint(connection);
        Check(await ProcessPublication(provider) is null && await Fingerprint(connection) == beforePoll,
            "Automatic finalization selected queued, cancelled or interrupted work, or wrote data while idle.");
    }

    private static async Task VerifyPublication(string connection, IServiceProvider provider, HistoricalDatasetJobInfo prepared)
    {
        var numericBefore = await Fingerprint(connection, normalizePublication: true);
        var jobBefore = await Job(provider, prepared.JobId);
        var pair = await Task.WhenAll(Publish(provider, p => p.PublishAsync(prepared.JobId)),
            Publish(provider, p => p.PublishAsync(prepared.JobId)));
        var result = pair[0];
        Check(JsonSerializer.Serialize(pair[0]) == JsonSerializer.Serialize(pair[1]),
            "Concurrent identical publication created different manifests or publication timestamps.");
        Check(result.DatasetId == prepared.Dataset.DatasetId && result.JobId == prepared.JobId
            && result.DayCount == 5 && result.PlayerDayCount == 13 && result.ManifestHash.Length == 64,
            "Publication did not describe its exact complete dataset/job and expected player-day coverage.");
        Check(result.Days.Select(d => d.AsOfDateExclusive).SequenceEqual(Enumerable.Range(1, 5).Select(Day))
            && result.Days.Select(d => d.PlayerCount).SequenceEqual([2, 2, 2, 3, 4])
            && result.Days.All(d => d.DayHash.Length == 64),
            "The manifest lost its ordered frozen day/player membership or per-day hashes.");
        var after = await Job(provider, prepared.JobId);
        Check(after.Status == "succeeded" && after.Dataset.Status == "published"
            && after.StartedAt == jobBefore.StartedAt && after.CompletedAt == jobBefore.CompletedAt
            && after.LastCompletedDate == jobBefore.LastCompletedDate,
            "Publication did not commit job/dataset success together or rewrote calculation audit timestamps.");
        await using (var db = Context(connection))
        {
            var header = await db.HistoricalPlayerDatasets.SingleAsync(d => d.DatasetId == result.DatasetId);
            Check(header.ManifestHash == result.ManifestHash && header.PublishedAt == result.PublishedAt,
                "The returned manifest does not match the durable publication header.");
        }
        Check(await Fingerprint(connection, normalizePublication: true) == numericBefore,
            "Publication wrote numeric windows, ready dates, calculation hashes, dependencies or other artifacts.");
        var beforeReplay = await Fingerprint(connection);
        var replay = await Publish(provider, p => p.PublishAsync(prepared.JobId));
        var read = await Publish(provider, p => p.GetAsync(prepared.Dataset.DatasetId));
        Check(JsonSerializer.Serialize(replay) == JsonSerializer.Serialize(result)
            && JsonSerializer.Serialize(read) == JsonSerializer.Serialize(result), "Replay/Get changed the immutable manifest.");
        await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(prepared.JobId)),
            "A published successful job was cancelled.");
        await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().RetryAsync(prepared.JobId, new("published-retry"))),
            "A published successful job was retried.");
        await Recover(provider);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await ThrowsCancellation(() => Publish(provider, p => p.PublishAsync(prepared.JobId, cancelled.Token)),
            "A cancelled publication call did not observe its token.");
        Check(await Fingerprint(connection) == beforeReplay, "Replay, cancellation or recovery changed published results.");
        await RejectSql(connection, $"UPDATE ml.historical_player_datasets SET manifest_hash=repeat('a',64) WHERE dataset_id={prepared.Dataset.DatasetId}",
            "A published manifest was mutable.");
        await RejectSql(connection, $"DELETE FROM ml.historical_player_datasets WHERE dataset_id={prepared.Dataset.DatasetId}",
            "A published dataset could be deleted.");
        await RejectSql(connection, $"UPDATE ml.historical_dataset_jobs SET error_code='late' WHERE job_id={prepared.JobId}",
            "A succeeded historical job audit was mutable.");
        Check(await Fingerprint(connection) == beforeReplay, "Rejected direct SQL changed a published manifest or job.");
    }

    private static async Task VerifyAtomicFailure(string connection, IServiceProvider provider, HistoricalDatasetJobInfo job)
    {
        var before = await Fingerprint(connection);
        await Sql(connection, """
            CREATE FUNCTION public.reject_hpublication_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Synthetic failure after dataset publication' USING ERRCODE='P0001'; END; $$;
            CREATE TRIGGER reject_hpublication_fixture BEFORE UPDATE ON ml.historical_dataset_jobs
            FOR EACH ROW WHEN (NEW.status='succeeded') EXECUTE FUNCTION public.reject_hpublication_fixture();
            """);
        try
        {
            await DatabaseFailure(() => ProcessPublication(provider),
                "A controlled publication/job-status failure was swallowed.");
        }
        finally { await Sql(connection, "DROP TRIGGER reject_hpublication_fixture ON ml.historical_dataset_jobs; DROP FUNCTION public.reject_hpublication_fixture();"); }
        Check(await Fingerprint(connection) == before, "Failed job publication left a published dataset or modified any calculation rows.");
        var state = await Job(provider, job.JobId);
        Check(state.Status == "prepared" && state.Dataset.Status == "building", "Publication failure consumed the prepared result.");
        Check(await ProcessPublication(provider) == job.JobId && (await Job(provider, job.JobId)).Status == "succeeded",
            "Automatic finalization could not retry the oldest prepared result after rollback.");
    }

    private static async Task VerifyCancellation(string connection, IServiceProvider provider, HistoricalDatasetJobInfo job)
    {
        var before = await Fingerprint(connection);
        await Sql(connection, """
            CREATE FUNCTION public.pause_hpublication_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_sleep(5); RETURN NEW; END; $$;
            CREATE TRIGGER pause_hpublication_fixture BEFORE UPDATE ON ml.historical_dataset_jobs
            FOR EACH ROW WHEN (NEW.status='succeeded') EXECUTE FUNCTION public.pause_hpublication_fixture();
            """);
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var publishing = Publish(provider, p => p.PublishAsync(job.JobId, cancellation.Token));
            var deadline = DateTimeOffset.UtcNow.AddSeconds(7); var paused = false;
            while (!publishing.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                paused = await Scalar<bool>(connection, "SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE datname=current_database() AND wait_event='PgSleep' AND query LIKE '%historical_dataset_jobs%')");
                if (paused) break;
                await Task.Delay(20);
            }
            cancellation.Cancel();
            await ThrowsCancellation(async () => await publishing, "Publication ignored in-flight cancellation.");
            Check(paused, "Cancellation did not reach the job-status boundary after the dataset write.");
        }
        finally { await Sql(connection, "DROP TRIGGER pause_hpublication_fixture ON ml.historical_dataset_jobs; DROP FUNCTION public.pause_hpublication_fixture();"); }
        Check(await Fingerprint(connection) == before, "Cancelled publication left a header/job mismatch or changed ready results.");
        var result = await Publish(provider, p => p.PublishAsync(job.JobId));
        Check(result.DatasetId == job.Dataset.DatasetId && (await Job(provider, job.JobId)).Status == "succeeded",
            "Publication could not continue from the same prepared data after cancellation.");
    }

    private static async Task VerifySqlGuards(string connection, IServiceProvider provider, HistoricalDatasetJobInfo job,
        HistoricalDatasetJobInfo published)
    {
        var before = await Fingerprint(connection);
        var updateDataset = $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('b',64) WHERE dataset_id={job.Dataset.DatasetId}";
        await RejectSql(connection, updateDataset, "A job-bound dataset published without its prepared owner.");
        await RejectSql(connection, $"SELECT set_config('nbm.historical_publication_job_id','{published.JobId}',true); {updateDataset}",
            "A different job was used to publish an unrelated dataset.");
        await RejectSql(connection, $"UPDATE ml.historical_dataset_jobs SET status='succeeded' WHERE job_id={job.JobId}",
            "A job became succeeded without its dataset being published.");
        await RejectSql(connection, $"SELECT set_config('nbm.historical_publication_job_id','{job.JobId}',true); {updateDataset}",
            "A dataset-only publication was committed without the owning job success.");
        await RejectSql(connection, $"SELECT set_config('nbm.historical_publication_job_id','{job.JobId}',true); {updateDataset}; UPDATE ml.historical_dataset_jobs SET status='succeeded',error_code='changed-audit' WHERE job_id={job.JobId}",
            "Prepared-to-succeeded changed unrelated audit fields.");
        Check(await Fingerprint(connection) == before && (await Job(provider, job.JobId)).Status == "prepared",
            "Rejected SQL publication transitions changed durable state.");
        await Publish(provider, p => p.PublishAsync(job.JobId));
    }

    private static async Task VerifyRetryPublication(string connection, IServiceProvider provider, long source, long reference)
    {
        var parent = await Enqueue(provider, source, reference, 3, 4, "publication-retry-parent");
        await Claim(connection, parent.JobId);
        await Recover(provider);
        var child = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().RetryAsync(parent.JobId, new("publication-retry-child")));
        Check(await Process(provider) == child.JobId && (await Job(provider, child.JobId)).Status == "prepared",
            "The publication retry fixture did not retain a prepared child and interrupted parent.");
        var publication = await Publish(provider, p => p.PublishAsync(child.JobId));
        var before = await Fingerprint(connection);
        await Reject(() => Publish(provider, p => p.PublishAsync(parent.JobId)), "An interrupted parent was allowed to claim its child's publication.");
        var loaded = await Publish(provider, p => p.GetAsync(parent.Dataset.DatasetId));
        Check(loaded.JobId == child.JobId && JsonSerializer.Serialize(loaded) == JsonSerializer.Serialize(publication)
            && (await Job(provider, parent.JobId)).Status == "interrupted", "Published lookup selected the wrong attempt or rewrote the parent audit.");
        Check(await Fingerprint(connection) == before, "Rejected parent publication changed the successful child manifest.");
    }

    private static async Task<HistoricalDatasetJobInfo> Prepare(IServiceProvider provider, long source, long reference, int from, int to, string key)
    {
        var job = await Enqueue(provider, source, reference, from, to, key);
        Check(await Process(provider) == job.JobId, "The prepared publication fixture did not run its queued job.");
        var prepared = await Job(provider, job.JobId);
        Check(prepared.Status == "prepared" && prepared.Dataset.Days.All(d => d.Status == "ready"),
            "The publication fixture is not a fully prepared, unpublished dataset.");
        return prepared;
    }

    private static ServiceProvider Provider(string connection, HistoricalPlayerDayVerification.Fixture? fixture = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddScoped<NbaDbContext>(_ => Context(connection));
        if (fixture is not null) services.AddSingleton<NbaBetMotor.Application.PlayerCards.Generation.ISeasonCardManifestBuilder>(new HistoricalPlayerDayVerification.Manifest(fixture));
        return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<T> Call<T>(IServiceProvider provider, Func<IServiceProvider, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static Task<T> Publish<T>(IServiceProvider provider, Func<IHistoricalDatasetPublicationService, Task<T>> action) => Call(provider,
        s => action(s.GetRequiredService<IHistoricalDatasetPublicationService>()));
    private static Task<HistoricalDatasetJobInfo> Enqueue(IServiceProvider p, long source, long reference, int from, int to, string key) => Call(p,
        s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(new(2024, source, reference, Day(from), Day(to), key)));
    private static Task<HistoricalDatasetJobInfo> Job(IServiceProvider p, long id) => Call(p, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(id));
    private static Task<long?> Process(IServiceProvider p) => Call(p, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None));
    private static Task<long?> ProcessPublication(IServiceProvider p) => Call(p,
        s => s.GetRequiredService<IHistoricalDatasetPublicationProcessor>().ProcessNextAsync(CancellationToken.None));
    private static Task Recover(IServiceProvider p) => Call(p, async s => { await s.GetRequiredService<IHistoricalDatasetJobProcessor>().RecoverAsync(CancellationToken.None); return true; });
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static Task Claim(string connection, long id) => Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='running',started_at=now() WHERE job_id={id}");
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); await command.ExecuteNonQueryAsync(); }
    private static async Task<T> Scalar<T>(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); return (T)(await command.ExecuteScalarAsync())!; }

    private static async Task<string> InputFingerprint(string connection)
        => await Fingerprint(connection, ignorePublicationTables: true);

    private static async Task<string> Fingerprint(string connection, bool normalizePublication = false, bool ignorePublicationTables = false)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        var tables = new List<(string Schema, string Name)>();
        await using (var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY table_schema,table_name", c))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var values = new List<string>();
        foreach (var (schema, table) in tables)
        {
            if (ignorePublicationTables && schema == "ml" && table.StartsWith("historical_") && table != "historical_card_sources" && table != "historical_card_source_games") continue;
            var row = normalizePublication && schema == "ml" ? table switch
            {
                "historical_player_datasets" => "to_jsonb(t)-ARRAY['status','published_at','manifest_hash']",
                "historical_dataset_jobs" => "to_jsonb(t)-'status'",
                _ => "to_jsonb(t)"
            } : "to_jsonb(t)";
            await using var command = new NpgsqlCommand("SELECT count(*)::text||':'||md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5((" + row + ")::text) h FROM \"" + schema + "\".\"" + table + "\" t) rows", c);
            values.Add(schema + '.' + table + ':' + (string)(await command.ExecuteScalarAsync())!);
        }
        return string.Join('|', values);
    }

    private static async Task Reject(Func<Task> action, string message)
    { var rejected = false; try { await action(); } catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException) { rejected = true; } Check(rejected, message); }
    private static async Task DatabaseFailure(Func<Task> action, string message)
    { var rejected = false; try { await action(); } catch (Exception e) when (e is DbUpdateException or PostgresException) { rejected = true; } Check(rejected, message); }
    private static async Task ThrowsCancellation(Func<Task> action, string message)
    { var rejected = false; try { await action(); } catch (OperationCanceledException) { rejected = true; } Check(rejected, message); }
    private static async Task RejectSql(string connection, string sql, string message)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var transaction = await c.BeginTransactionAsync();
        var rejected = false;
        try
        {
            await using var command = new NpgsqlCommand(sql, c, transaction); await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }
        catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
        Check(rejected, message);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }
}
