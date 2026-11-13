using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Real persistence and management services with a controlled, read-only source catalogue in a disposable database.</summary>
internal static class DailyCardManagementVerification
{
    private const string TestPrefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(TestPrefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Daily management verification requires an explicitly isolated workflow database.");
        _checks = 0;
        var name = TestPrefix + "daily_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            await using (var context = Context(settings.ConnectionString)) await context.Database.MigrateAsync();
            var fixture = await SeedAsync(settings.ConnectionString);
            var source = new Manifest(fixture.Players);
            var control = new GenerationControl();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString }).Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddApplication();
            services.AddInfrastructure(configuration);
            services.AddSingleton<TimeProvider>(new FixedClock());
            services.AddSingleton<IDailyCardManifestBuilder>(source);
            services.AddScoped<IDailyStateGenerationService>(provider =>
                new ControlledGeneration(provider.GetRequiredService<ICardPersistenceStore>(), control));
            await using var provider = services.BuildServiceProvider();
            var annual = await PublishAnnualAsync(provider, fixture.Players);
            await VerifyReadOnlyAndValidationAsync(provider, fixture, annual, source);
            await VerifyQueueCancellationAndRetryAsync(provider, annual);
            await VerifySuccessfulProductionAndReadsAsync(provider, fixture, annual);
            await VerifyPartialFrozenRetryAsync(provider, annual, source, control);
            await VerifySourceWaitingAsync(provider, annual, source);
            await VerifyRestartRecoveryAsync(provider, fixture, annual, source);
            await VerifyRunningCancellationAsync(provider, annual, control);
            await VerifyThrowAfterPublishedCommitAsync(provider, annual, control);
            await VerifyCancelAfterPublishedCommitAsync(provider, annual, control);
            await VerifyRecoveryDuringPausedGenerationAsync(provider, annual, control);
            await VerifyRecoveryAfterFinalPublishedCommitAsync(provider, annual, control);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Daily-card management verification passed: {_checks} isolated checks for read-only browsing, user-only queueing, idempotency, exact references, frozen retry, restart recovery, cancellation and published result browsing.");
    }

    private static async Task VerifyReadOnlyAndValidationAsync(ServiceProvider provider, Fixture fixture,
        CardPublicationInfo annual, Manifest manifest)
    {
        var before = await CountsAsync(provider);
        var options = await Manage(provider, service => service.GetOptionsAsync());
        Check(options.Today == new DateOnly(2026, 10, 28) && options.MaxDays == 366
            && options.Seasons.Single(season => season.SeasonEndYear == 2027).ReferencePublications.Single().PublicationId == annual.PublicationId,
            "Daily management options lost the source-day date or the full previous-season annual reference.");
        var preview = await Manage(provider, service => service.PreviewAsync(2027, Day(1), Day(2), annual.PublicationId));
        Check(preview.Status == "ready" && preview.CanStart && preview.GameCount == 0
            && preview.PlayerCount == fixture.Players.Length && preview.DayCount == 2,
            "An independently verified empty source prefix could not be previewed without production.");
        Check((await Manage(provider, service => service.GetJobsAsync())).Count == 0
            && (await Manage(provider, service => service.GetBatchesAsync(2027))).Count == 0,
            "Browsing an unused daily system returned fabricated jobs or published batches.");
        Check(await CountsAsync(provider) == before, "Options, source preview or listing created a snapshot, daily state, job, run or publication.");
        manifest.WaitingDates.Add(Day(2));
        var waiting = await Manage(provider, service => service.PreviewAsync(2027, Day(1), Day(2), annual.PublicationId));
        Check(!waiting.CanStart && waiting.Status == "waiting_source" && waiting.GameCount is null
            && await CountsAsync(provider) == before, "A blocked read-only preview fabricated a zero count, enabled production or wrote ML data.");
        manifest.WaitingDates.Clear();
        foreach (var request in new StartDailyCardJobRequest[]
        {
            new(2027, Day(2), Day(1), annual.PublicationId, "invalid-range"),
            new(2027, new(2026, 9, 30), Day(1), annual.PublicationId, "before-season"),
            new(2027, Day(1), new(2026, 10, 29), annual.PublicationId, "future-cutoff"),
            new(2028, new(2027, 10, 1), new(2027, 10, 1), annual.PublicationId, "future-season"),
            new(2026, new(2025, 10, 1), new(2025, 10, 2), annual.PublicationId, "wrong-reference"),
            new(2027, Day(1), Day(1), annual.PublicationId, " "),
            new(2027, Day(1), Day(1), annual.PublicationId, new string('x', 161))
        })
            await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.StartAsync(request)),
                "Daily management accepted an invalid range, future cutoff, wrong annual reference or malformed request key.");
        await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.GetJobsAsync(101)), "Daily jobs accepted an unbounded list limit.");
        await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.GetBatchesAsync(2027, limit: 101)), "Daily batches accepted an unbounded list limit.");
        await ThrowsAsync<KeyNotFoundException>(() => Manage(provider, service => service.GetJobAsync(long.MaxValue)), "Unknown daily job was not rejected.");
        Check(await CountsAsync(provider) == before, "Rejected daily management requests left ML artefacts behind.");
    }

    private static async Task VerifyQueueCancellationAndRetryAsync(ServiceProvider provider, CardPublicationInfo annual)
    {
        var before = await CountsAsync(provider);
        var request = new StartDailyCardJobRequest(2027, Day(1), Day(2), annual.PublicationId, "queue-only");
        var queued = await Manage(provider, service => service.StartAsync(request));
        Check(queued.Status == "queued" && queued.CanCancel && !queued.CanRetry && queued.TotalDays == 2
            && queued.Days.All(day => day.Status == "queued" && day.SnapshotId is null && day.RunId is null),
            "User submission performed work instead of persisting only a queued, explicit date scope.");
        var after = await CountsAsync(provider);
        Check(after.Jobs == before.Jobs + 1 && after.Days == before.Days + 2 && after.Snapshots == before.Snapshots
            && after.States == 0 && after.Runs == 0 && after.Publications == before.Publications,
            "Queueing alone captured source data, produced a daily state, created a calculation run or published data.");
        var replay = await Manage(provider, service => service.StartAsync(request));
        Check(replay.JobId == queued.JobId && await CountsAsync(provider) == after, "Duplicate UI submission created a second daily job or extra work.");
        await ThrowsAsync<DailyCardJobConflictException>(() => Manage(provider,
            service => service.StartAsync(request with { ToDate = Day(3) })), "An idempotency key accepted a different daily date scope.");
        await ThrowsAsync<DailyCardJobConflictException>(() => Manage(provider,
            service => service.StartAsync(request with { IdempotencyKey = "competing-job" })), "A competing daily job bypassed active-job admission.");
        var cancelled = await Manage(provider, service => service.CancelAsync(queued.JobId));
        Check(cancelled.Status == "cancelled" && cancelled.CanRetry && !cancelled.CanCancel
            && cancelled.CompletedAt.HasValue && cancelled.Days.All(day => day.Status == "cancelled"),
            "Queued cancellation lost its terminal job/day state or retry availability.");
        await ThrowsAsync<DailyCardJobConflictException>(() => Manage(provider, service => service.CancelAsync(queued.JobId)),
            "A terminal daily job accepted cancellation.");
        var retry = await Manage(provider, service => service.RetryAsync(queued.JobId, new("queue-retry")));
        Check(retry.ParentJobId == queued.JobId && retry.Status == "queued"
            && retry.AnnualPublicationId == annual.PublicationId && retry.FromDate == queued.FromDate && retry.ToDate == queued.ToDate,
            "Queued retry changed the exact annual dependency or original date scope.");
        var retryReplay = await Manage(provider, service => service.RetryAsync(queued.JobId, new("queue-retry")));
        Check(retryReplay.JobId == retry.JobId, "Retry idempotency created a second child job.");
        await ThrowsAsync<DailyCardJobConflictException>(() => Manage(provider, service => service.RetryAsync(retry.JobId, new("active-retry"))),
            "An active daily job accepted another retry.");
        await Manage(provider, service => service.CancelAsync(retry.JobId));
        Check((await CountsAsync(provider)).States == 0 && (await CountsAsync(provider)).Snapshots == before.Snapshots,
            "Queue, cancellation or retry management generated daily data before worker execution.");
    }

    private static async Task VerifySuccessfulProductionAndReadsAsync(ServiceProvider provider, Fixture fixture, CardPublicationInfo annual)
    {
        var request = new StartDailyCardJobRequest(2027, Day(1), Day(2), annual.PublicationId, "successful-range");
        var job = await Manage(provider, service => service.StartAsync(request));
        Check(await Process(provider) == job.JobId, "The processor did not claim the oldest user-requested queued job.");
        var completed = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(completed.Status == "succeeded" && completed.SucceededDays == 2 && completed.FailedDays == 0
            && completed.StartedAt.HasValue && completed.CompletedAt.HasValue && !completed.CanCancel && !completed.CanRetry
            && completed.Days.All(day => day.Status == "succeeded" && day.PlayerCount == fixture.Players.Length
                && day.GameCount == 0 && day.SucceededPlayers == fixture.Players.Length && day.PublicationId.HasValue),
            "Successful daily range lost complete frozen manifests, progress counts or terminal timestamps.");
        var batches = await Manage(provider, service => service.GetBatchesAsync(2027));
        Check(batches.Count == 2 && batches.Select(batch => batch.AsOfDateExclusive).SequenceEqual([Day(2), Day(1)])
            && batches.All(batch => batch.AnnualPublicationId == annual.PublicationId && batch.PlayerCount == fixture.Players.Length
                && batch.IsExactHead && batch.ProfileVersion == CardCalculationProfile.DailyVersion),
            "Daily batch browsing changed order, dropped its exact reference or failed to identify exact heads.");
        var page = await Manage(provider, service => service.GetBatchPlayersAsync(batches[0].PublicationId, 1, 1));
        var secondPage = await Manage(provider, service => service.GetBatchPlayersAsync(batches[0].PublicationId, 2, 1));
        Check(page.Total == fixture.Players.Length && page.Page == 1 && page.PageSize == 1 && page.Items.Count == 1
            && page.Items[0].Name == "Alpha daily fixture" && secondPage.Items.Single().Name == "Beta daily fixture"
            && page.PublicationId == secondPage.PublicationId,
            "Published player pagination lost its pinned manifest, deterministic names or total count.");
        var state = await Manage(provider, service => service.GetStateAsync(page.Items[0].DailyStateId));
        Check(state.Value.AsOfDateExclusive == Day(2) && state.PlayerName == page.Items[0].Name
            && state.AnnualCardId == page.Items[0].AnnualCardId && state.AnnualReference?.PlayerId == state.Value.PlayerId
            && state.AnnualReference?.SeasonEndYear == 2026 && state.Value.SeasonToDate.GamesObserved == 0,
            "Published state detail selected a different annual card, player or date, or padded the empty current season.");
        await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.GetBatchPlayersAsync(batches[0].PublicationId, 0, 25)),
            "Player batch pagination accepted page zero.");
        await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.GetBatchPlayersAsync(batches[0].PublicationId, 1, 101)),
            "Player batch pagination accepted an unbounded page size.");
        await ThrowsAsync<ArgumentException>(() => Manage(provider, service => service.GetBatchPlayersAsync(annual.PublicationId)),
            "Daily batch player browsing accepted an annual publication.");
        await ThrowsAsync<KeyNotFoundException>(() => Manage(provider, service => service.GetStateAsync(long.MaxValue)),
            "An unknown or unpublished daily state was exposed by the published-state endpoint.");
        await PlayerCardArchiveVerification.RunAsync(provider, batches[0].PublicationId);
        var before = await CountsAsync(provider);
        var replay = await Manage(provider, service => service.StartAsync(request));
        Check(replay.JobId == completed.JobId && replay.Status == "succeeded" && await CountsAsync(provider) == before
            && await Process(provider) is null, "Replaying a completed user request requeued work or an idle processor created daily data.");
        await ThrowsAsync<DailyCardJobConflictException>(() => Manage(provider, service => service.RetryAsync(completed.JobId, new("success-retry"))),
            "A successful daily job accepted an unnecessary retry.");
    }

    private static async Task VerifyPartialFrozenRetryAsync(ServiceProvider provider, CardPublicationInfo annual,
        Manifest manifest, GenerationControl control)
    {
        control.FailAfterOneItem.Add(Day(3));
        var parent = await Manage(provider, service => service.StartAsync(new(2027, Day(3), Day(4), annual.PublicationId, "partial-range")));
        await Process(provider);
        parent = await Manage(provider, service => service.GetJobAsync(parent.JobId));
        var failedDay = parent.Days.Single(day => day.AsOfDateExclusive == Day(3));
        var successfulDay = parent.Days.Single(day => day.AsOfDateExclusive == Day(4));
        Check(parent.Status == "partial" && parent.SucceededDays == 1 && parent.FailedDays == 1
            && failedDay.Status == "failed" && failedDay.SnapshotId.HasValue && failedDay.RunId.HasValue
            && failedDay.SucceededPlayers == 1 && failedDay.PublicationId is null && successfulDay.Status == "succeeded",
            "One failed day stopped later dates, hid frozen staging success or published its incomplete full player set.");
        var oldRun = await Store(provider, store => store.GetRunAsync(failedDay.RunId!.Value));
        Check(oldRun.Status == "interrupted" && oldRun.Items.Count(item => item.Status == "succeeded") == 1,
            "Unexpected per-day interruption abandoned an active calculation run or lost committed successful items.");
        var stagedId = oldRun.Items.Single(item => item.Status == "succeeded").DailyStateId!.Value;
        await ThrowsAsync<KeyNotFoundException>(() => Manage(provider, service => service.GetStateAsync(stagedId)),
            "An unpublished staging state was exposed as a published daily card.");
        var before = await CountsAsync(provider);
        var calls = manifest.Calls.Count;
        manifest.Revision++;
        var retry = await Manage(provider, service => service.RetryAsync(parent.JobId, new("partial-retry")));
        Check(retry.Days.Single(day => day.AsOfDateExclusive == Day(4)).PublicationId == successfulDay.PublicationId
            && retry.Days.Single(day => day.AsOfDateExclusive == Day(4)).Status == "succeeded"
            && retry.Days.Single(day => day.AsOfDateExclusive == Day(3)).SnapshotId == failedDay.SnapshotId,
            "Daily retry discarded its successful day or recaptured the failed day's frozen input.");
        await Process(provider);
        retry = await Manage(provider, service => service.GetJobAsync(retry.JobId));
        var after = await CountsAsync(provider);
        var retriedDay = retry.Days.Single(day => day.AsOfDateExclusive == Day(3));
        var retriedRun = await Store(provider, store => store.GetRunAsync(retriedDay.RunId!.Value));
        Check(retry.Status == "succeeded" && retry.SucceededDays == 2 && retriedDay.SnapshotId == failedDay.SnapshotId
            && retriedRun.Items.Any(item => item.DailyStateId == stagedId) && retriedRun.Items.All(item => item.Status == "succeeded")
            && after.States == before.States + 1 && after.Snapshots == before.Snapshots && manifest.Calls.Count == calls,
            "Frozen retry reread changed live source data, recalculated successful players or failed complete publication.");
        var head = await Store(provider, store => store.GetHeadAsync("daily", 2027, current: true));
        Check(head?.AsOfDateExclusive == Day(4) && (await Store(provider, store => store.GetRunAsync(oldRun.RunId))).Status == "interrupted",
            "An older-day retry regressed the current daily head or rewrote the interrupted parent run.");
    }

    private static async Task VerifySourceWaitingAsync(ServiceProvider provider, CardPublicationInfo annual, Manifest manifest)
    {
        manifest.WaitingDates.Add(Day(5));
        var before = await CountsAsync(provider);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(5), Day(5), annual.PublicationId, "waiting-day")));
        await Process(provider);
        job = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(job.Status == "failed" && job.Days.Single().Status == "waiting_source"
            && job.Days.Single().ErrorCode == "fixture_catalogue_not_ready" && job.Days.Single().SnapshotId is null
            && (await CountsAsync(provider)).States == before.States && (await CountsAsync(provider)).Snapshots == before.Snapshots,
            "A missing source prefix produced daily data or lost its explicit source-waiting outcome.");
        manifest.WaitingDates.Remove(Day(5));
        var retry = await Manage(provider, service => service.RetryAsync(job.JobId, new("waiting-retry")));
        await Process(provider);
        retry = await Manage(provider, service => service.GetJobAsync(retry.JobId));
        Check(retry.Status == "succeeded" && retry.Days.Single().SnapshotId.HasValue
            && retry.AnnualPublicationId == annual.PublicationId,
            "Retry could not capture a newly ready source prefix or changed its exact previous-season dependency.");
    }

    private static async Task VerifyRestartRecoveryAsync(ServiceProvider provider, Fixture fixture,
        CardPublicationInfo annual, Manifest manifest)
    {
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(6), Day(6), annual.PublicationId, "restart-job")));
        var report = await manifest.BuildAsync(2027, Day(6), annual.PublicationId);
        var snapshot = await Store(provider, store => store.CaptureAsync(report.Request));
        var profile = await Store(provider, store => store.EnsureProfileAsync("daily"));
        var run = await Store(provider, store => store.CreateRunAsync(new("daily", 2027, Day(6), snapshot.SnapshotId,
            fixture.Players, $"daily-job:{job.JobId}:2026-10-06", $"daily:2027:2026-10-06:{profile.ProfileId}:full",
            ReferencePublicationId: annual.PublicationId)));
        var player = fixture.Players[0];
        var annualCard = annual.Items.Single(item => item.PlayerId == player).AnnualCardId;
        var state = await Store(provider, store => store.CalculateDailyAsync(snapshot.SnapshotId, player, annualCard));
        await UseStore(provider, store => store.SaveRunItemAsync(run.RunId, player, "succeeded", dailyStateId: state.StateId));
        await WithContext(provider, async db =>
        {
            await db.DailyCardJobs.Where(row => row.JobId == job.JobId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "running"));
            await db.DailyCardJobDays.Where(row => row.JobId == job.JobId).ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "running")
                .SetProperty(row => row.SnapshotId, snapshot.SnapshotId).SetProperty(row => row.RunId, run.RunId)
                .SetProperty(row => row.PlayerCount, fixture.Players.Length).SetProperty(row => row.GameCount, 0).SetProperty(row => row.ExcludedGameCount, 0));
        });
        await Processor(provider, service => service.RecoverAsync(CancellationToken.None));
        var recovered = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(recovered.Status == "interrupted" && recovered.CanRetry && recovered.Days.Single().Status == "interrupted"
            && recovered.Days.Single().ErrorCode == "worker_interrupted" && (await Store(provider, store => store.GetRunAsync(run.RunId))).Status == "interrupted",
            "Restart recovery left a running day/run behind or lost its explicit interrupted status.");
        var before = await CountsAsync(provider);
        var calls = manifest.Calls.Count;
        var retry = await Manage(provider, service => service.RetryAsync(job.JobId, new("restart-retry")));
        await Process(provider);
        retry = await Manage(provider, service => service.GetJobAsync(retry.JobId));
        var newRun = await Store(provider, store => store.GetRunAsync(retry.Days.Single().RunId!.Value));
        Check(retry.Status == "succeeded" && retry.Days.Single().SnapshotId == snapshot.SnapshotId
            && newRun.Items.Single(item => item.PlayerId == player).DailyStateId == state.StateId
            && (await CountsAsync(provider)).States == before.States + 1 && manifest.Calls.Count == calls,
            "Restart retry recaptured frozen sources, discarded committed player success or omitted the remaining player.");
        await VerifyRevokedOwnerCannotPublishAsync(provider, job.JobId, snapshot.SnapshotId, run.RunId, annual);
        var queued = await Manage(provider, service => service.StartAsync(new(2027, Day(8), Day(8), annual.PublicationId, "recover-queued")));
        await Processor(provider, service => service.RecoverAsync(CancellationToken.None));
        Check((await Manage(provider, service => service.GetJobAsync(queued.JobId))).Status == "queued",
            "Restart recovery interrupted a user request that had not begun execution.");
        await Manage(provider, service => service.CancelAsync(queued.JobId));
    }

    private static async Task VerifyRunningCancellationAsync(ServiceProvider provider, CardPublicationInfo annual, GenerationControl control)
    {
        control.HoldDate = Day(7);
        control.HoldStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = await CountsAsync(provider);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(7), Day(7), annual.PublicationId, "running-cancel")));
        var execution = Process(provider);
        await control.HoldStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var requested = await Manage(provider, service => service.CancelAsync(job.JobId));
        Check(requested.Status == "cancel_requested", "Running cancellation did not persist its request for the owning worker.");
        await execution.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelled = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(cancelled.Status == "cancelled" && cancelled.CanRetry && !cancelled.CanCancel
            && cancelled.Days.Single().Status == "cancelled" && cancelled.Days.Single().SnapshotId.HasValue
            && cancelled.Days.Single().PublicationId is null && (await CountsAsync(provider)).States == before.States,
            "The worker ignored persisted cancellation, published the cancelled date or lost its reusable frozen capture.");
        control.HoldDate = null;
        var retry = await Manage(provider, service => service.RetryAsync(job.JobId, new("cancel-retry")));
        await Process(provider);
        retry = await Manage(provider, service => service.GetJobAsync(retry.JobId));
        Check(retry.Status == "succeeded" && retry.Days.Single().SnapshotId == cancelled.Days.Single().SnapshotId,
            "A cancelled job could not resume its exact frozen day through a user-requested retry.");
        await VerifyRevokedOwnerCannotPublishAsync(provider, job.JobId, cancelled.Days.Single().SnapshotId!.Value,
            retry.Days.Single().RunId!.Value, annual);
    }

    private static async Task VerifyRevokedOwnerCannotPublishAsync(ServiceProvider provider, long ownerJobId,
        long snapshotId, long owningRunId, CardPublicationInfo annual)
    {
        var snapshot = await Store(provider, store => store.LoadSnapshotAsync(snapshotId));
        var entries = new List<CardPublicationEntry>();
        foreach (var player in snapshot.Capture.PlayerIds)
        {
            var annualCard = annual.Items.Single(item => item.PlayerId == player).AnnualCardId;
            var state = await Store(provider, store => store.CalculateDailyAsync(snapshotId, player, annualCard));
            entries.Add(new(player, DailyStateId: state.StateId));
        }
        var before = await CountsAsync(provider);
        var head = await Store(provider, store => store.GetHeadAsync("daily", 2027, current: true));
        await ThrowsAsync<InvalidOperationException>(() => Store(provider, store => store.PublishAsync(new(snapshotId, entries,
            ReferencePublicationId: annual.PublicationId, OwningDailyJobId: ownerJobId, OwningDailyRunId: owningRunId))),
            "A cancelled or interrupted worker published after its owning job's permission was revoked.");
        Check(await CountsAsync(provider) == before
            && (await Store(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == head?.PublicationId,
            "A revoked owner's publication attempt changed immutable history or the current daily head.");
    }

    private static async Task VerifyThrowAfterPublishedCommitAsync(ServiceProvider provider, CardPublicationInfo annual, GenerationControl control)
    {
        control.ThrowAfterPublishedDate = Day(9);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(9), Day(9), annual.PublicationId, "throw-after-publish")));
        await Process(provider);
        var completed = await Manage(provider, service => service.GetJobAsync(job.JobId));
        var day = completed.Days.Single();
        Check(completed.Status == "succeeded" && completed.SucceededDays == 1 && day.Status == "succeeded"
            && day.RunId.HasValue && day.PublicationId.HasValue && day.ErrorCode is null,
            "A lost acknowledgement after publication commit erased the atomic succeeded day or its publication/run links.");
        var published = await Store(provider, store => store.GetPublicationAsync(day.PublicationId!.Value));
        Check(published.SnapshotId == day.SnapshotId && published.ReferencePublicationId == annual.PublicationId
            && (await Store(provider, store => store.GetRunAsync(day.RunId!.Value))).Status == "succeeded",
            "Post-commit error handling changed a committed publication's exact snapshot, reference or successful calculation run.");
        control.ThrowAfterPublishedDate = null;
    }

    private static async Task VerifyCancelAfterPublishedCommitAsync(ServiceProvider provider, CardPublicationInfo annual, GenerationControl control)
    {
        control.HoldAfterPublishedDate = Day(10);
        control.Published = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var before = await CountsAsync(provider);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(10), Day(11), annual.PublicationId, "cancel-after-publish")));
        var processing = Process(provider);
        var result = await control.Published.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var committed = await Manage(provider, service => service.GetJobAsync(job.JobId));
        var first = committed.Days.Single(day => day.AsOfDateExclusive == Day(10));
        Check(committed.Status == "running" && first.Status == "succeeded" && first.PublicationId == result.PublicationId
            && first.RunId == result.Run.RunId && committed.Days.Single(day => day.AsOfDateExclusive == Day(11)).Status == "queued",
            "Publication committed before the day/run/publication binding became visible in the same transaction.");
        await Manage(provider, service => service.CancelAsync(job.JobId));
        await processing.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelled = await Manage(provider, service => service.GetJobAsync(job.JobId));
        var kept = cancelled.Days.Single(day => day.AsOfDateExclusive == Day(10));
        var remaining = cancelled.Days.Single(day => day.AsOfDateExclusive == Day(11));
        Check(cancelled.Status == "cancelled" && cancelled.SucceededDays == 1 && kept.Status == "succeeded"
            && kept.RunId == first.RunId && kept.PublicationId == first.PublicationId && kept.ErrorCode is null
            && remaining.Status == "cancelled" && remaining.SnapshotId is null && remaining.PublicationId is null,
            "Cancellation after publication erased the completed day or generated data for the remaining cancelled date.");
        Check((await CountsAsync(provider)).States == before.States + first.PlayerCount
            && (await Store(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == result.PublicationId,
            "Post-publication cancellation undid the committed head or produced another day's player states.");
        control.HoldAfterPublishedDate = null;
    }

    private static async Task VerifyRecoveryDuringPausedGenerationAsync(ServiceProvider provider, CardPublicationInfo annual, GenerationControl control)
    {
        control.HoldDate = Day(12);
        control.HoldStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(12), Day(12), annual.PublicationId, "recover-paused-generation")));
        var processing = Process(provider);
        await control.HoldStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Processor(provider, service => service.RecoverAsync(CancellationToken.None));
        var recovered = await Manage(provider, service => service.GetJobAsync(job.JobId));
        var before = await CountsAsync(provider);
        await processing.WaitAsync(TimeSpan.FromSeconds(10));
        var after = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(recovered.Status == "interrupted" && recovered.Days.Single().Status == "interrupted"
            && after.Status == recovered.Status && after.Days.Single().Status == recovered.Days.Single().Status
            && after.Days.Single().ErrorCode == recovered.Days.Single().ErrorCode && after.Days.Single().RunId is null
            && await CountsAsync(provider) == before,
            "A paused producer resumed after recovery and changed terminal day status or created an orphan active run.");
        control.HoldDate = null;
    }

    private static async Task VerifyRecoveryAfterFinalPublishedCommitAsync(ServiceProvider provider, CardPublicationInfo annual, GenerationControl control)
    {
        control.HoldAfterPublishedDate = Day(13);
        control.Published = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = await Manage(provider, service => service.StartAsync(new(2027, Day(13), Day(13), annual.PublicationId, "recover-after-final-publish")));
        var processing = Process(provider);
        var result = await control.Published.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var beforeRecovery = await CountsAsync(provider);
        await Processor(provider, service => service.RecoverAsync(CancellationToken.None));
        var recovered = await Manage(provider, service => service.GetJobAsync(job.JobId));
        var day = recovered.Days.Single();
        Check(recovered.Status == "succeeded" && recovered.SucceededDays == 1 && !recovered.CanCancel && !recovered.CanRetry
            && recovered.CompletedAt.HasValue && day.Status == "succeeded" && day.RunId == result.Run.RunId
            && day.PublicationId == result.PublicationId && day.ErrorCode is null,
            "Recovery requested a retry or marked interrupted after the final day's publication had already committed atomically.");
        await processing.WaitAsync(TimeSpan.FromSeconds(10));
        var afterCallback = await Manage(provider, service => service.GetJobAsync(job.JobId));
        Check(afterCallback.Status == "succeeded" && afterCallback.Days.Single().Status == "succeeded"
            && afterCallback.Days.Single().RunId == day.RunId && afterCallback.Days.Single().PublicationId == day.PublicationId
            && (await Store(provider, store => store.GetRunAsync(day.RunId!.Value))).Status == "succeeded"
            && (await Store(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == result.PublicationId
            && await CountsAsync(provider) == beforeRecovery,
            "The delayed producer callback regressed recovered success, changed its head or created additional artifacts.");
        control.HoldAfterPublishedDate = null;
    }

    private static async Task<Fixture> SeedAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        var players = new[] { new Player { FullName = "Alpha daily fixture", BrefPlayerId = "dailymgmt01" },
            new Player { FullName = "Beta daily fixture", BrefPlayerId = "dailymgmt02" } };
        db.AddRange(new Season { StartYear = 2025, EndYear = 2026, Label = "Daily management annual fixture" },
            new Season { StartYear = 2026, EndYear = 2027, Label = "Daily management target fixture" });
        db.AddRange(players);
        await db.SaveChangesAsync();
        return new(players.Select(player => player.PlayerId).Order().ToArray());
    }

    private static async Task<CardPublicationInfo> PublishAnnualAsync(ServiceProvider provider, long[] players)
    {
        var snapshot = await Store(provider, store => store.CaptureAsync(new("annual", 2026, null, players, [], true,
            "fixture-complete-empty-annual-catalogue", true, players, "fixture-annual-universe-v1")));
        var entries = new List<CardPublicationEntry>();
        foreach (var player in players)
        {
            var card = await Store(provider, store => store.CalculateSeasonAsync(snapshot.SnapshotId, player));
            entries.Add(new(player, card.CardId));
        }
        return await Store(provider, store => store.PublishAsync(new(snapshot.SnapshotId, entries)));
    }

    private static DateOnly Day(int day) => new(2026, 10, day);
    private sealed record Fixture(long[] Players);
    private sealed record Counts(int Snapshots, int States, int Jobs, int Days, int Runs, int Publications);
    private static async Task<Counts> CountsAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        return new(await db.CardInputSnapshots.CountAsync(), await db.PlayerDailyStates.CountAsync(), await db.DailyCardJobs.CountAsync(),
            await db.DailyCardJobDays.CountAsync(), await db.CardGenerationRuns.CountAsync(), await db.CardPublications.CountAsync());
    }
    private static async Task<T> Manage<T>(ServiceProvider provider, Func<IDailyCardManagementService, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IDailyCardManagementService>()); }
    private static async Task<T> Store<T>(ServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task UseStore(ServiceProvider provider, Func<ICardPersistenceStore, Task> action)
    { await using var scope = provider.CreateAsyncScope(); await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task WithContext(ServiceProvider provider, Func<NbaDbContext, Task> action)
    { await using var scope = provider.CreateAsyncScope(); await action(scope.ServiceProvider.GetRequiredService<NbaDbContext>()); }
    private static async Task<long?> Process(ServiceProvider provider)
    { await using var scope = provider.CreateAsyncScope(); return await scope.ServiceProvider.GetRequiredService<IDailyCardJobProcessor>().ProcessNextAsync(CancellationToken.None); }
    private static async Task Processor(ServiceProvider provider, Func<IDailyCardJobProcessor, Task> action)
    { await using var scope = provider.CreateAsyncScope(); await action(scope.ServiceProvider.GetRequiredService<IDailyCardJobProcessor>()); }
    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba")).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        return new(options.Options);
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private static async Task ThrowsAsync<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { _checks++; return; } throw new InvalidOperationException(message); }
    private sealed class FixedClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero); }

    private sealed class Manifest(long[] players) : IDailyCardManifestBuilder
    {
        public List<DateOnly> Calls { get; } = [];
        public HashSet<DateOnly> WaitingDates { get; } = [];
        public int Revision { get; set; } = 1;
        public Task<DailyCardManifestReport> BuildAsync(int seasonEndYear, DateOnly asOfDateExclusive,
            long referencePublicationId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(asOfDateExclusive);
            if (WaitingDates.Contains(asOfDateExclusive)) throw new DailyCardSourceNotReadyException("fixture_catalogue_not_ready", "Private fixture source detail.");
            var request = new CardInputReadRequest("daily", seasonEndYear, asOfDateExclusive, players, [],
                SourceCatalogVersion: "verified-empty-prefix-revision-" + Revision, QualityAccepted: true,
                ExpectedPlayerIds: players, PlayerUniverseVersion: "fixture-daily-universe-v1",
                AttestationEvidenceJson: "{\"fixture\":\"independently verified no-games prefix\"}");
            return Task.FromResult(new DailyCardManifestReport(request, 0, players.Length, 0, "{}", 0));
        }
    }

    private sealed class GenerationControl
    {
        public HashSet<DateOnly> FailAfterOneItem { get; } = [];
        public DateOnly? HoldDate { get; set; }
        public TaskCompletionSource? HoldStarted { get; set; }
        public DateOnly? ThrowAfterPublishedDate { get; set; }
        public DateOnly? HoldAfterPublishedDate { get; set; }
        public TaskCompletionSource<DailyStateGenerationResult>? Published { get; set; }
    }

    private sealed class ControlledGeneration(ICardPersistenceStore store, GenerationControl control) : IDailyStateGenerationService
    {
        public async Task<DailyStateGenerationResult> GenerateAsync(DailyStateGenerationRequest request, CancellationToken cancellationToken = default)
        {
            var snapshot = await store.LoadSnapshotAsync(request.SnapshotId, cancellationToken);
            var date = snapshot.Capture.AsOfDateExclusive!.Value;
            if (control.HoldDate == date)
            {
                control.HoldStarted!.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            if (control.FailAfterOneItem.Remove(date))
            {
                var profile = await store.EnsureProfileAsync("daily", cancellationToken);
                var run = await store.CreateRunAsync(new("daily", snapshot.Capture.SeasonEndYear, date, snapshot.SnapshotId,
                    snapshot.Capture.PlayerIds, request.IdempotencyKey, $"daily:{snapshot.Capture.SeasonEndYear}:{date:yyyy-MM-dd}:{profile.ProfileId}:full",
                    ReferencePublicationId: request.ReferencePublicationId, OwningDailyJobId: request.OwningDailyJobId), cancellationToken);
                var player = run.ExpectedPlayerIds.First();
                var reference = await store.GetPublicationAsync(request.ReferencePublicationId, cancellationToken);
                var annual = reference.Items.Single(item => item.PlayerId == player).AnnualCardId;
                var state = await store.CalculateDailyAsync(snapshot.SnapshotId, player, annual, cancellationToken);
                await store.SaveRunItemAsync(run.RunId, player, "succeeded", dailyStateId: state.StateId, cancellationToken: cancellationToken);
                throw new IOException("Controlled interruption after a committed successful player.");
            }
            var result = await new DailyStateGenerationService(store).GenerateAsync(request, cancellationToken);
            if (control.ThrowAfterPublishedDate == date)
            {
                if (result.PublicationStatus != "published") throw new InvalidOperationException("The post-commit fixture did not publish.");
                throw new IOException("Controlled lost acknowledgement after the publication transaction committed.");
            }
            if (control.HoldAfterPublishedDate == date)
            {
                if (result.PublicationStatus != "published") throw new InvalidOperationException("The post-commit cancellation fixture did not publish.");
                control.Published!.TrySetResult(result);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return result;
        }
    }
}
