using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Real frozen inputs, owned writes and lifecycle recovery; all rows live in a disposable DB.</summary>
internal static class HistoricalDatasetRuntimeVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical runtime checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hruntime_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await command.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            var control = new Control();
            await using var seed = Provider(isolated, control);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using var provider = Provider(isolated, control, fixture);
            var source = await Call(provider, async s => (await s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(2024)).Source);
            var input = await Call(provider, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(source.SourceId, fixture.PublicationId));
            var initialCounts = await ProtectedCounts(isolated);
            var baseline = await Enqueue(provider, input, 1, 5, "runtime-baseline");
            Check(await Process(provider) == baseline.JobId, "The processor did not claim its oldest queued historical request.");
            var complete = await Job(provider, baseline.JobId);
            Check(complete.Status == "prepared" && complete.Dataset.Status == "building" && complete.LastCompletedDate == Day(5)
                && complete.CompletedAt.HasValue && complete.Dataset.Days.All(d => d.Status == "ready"),
                "A completed calculation was published prematurely or did not retain its prepared checkpoint.");
            Check(await Process(provider) is null, "The same completed historical job was claimed again.");
            var baselineValues = await Values(isolated, complete.Dataset.DatasetId);
            Check(baselineValues.Count == 13, "The runtime did not create the complete 2/2/2/3/4 player-day universe.");
            await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(complete.JobId)),
                "A prepared calculation could be cancelled.");
            await Reject(() => Retry(provider, complete.JobId, "prepared-retry"), "A prepared job could be retried as unfinished.");
            await QueuedCancellation(provider, input);
            await PartialFailureAndRetry(isolated, provider, control, fixture, input, baselineValues);
            await RunningCancellation(isolated, provider, control, input, baselineValues);
            await RecoveryAndStaleProducer(isolated, provider, control, input, baselineValues);
            await LastCommitNormalization(isolated, provider, control, input, lastCancellation: false);
            await LastCommitNormalization(isolated, provider, control, input, lastCancellation: true);
            await CrashAfterFinalDay(isolated, provider, input);
            await AtomicCheckpointFailure(isolated, provider, input);
            await ContiguousCheckpoint(isolated, provider, input);
            Check(await ProtectedCounts(isolated) == initialCounts,
                "Historical execution captured new raw data, changed annual publications, or wrote legacy daily results/jobs.");
            await using var final = Context(isolated);
            Check(!await final.HistoricalPlayerDatasets.AnyAsync(d => d.Status == "published" || d.PublishedAt != null || d.ManifestHash != null),
                "Calculation runtime published a historical dataset before the separate publication stage.");
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical runtime verification passed: {_checks} isolated checks for prepared output, owned checkpoint writes, frozen retries, queued/running cancellation, interruption recovery and stale-producer isolation.");
    }

    private static async Task QueuedCancellation(IServiceProvider provider, HistoricalCalculationInput input)
    {
        var job = await Enqueue(provider, input, 1, 2, "queued-cancel");
        var stopped = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(job.JobId));
        Check(stopped.Status == "cancelled" && stopped.StartedAt is null && stopped.CompletedAt.HasValue
            && stopped.Dataset.Days.All(d => d.Status == "pending"), "Queued cancellation generated work or lost its terminal state.");
        Check(await Process(provider) is null, "A cancelled queued job was processed.");
    }

    private static async Task PartialFailureAndRetry(string connection, IServiceProvider provider, Control control,
        HistoricalPlayerDayVerification.Fixture fixture, HistoricalCalculationInput input, IReadOnlyList<string> baseline)
    {
        var job = await Enqueue(provider, input, 2, 5, "partial-original");
        control.AfterWrite = (_, _, _) => throw new IOException("Synthetic interruption after a committed day.");
        await Process(provider); control.AfterWrite = null;
        var stopped = await Job(provider, job.JobId);
        Check(stopped.Status is "interrupted" or "failed" && stopped.LastCompletedDate == Day(2)
            && stopped.Dataset.Days.Count(d => d.Status == "ready") == 1,
            "A committed first day was lost or the partial worker failure was not terminal.");
        var retained = await DayFingerprint(connection, job.Dataset.DatasetId, Day(2));
        await Sql(connection, $"UPDATE nba.games SET game_date='2024-01-12' WHERE game_id={fixture.Games[1]}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId};");
        var retries = await Task.WhenAll(Retry(provider, job.JobId, "partial-retry"), Retry(provider, job.JobId, "partial-retry"));
        var retry = retries[0];
        Check(retries.All(r => r.JobId == retry.JobId) && retry.JobId != job.JobId && retry.ParentJobId == job.JobId
            && retry.Dataset.DatasetId == job.Dataset.DatasetId && retry.Dataset.SourceId == job.Dataset.SourceId
            && retry.Dataset.ReferencePublicationId == job.Dataset.ReferencePublicationId && retry.Dataset.ProfileId == job.Dataset.ProfileId,
            "Technical retry did not inherit its exact frozen envelope or duplicated the child request.");
        await Reject(() => Retry(provider, job.JobId, "another-active-retry"), "Two active retry children were admitted.");
        await Reject(() => Retry(provider, 0, "partial-retry"), "An invalid retry parent was accepted.");
        var next = new HistoricalPlayerDayCalculator().Calculate(input, Day(3));
        await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId, next)),
            "A terminal parent retained owned write permission after retry.");
        await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteDayAsync(job.Dataset.DatasetId, next)),
            "An unowned writer bypassed runtime ownership.");
        var expectedPlayers = retry.Dataset.Days.Single(d => d.AsOfDateExclusive == Day(3)).ExpectedPlayerCount;
        var insertDay = $"INSERT INTO ml.historical_dataset_days(dataset_id,as_of_date_exclusive,status,expected_player_count) VALUES ({job.Dataset.DatasetId},DATE '2024-01-03','building',{expectedPlayers})";
        await RejectSqlConstraint(connection,
            $"SELECT set_config('nbm.historical_job_id','{job.JobId}',true); {insertDay}",
            "The database accepted a day insert by a terminal parent execution owner.");
        await RejectSqlConstraint(connection, insertDay,
            "The database accepted a direct unowned insert into a job-bound dataset.");
        await RejectSqlConstraint(connection,
            $"UPDATE ml.historical_dataset_jobs SET status='prepared',completed_at=now(),last_completed_date=DATE '2024-01-05' WHERE job_id={retry.JobId}",
            "The database accepted prepared status before all frozen days were ready.");
        await RejectSqlConstraint(connection,
            $"UPDATE ml.historical_dataset_jobs SET status='running',completed_at=NULL WHERE job_id={job.JobId}",
            "The database revived a terminal parent as a running execution.");
        await using (var db = Context(connection))
        {
            Check(!await db.HistoricalDatasetDays.AnyAsync(d => d.DatasetId == job.Dataset.DatasetId && d.AsOfDateExclusive == Day(3))
                && (await Job(provider, job.JobId)).Status == stopped.Status
                && (await Job(provider, retry.JobId)).Status == "queued",
                "Rejected direct SQL changed the pending day or parent/child job state.");
        }
        Check(await Process(provider) == retry.JobId, "The retry child was not processed.");
        var prepared = await Job(provider, retry.JobId);
        Check(prepared.Status == "prepared" && prepared.LastCompletedDate == Day(5), "Retry did not complete its frozen remaining days.");
        await using (var db = Context(connection))
        {
            var otherParent = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.IdempotencyKey == "queued-cancel")
                .Select(j => j.JobId).SingleAsync();
            await Reject(() => Retry(provider, otherParent, "partial-retry"),
                "A retry key was rebound to another stopped parent after the first retry completed.");
        }
        Check(await DayFingerprint(connection, job.Dataset.DatasetId, Day(2)) == retained,
            "Retry rewrote a previously committed player-day, its IDs or calculation timestamp.");
        await MatchesBaseline(connection, prepared.Dataset.DatasetId, baseline, 2, 5);
        Check((await Job(provider, job.JobId)).Status == stopped.Status, "Completing a child changed the terminal parent audit.");
        var before = await DatasetFingerprint(connection, prepared.Dataset.DatasetId);
        await Recover(provider); await Recover(provider);
        Check(await DatasetFingerprint(connection, prepared.Dataset.DatasetId) == before
            && (await Job(provider, prepared.JobId)).Status == "prepared", "Repeated recovery downgraded prepared immutable results.");
    }

    private static async Task RunningCancellation(string connection, IServiceProvider provider, Control control,
        HistoricalCalculationInput input, IReadOnlyList<string> baseline)
    {
        var job = await Enqueue(provider, input, 1, 3, "running-cancel");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        control.AfterWrite = async (_, _, token) => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); };
        var running = Process(provider);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var retained = await DayFingerprint(connection, job.Dataset.DatasetId, Day(1));
        var requested = await Call(provider, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(job.JobId));
        Check(requested.Status is "cancel_requested" or "cancelled", "Running cancellation was not recorded.");
        await running.WaitAsync(TimeSpan.FromSeconds(15)); control.AfterWrite = null;
        var stopped = await Job(provider, job.JobId);
        Check(stopped.Status == "cancelled" && stopped.LastCompletedDate == Day(1)
            && stopped.Dataset.Days.Count(d => d.Status == "ready") == 1,
            "Running cancellation lost its completed day or continued generating later days.");
        var child = await Retry(provider, job.JobId, "running-cancel-retry");
        await Process(provider);
        Check((await Job(provider, child.JobId)).Status == "prepared"
            && await DayFingerprint(connection, job.Dataset.DatasetId, Day(1)) == retained,
            "Cancelled work did not resume without rewriting its completed prefix.");
        await MatchesBaseline(connection, child.Dataset.DatasetId, baseline, 1, 3);
    }

    private static async Task RecoveryAndStaleProducer(string connection, IServiceProvider provider, Control control,
        HistoricalCalculationInput input, IReadOnlyList<string> baseline)
    {
        var job = await Enqueue(provider, input, 2, 4, "recovery-original");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        control.AfterWrite = async (id, _, _) => { if (id == job.JobId) { entered.TrySetResult(); await release.Task; } };
        var oldProducer = Process(provider);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var retained = await DayFingerprint(connection, job.Dataset.DatasetId, Day(2));
        await Recover(provider);
        Check((await Job(provider, job.JobId)).Status == "interrupted", "Worker recovery did not revoke the stale running job.");
        var child = await Retry(provider, job.JobId, "recovery-child");
        await Process(provider);
        var stable = await DatasetFingerprint(connection, child.Dataset.DatasetId);
        await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>()
            .WriteJobDayAsync(job.JobId, new HistoricalPlayerDayCalculator().Calculate(input, Day(3)))),
            "The revoked producer wrote through a later retry's completed dataset.");
        release.TrySetResult(); await oldProducer.WaitAsync(TimeSpan.FromSeconds(15)); control.AfterWrite = null;
        Check((await Job(provider, child.JobId)).Status == "prepared" && (await Job(provider, job.JobId)).Status == "interrupted"
            && await DatasetFingerprint(connection, child.Dataset.DatasetId) == stable
            && await DayFingerprint(connection, child.Dataset.DatasetId, Day(2)) == retained,
            "A late old-producer callback changed parent/child terminal state or ready rows.");
        await MatchesBaseline(connection, child.Dataset.DatasetId, baseline, 2, 4);
    }

    private static async Task LastCommitNormalization(string connection, IServiceProvider provider, Control control,
        HistoricalCalculationInput input, bool lastCancellation)
    {
        var job = await Enqueue(provider, input, lastCancellation ? 4 : 3, 5,
            lastCancellation ? "final-cancel" : "final-exception");
        using var stopped = new CancellationTokenSource();
        control.AfterWrite = (_, day, token) =>
        {
            if (day.AsOfDateExclusive == Day(5))
            {
                if (lastCancellation) { stopped.Cancel(); throw new OperationCanceledException(stopped.Token); }
                throw new IOException("Synthetic callback failure after the final committed day.");
            }
            return Task.CompletedTask;
        };
        await Process(provider, stopped.Token); control.AfterWrite = null;
        var prepared = await Job(provider, job.JobId);
        Check(prepared.Status == "prepared" && prepared.LastCompletedDate == Day(5) && prepared.CompletedAt.HasValue,
            "A final-day post-commit failure/cancellation downgraded complete durable results.");
        var before = await DatasetFingerprint(connection, job.Dataset.DatasetId);
        await Recover(provider);
        Check(await DatasetFingerprint(connection, job.Dataset.DatasetId) == before, "Recovery rewrote final committed results.");
    }

    private static async Task CrashAfterFinalDay(string connection, IServiceProvider provider, HistoricalCalculationInput input)
    {
        var job = await Enqueue(provider, input, 5, 5, "crash-after-final");
        await Claim(connection, job.JobId);
        await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId,
            new HistoricalPlayerDayCalculator().Calculate(input, Day(5))));
        await Recover(provider);
        Check((await Job(provider, job.JobId)).Status == "prepared", "Recovery failed to recognize a fully committed dataset.");
    }

    private static async Task AtomicCheckpointFailure(string connection, IServiceProvider provider, HistoricalCalculationInput input)
    {
        var job = await Enqueue(provider, input, 3, 4, "checkpoint-failure");
        await Claim(connection, job.JobId);
        await Sql(connection, """
            CREATE FUNCTION public.reject_runtime_checkpoint_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Synthetic checkpoint failure' USING ERRCODE='P0001'; END; $$;
            CREATE TRIGGER reject_runtime_checkpoint_fixture BEFORE UPDATE ON ml.historical_dataset_jobs
            FOR EACH ROW WHEN (NEW.last_completed_date IS DISTINCT FROM OLD.last_completed_date)
            EXECUTE FUNCTION public.reject_runtime_checkpoint_fixture();
            """);
        try
        {
            await Reject(() => Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId,
                new HistoricalPlayerDayCalculator().Calculate(input, Day(3)))), "A checkpoint failure was swallowed.");
        }
        finally { await Sql(connection, "DROP TRIGGER reject_runtime_checkpoint_fixture ON ml.historical_dataset_jobs; DROP FUNCTION public.reject_runtime_checkpoint_fixture();"); }
        var rejected = await Job(provider, job.JobId);
        Check(rejected.LastCompletedDate is null && rejected.Dataset.Days.All(d => d.Status == "pending")
            && (await Values(connection, job.Dataset.DatasetId)).Count == 0,
            "A failed checkpoint committed its day/player/window/half rows.");
        await Recover(provider);
        var retry = await Retry(provider, job.JobId, "checkpoint-retry");
        await Process(provider);
        Check((await Job(provider, retry.JobId)).Status == "prepared", "A failed atomic checkpoint could not be retried cleanly.");
    }

    private static async Task ContiguousCheckpoint(string connection, IServiceProvider provider, HistoricalCalculationInput input)
    {
        var prepared = await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().PrepareAsync(
            input.Source.SourceId, input.ReferencePublicationId, Day(1), Day(4)));
        var calculator = new HistoricalPlayerDayCalculator();
        await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteDayAsync(prepared.Dataset.DatasetId, calculator.Calculate(input, Day(4))));
        var retained = await DayFingerprint(connection, prepared.Dataset.DatasetId, Day(4));
        var job = await Enqueue(provider, input, 1, 4, "contiguous-prefix");
        await Claim(connection, job.JobId);
        await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId, calculator.Calculate(input, Day(2))));
        Check((await Job(provider, job.JobId)).LastCompletedDate is null, "An out-of-order ready day skipped a pending first-day checkpoint.");
        await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId, calculator.Calculate(input, Day(1))));
        Check((await Job(provider, job.JobId)).LastCompletedDate == Day(2), "The checkpoint did not advance over an already-ready contiguous day.");
        await Call(provider, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().WriteJobDayAsync(job.JobId, calculator.Calculate(input, Day(3))));
        Check((await Job(provider, job.JobId)).LastCompletedDate == Day(4)
            && await DayFingerprint(connection, prepared.Dataset.DatasetId, Day(4)) == retained,
            "Contiguous checkpoint handling rewrote a retained later day or stopped before the full prefix.");
        await Recover(provider);
        Check((await Job(provider, job.JobId)).Status == "prepared", "Contiguous complete output was not normalized to prepared.");
    }

    private sealed class Control
    { public Func<long, HistoricalCalculatedDay, CancellationToken, Task>? AfterWrite { get; set; } }

    private sealed class ControlledStore(HistoricalPlayerDatasetStore inner, Control control) : IHistoricalPlayerDatasetStore
    {
        public Task<HistoricalDatasetPrepareResult> PrepareAsync(long sourceId, long reference, DateOnly from, DateOnly to, CancellationToken token = default) => inner.PrepareAsync(sourceId, reference, from, to, token);
        public Task<HistoricalDatasetPrepareResult> PrepareInCurrentTransactionAsync(long sourceId, long reference, DateOnly from, DateOnly to, CancellationToken token = default) => inner.PrepareInCurrentTransactionAsync(sourceId, reference, from, to, token);
        public Task<HistoricalDatasetInfo> GetAsync(long id, CancellationToken token = default) => inner.GetAsync(id, token);
        public Task<HistoricalDatasetInfo> GetInCurrentTransactionAsync(long id, CancellationToken token = default) => inner.GetInCurrentTransactionAsync(id, token);
        public Task<HistoricalDayWriteReceipt> WriteDayAsync(long id, HistoricalCalculatedDay day, CancellationToken token = default) => inner.WriteDayAsync(id, day, token);
        public async Task<HistoricalDayWriteReceipt> WriteJobDayAsync(long id, HistoricalCalculatedDay day, CancellationToken token = default)
        {
            var result = await inner.WriteJobDayAsync(id, day, token);
            if (control.AfterWrite is { } callback) await callback(id, day, token);
            return result;
        }
    }

    private static ServiceProvider Provider(string connection, Control control, HistoricalPlayerDayVerification.Fixture? fixture = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddScoped<NbaDbContext>(_ => Context(connection));
        if (fixture is not null) services.AddSingleton<NbaBetMotor.Application.PlayerCards.Generation.ISeasonCardManifestBuilder>(new HistoricalPlayerDayVerification.Manifest(fixture));
        services.AddScoped<HistoricalPlayerDatasetStore>();
        services.AddScoped<IHistoricalPlayerDatasetStore>(s => new ControlledStore(s.GetRequiredService<HistoricalPlayerDatasetStore>(), control));
        return services.BuildServiceProvider();
    }

    private static Task<HistoricalDatasetJobInfo> Enqueue(IServiceProvider p, HistoricalCalculationInput input, int from, int to, string key) => Call(p,
        s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(new(2024, input.Source.SourceId, input.ReferencePublicationId, Day(from), Day(to), key)));
    private static Task<HistoricalDatasetJobInfo> Retry(IServiceProvider p, long job, string key) => Call(p, s => s.GetRequiredService<IHistoricalDatasetQueue>().RetryAsync(job, new(key)));
    private static Task<HistoricalDatasetJobInfo> Job(IServiceProvider p, long job) => Call(p, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(job));
    private static Task<long?> Process(IServiceProvider p, CancellationToken token = default) => Call(p, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(token));
    private static async Task Recover(IServiceProvider p) => await Call(p, async s => { await s.GetRequiredService<IHistoricalDatasetJobProcessor>().RecoverAsync(CancellationToken.None); return true; });
    private static async Task<T> Call<T>(IServiceProvider p, Func<IServiceProvider, Task<T>> action)
    { await using var scope = p.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static NbaDbContext Context(string connection)
    {
        var b = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(b); return new(b.Options);
    }
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static Task Claim(string connection, long id) => Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='running',started_at=now() WHERE job_id={id}");
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
    private static async Task Reject(Func<Task> action, string message)
    { var rejected = false; try { await action(); } catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or OperationCanceledException or DbUpdateException or PostgresException) { rejected = true; } Check(rejected, message); }
    private static async Task RejectSqlConstraint(string connection, string sql, string message)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var transaction = await c.BeginTransactionAsync();
        var rejected = false;
        try
        {
            await using var command = new NpgsqlCommand(sql, c, transaction);
            await command.ExecuteNonQueryAsync();
        }
        catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
        finally { await transaction.RollbackAsync(); }
        Check(rejected, message);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }

    private static async Task<IReadOnlyList<string>> Values(string connection, long dataset)
    {
        await using var db = Context(connection);
        var rows = await db.HistoricalPlayerDays.AsNoTracking().Where(p => p.DatasetId == dataset).OrderBy(p => p.AsOfDateExclusive).ThenBy(p => p.PlayerId)
            .Select(p => new { p.AsOfDateExclusive, p.PlayerId, p.InputHash, p.ResultHash }).ToArrayAsync();
        return rows.Select(p => p.AsOfDateExclusive.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            + ":" + p.PlayerId + ":" + p.InputHash + ":" + p.ResultHash).ToArray();
    }
    private static async Task MatchesBaseline(string connection, long dataset, IReadOnlyList<string> baseline, int from, int to)
    {
        var expected = baseline.Where(s => DateOnly.Parse(s.Split(':')[0]) >= Day(from) && DateOnly.Parse(s.Split(':')[0]) <= Day(to)).ToArray();
        Check((await Values(connection, dataset)).SequenceEqual(expected), "Interrupted/resumed numeric results differ from uninterrupted frozen execution.");
    }
    private static async Task<string> DayFingerprint(string connection, long dataset, DateOnly day)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT coalesce(jsonb_agg(to_jsonb(p) ORDER BY p.player_id)::text,'[]') FROM ml.historical_player_days p WHERE p.dataset_id=@dataset AND p.as_of_date_exclusive=@day", c);
        cmd.Parameters.AddWithValue("dataset", dataset); cmd.Parameters.AddWithValue("day", day);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }
    private static async Task<string> DatasetFingerprint(string connection, long dataset)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT coalesce(jsonb_agg(to_jsonb(p) ORDER BY p.as_of_date_exclusive,p.player_id)::text,'[]') FROM ml.historical_player_days p WHERE p.dataset_id=@dataset", c);
        cmd.Parameters.AddWithValue("dataset", dataset); return (string)(await cmd.ExecuteScalarAsync())!;
    }
    private static async Task<string> ProtectedCounts(string connection)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT (SELECT count(*) FROM ml.card_input_snapshots)::text||':'||(SELECT count(*) FROM ml.card_input_rows)||':'||(SELECT count(*) FROM ml.card_publications)||':'||(SELECT count(*) FROM ml.player_season_cards)||':'||(SELECT count(*) FROM ml.player_season_daily_states)||':'||(SELECT count(*) FROM ml.daily_card_jobs)||':'||(SELECT count(*) FROM ml.annual_card_jobs)", c);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }
}
