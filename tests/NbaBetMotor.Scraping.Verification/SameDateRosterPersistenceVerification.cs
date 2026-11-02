using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Versioned production paths in a disposable database; never rewrites an archived profile or day.</summary>
internal static class SameDateRosterPersistenceVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    // Keep this provider-heavy fixture in a fresh process so it does not consume
    // EF's process-wide service-provider cache budget for unrelated verification groups.
    public static async Task RunInSeparateProcessAsync(string connectionString)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(SameDateRosterPersistenceVerification).Assembly.Location);
        start.ArgumentList.Add("--inactive-roster-persistence-only");
        start.Environment["NBA_SCRAPE_TEST_CONNECTION_STRING"] = connectionString;
        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("The isolated same-date verification process did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw new InvalidOperationException("The isolated same-date verification process timed out.");
        }
        var stdout = await output;
        var stderr = await error;
        if (process.ExitCode != 0)
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString);
            var diagnostics = stdout + stderr;
            foreach (var secret in new[] { connectionString, settings.Password })
                if (!string.IsNullOrEmpty(secret)) diagnostics = diagnostics.Replace(secret, "[redacted]", StringComparison.Ordinal);
            throw new InvalidOperationException($"Isolated same-date verification failed (exit {process.ExitCode}).\n{diagnostics}");
        }
        Console.Write(stdout);
    }

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Same-date persistence verification requires an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "inactive_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            // Reproduce two inactive observations with no available player-period facts.
            // This is done before capture: frozen inputs are never edited by the test.
            await using (var db = Context(isolated))
            {
                await db.Games.Where(g => g.GameId == fixture.Games[3])
                    .ExecuteUpdateAsync(set => set.SetProperty(g => g.GameDate, Day(3)));
                var tiedGames = fixture.Games.Skip(2).Take(2).ToArray();
                await db.GamePlayers.Where(p => p.PlayerId == fixture.Known && tiedGames.Contains(p.GameId))
                    .ExecuteUpdateAsync(set => set.SetProperty(p => p.ParticipationStatus, ParticipationStatuses.Inactive)
                        .SetProperty(p => p.IsStarter, (bool?)null));
                await db.PlayerBoxScores.Where(p => p.PlayerId == fixture.Known && tiedGames.Contains(p.GameId)).ExecuteDeleteAsync();
            }
            await using var provider = Provider(isolated, new Manifest(fixture));
            var source = (await Call<IHistoricalCardSourceService, HistoricalSourceCaptureResult>(provider,
                service => service.CaptureAsync(2024))).Source;
            var input = await Call<IHistoricalCalculationInputReader, HistoricalCalculationInput>(provider,
                reader => reader.LoadAsync(source.SourceId, fixture.PublicationId));
            Check(input.Observations.Count(row => row.PlayerId == fixture.Known && row.GameDate == Day(3)
                && row.Participation == CardParticipation.Inactive) == 2, "The frozen fixture lost one inactive observation.");
            var legacy = await SeedLegacyProfile(isolated);
            var dataset = await SeedLegacyDataset(isolated, input, legacy);
            var legacyDay = new HistoricalPlayerDayCalculator().Calculate(input, Day(3), CardCalculationProfile.LegacyDailyVersion);
            await Call<IHistoricalPlayerDatasetStore, HistoricalDayWriteReceipt>(provider, store => store.WriteDayAsync(dataset, legacyDay));
            var archived = await LegacyFingerprint(isolated, dataset, legacy.ProfileId);
            var read = await Call<IHistoricalPlayerDatasetStore, HistoricalDatasetInfo>(provider, store => store.GetAsync(dataset));
            Check(read.ProfileId == legacy.ProfileId && read.Days.Single(d => d.AsOfDateExclusive == Day(3)).Status == "ready",
                "An archived v2 dataset became unreadable after the default profile changed.");
            await Reject(() => Call<IHistoricalPlayerDatasetStore, HistoricalDayWriteReceipt>(provider,
                store => store.WriteDayAsync(dataset, new HistoricalPlayerDayCalculator().Calculate(input, Day(3)))),
                "A v3 result was accepted into an archived v2 dataset.");
            await Reject(() => Task.FromResult(new HistoricalPlayerDayTimeline(input, CardCalculationProfile.LegacyDailyVersion).AdvanceTo(Day(5))),
                "An archived strict v2 timeline silently adopted v3 inactive semantics.");
            var job = await Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(provider,
                queue => queue.EnqueueAsync(new(2024, source.SourceId, fixture.PublicationId, Day(1), Day(5), "inactive-v3")));
            Check(job.Dataset.DatasetId != dataset && job.Dataset.ProfileId != legacy.ProfileId
                && job.Dataset.SourceId == source.SourceId && job.Dataset.ReferencePublicationId == fixture.PublicationId,
                "A new profile reused the old dataset or changed its sealed source/reference.");
            Check(await Call<IHistoricalDatasetJobProcessor, long?>(provider, worker => worker.ProcessNextAsync(default)) == job.JobId,
                "The real historical processor did not consume the new-profile request.");
            var complete = await Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(provider, queue => queue.GetJobAsync(job.JobId));
            Check(complete.Status == "prepared" && complete.Dataset.Days.All(day => day.Status == "ready"),
                "The historical worker did not pass the inactive date and prepare its entire frozen calendar.");
            var publication = await Call<IHistoricalDatasetPublicationService, HistoricalDatasetPublicationInfo>(provider,
                service => service.PublishAsync(job.JobId));
            Check(publication.DatasetId == job.Dataset.DatasetId, "The new historical calculation could not publish its typed results.");
            await VerifyLegacyHistoricalWorker(isolated, provider, input, legacy);
            await VerifyDailyAndLegacyHead(isolated, provider, fixture, input, legacy);
            Check(await LegacyFingerprint(isolated, dataset, legacy.ProfileId) == archived,
                "New-profile daily/historical production changed archived profile/day IDs, hashes, values or timestamps.");
            await using (var db = Context(isolated))
            {
                var current = await db.CardProfiles.AsNoTracking().SingleAsync(p => p.Kind == "daily" && p.Version == CardCalculationProfile.DailyVersion);
                Check(current.ProfileHash != legacy.ProfileHash && current.ParametersJson.Contains("equivalent-inactive-only-v1", StringComparison.Ordinal),
                    "The new profile did not freeze its explicit inactive-equivalence policy.");
                var known = await db.HistoricalPlayerDays.AsNoTracking().SingleAsync(p => p.DatasetId == job.Dataset.DatasetId
                    && p.AsOfDateExclusive == Day(5) && p.PlayerId == fixture.Known);
                Check(known.TeamStintsJson == "[]" && known.IssuesJson.Contains("team_stints_unavailable_same_date", StringComparison.Ordinal),
                    "Typed persistence manufactured a chronological team transition for an ambiguous date.");
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Same-date roster persistence verification passed: {_checks} isolated checks for legacy preservation, separate profiles/datasets, inactive-day storage and daily/historical publication.");
    }

    private static async Task VerifyLegacyHistoricalWorker(string connection, IServiceProvider provider,
        HistoricalCalculationInput input, CardProfileRecord legacy)
    {
        var dataset = await SeedLegacyDataset(connection, input, legacy, Day(3), Day(5));
        long jobId;
        await using (var db = Context(connection))
        {
            var job = new HistoricalDatasetJobRecord { SeasonEndYear = 2024, FromDate = Day(3), ToDate = Day(5),
                ReferencePublicationId = input.ReferencePublicationId, SourceId = input.Source.SourceId, DatasetId = dataset,
                ProfileId = legacy.ProfileId, IdempotencyKey = "legacy-historical-worker", CreatedAt = DateTimeOffset.UtcNow };
            db.HistoricalDatasetJobs.Add(job); await db.SaveChangesAsync(); jobId = job.JobId;
        }
        Check(await Call<IHistoricalDatasetJobProcessor, long?>(provider, worker => worker.ProcessNextAsync(default)) == jobId,
            "The real historical worker did not inspect the archived-profile request.");
        var stopped = await Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(provider, queue => queue.GetJobAsync(jobId));
        var known = input.Observations.First(row => row.GameDate == Day(3) && row.Participation == CardParticipation.Inactive).PlayerId;
        Check(stopped.Status == "failed" && stopped.ErrorCode == "historical_same_date_roster_ambiguous"
            && stopped.LastCompletedDate == Day(3) && stopped.Dataset.Days.Count(d => d.Status == "ready") == 1
            && stopped.Message!.Contains(known.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            && stopped.Message.Contains("2024-01-03", StringComparison.Ordinal)
            && input.Observations.Where(row => row.PlayerId == known && row.GameDate == Day(3))
                .All(row => stopped.Message.Contains(row.GameId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)),
            "A legacy worker adopted the v3 policy or lost actionable player/date/game details and its successful checkpoint.");
        await using var verify = Context(connection);
        var retained = await verify.HistoricalPlayerDays.AsNoTracking().Where(p => p.DatasetId == dataset).ToArrayAsync();
        Check(retained.Length == stopped.Dataset.Days.Single(d => d.Status == "ready").ExpectedPlayerCount
            && retained.All(row => row.AsOfDateExclusive == Day(3)),
            "The legacy worker wrote a new-policy result after encountering its unsupported date.");
    }

    private static async Task VerifyDailyAndLegacyHead(string connection, IServiceProvider provider,
        HistoricalPlayerDayVerification.Fixture fixture, HistoricalCalculationInput input, CardProfileRecord legacy)
    {
        var playerIds = input.References.Select(r => r.PlayerId).Concat(input.Source.Games.SelectMany(g => g.RosterPlayerIds))
            .Append(fixture.Newcomer).Distinct().Order().ToArray();
        var prior = await Call<ICardPersistenceStore, StoredSeasonCard>(provider, store => store.GetSeasonAsync(fixture.AnnualCardId));
        var oldRequest = new CardInputReadRequest("daily", 2024, Day(3), playerIds,
            fixture.Games.Take(2).ToArray(), false, "inactive-daily-prior", true, playerIds,
            "inactive-daily-prior-universe", ReviewPolicy: "exclude_pending_reviews_v1");
        var oldSnapshot = await Call<ICardPersistenceStore, StoredCardSnapshot>(provider, store => store.CaptureAsync(oldRequest));
        var oldValue = new DailyStateCalculator().Calculate(fixture.Known, 2024, Day(3),
            oldSnapshot.Capture.Rows.Select(row => row.Game), prior.Value, CardCalculationProfile.LegacyDailyVersion);
        var payload = Json(oldValue);
        long oldStateId, oldPublicationId;
        await using (var db = Context(connection))
        {
            var state = new PlayerDailyStateRecord
            {
                PlayerId = fixture.Known, SeasonEndYear = 2024, AsOfDateExclusive = Day(3), SnapshotId = oldSnapshot.SnapshotId,
                ProfileId = legacy.ProfileId, AnnualCardId = prior.CardId,
                AnnualDependencyHash = HashText($"annual:{prior.CardId}:{prior.ResultHash}"), InputHash = oldSnapshot.InputHash,
                PayloadJson = payload, ResultHash = HashText(payload), CalculatedAt = DateTimeOffset.UtcNow
            };
            db.PlayerDailyStates.Add(state); await db.SaveChangesAsync(); oldStateId = state.StateId;
            var pub = new CardPublicationRecord { Kind = "daily", SeasonEndYear = 2024, AsOfDateExclusive = Day(3),
                ProfileId = legacy.ProfileId, SnapshotId = oldSnapshot.SnapshotId, ReferencePublicationId = fixture.PublicationId,
                PublicationScope = "subset", ExpectedPlayerIds = [fixture.Known], ManifestHash = Hash(new { fixture.Known, state.StateId }) };
            db.CardPublications.Add(pub); await db.SaveChangesAsync();
            db.CardPublicationItems.Add(new() { PublicationId = pub.PublicationId, PlayerId = fixture.Known, DailyStateId = state.StateId });
            await db.SaveChangesAsync();
            await db.CardPublications.Where(p => p.PublicationId == pub.PublicationId).ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, "published").SetProperty(p => p.PublishedAt, DateTimeOffset.UtcNow));
            db.CardPublicationHeads.Add(new() { HeadKey = $"daily:2024:{legacy.ProfileId}:subset:2024-01-03", Kind = "daily",
                SeasonEndYear = 2024, ProfileId = legacy.ProfileId, PublicationScope = "subset", AsOfDateExclusive = Day(3),
                PublicationId = pub.PublicationId, Revision = 1 });
            await db.SaveChangesAsync(); oldPublicationId = pub.PublicationId;
        }
        var head = await Call<ICardPersistenceStore, CardPublicationInfo?>(provider,
            store => store.GetHeadAsync("daily", 2024, Day(3), publicationScope: "subset"));
        Check(head?.PublicationId == oldPublicationId, "A legacy daily head disappeared when a v3 profile was created.");
        var oldRead = await Call<ICardPersistenceStore, StoredDailyState>(provider, store => store.GetDailyAsync(oldStateId));
        Check(Json(oldRead.Value) == payload && oldRead.ProfileId == legacy.ProfileId,
            "Reading an archived daily state reinterpreted or recalculated its payload.");
        await VerifyLegacyDailyJob(connection, provider, fixture.PublicationId, oldSnapshot, legacy);
        var request = oldRequest with { AsOfDateExclusive = Day(5), ExpectedGameIds = fixture.Games.Take(4).ToArray(),
            SourceCatalogVersion = "inactive-daily-current", PlayerUniverseVersion = "inactive-daily-current-universe" };
        var snapshot = await Call<ICardPersistenceStore, StoredCardSnapshot>(provider, store => store.CaptureAsync(request));
        var result = await Call<IDailyStateGenerationService, DailyStateGenerationResult>(provider,
            service => service.GenerateAsync(new(snapshot.SnapshotId, "inactive-daily-v3", fixture.PublicationId)));
        Check(result.Run.Status == "succeeded" && result.PublicationStatus == "published",
            "The actual daily generation/publication path still rejected equivalent inactive observations.");
        var stateRead = await Call<ICardPersistenceStore, StoredDailyState>(provider,
            store => store.GetDailyAsync(result.Run.Items.Single(i => i.PlayerId == fixture.Known).DailyStateId!.Value));
        Check(stateRead.Value.ProfileVersion == CardCalculationProfile.DailyVersion && stateRead.Value.TeamStints.Count == 0
            && stateRead.Value.Windows[5].RosterGameIds.Contains(fixture.Games[2])
            && stateRead.Value.Windows[5].RosterGameIds.Contains(fixture.Games[3])
            && !stateRead.Value.Windows[5].PlayedGameIds.Contains(fixture.Games[2])
            && !stateRead.Value.Windows[5].PlayedGameIds.Contains(fixture.Games[3]),
            "Daily storage dropped an inactive roster observation or added it to played-game windows.");
        Check((await Call<ICardPersistenceStore, CardPublicationInfo?>(provider,
            store => store.GetHeadAsync("daily", 2024, current: true)))?.PublicationId == result.PublicationId,
            "The new daily current head did not resolve to the v3 publication.");
    }

    private static async Task VerifyLegacyDailyJob(string connection, IServiceProvider provider, long reference,
        StoredCardSnapshot snapshot, CardProfileRecord legacy)
    {
        long jobId;
        await using (var db = Context(connection))
        {
            var job = new DailyCardJobRecord { SeasonEndYear = 2024, FromDate = Day(3), ToDate = Day(3),
                ReferencePublicationId = reference, IdempotencyKey = "archived-profile-queued-job", CreatedAt = DateTimeOffset.UtcNow };
            db.DailyCardJobs.Add(job); await db.SaveChangesAsync(); jobId = job.JobId;
            var run = new CardGenerationRunRecord { Kind = "daily", SeasonEndYear = 2024, AsOfDateExclusive = Day(3),
                ProfileId = legacy.ProfileId, SnapshotId = snapshot.SnapshotId, ReferencePublicationId = reference,
                ExpectedPlayerIds = snapshot.Capture.PlayerIds.Order().ToArray(), IdempotencyKey = $"daily-job:{jobId}:2024-01-03",
                LogicalJobKey = $"daily:2024:2024-01-03:{legacy.ProfileId}:full", Status = "failed", ReadinessStatus = "ready",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.CardGenerationRuns.Add(run); await db.SaveChangesAsync();
            db.DailyCardJobDays.Add(new() { JobId = jobId, AsOfDateExclusive = Day(3), SnapshotId = snapshot.SnapshotId, RunId = run.RunId });
            await db.SaveChangesAsync();
        }
        Check(await Call<IDailyCardJobProcessor, long?>(provider, processor => processor.ProcessNextAsync(default)) == jobId,
            "The queued legacy-profile job was not inspected by the real daily processor.");
        var stopped = await Call<IDailyCardManagementService, DailyCardJobInfo>(provider, service => service.GetJobAsync(jobId));
        Check(stopped.Status == "failed" && stopped.Days.Single().ErrorCode == "daily_profile_changed",
            "A queued legacy daily job was silently recalculated under the new profile.");
        try
        {
            await Call<IDailyCardManagementService, DailyCardJobInfo>(provider,
                service => service.RetryAsync(jobId, new("archived-profile-retry")));
        }
        catch (DailyCardJobConflictException)
        { _checks++; return; }
        throw new InvalidOperationException("A legacy-bound retry was allowed to mix old and new calculation profiles.");
    }

    private static async Task<CardProfileRecord> SeedLegacyProfile(string connection)
    {
        // Exact archived v2 parameter shape, deliberately without v3 policy keys.
        var parameters = Json(new { scopes = new[] { "H1", "H2" }, windows = new[] { 5, 10, 20 }, halfLifeEqualsWindow = true,
            shotPriorAttempts = 20m, projector = ScopeProjector.Version, counts = "totals-and-per-game",
            missing = "field-paired-nullable-v1", roster = "observed-window-known-denominator-v1",
            whitelist = new[] { "secondsPlayed", "fgm", "fga", "fg2m", "fg2a", "fg3m", "fg3a", "ftm", "fta",
                "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts" } });
        var profile = new CardProfileRecord { Kind = "daily", Version = CardCalculationProfile.LegacyDailyVersion,
            CalculatorVersion = CardCalculationProfile.CalculatorVersion, NumericContractVersion = "decimal-mathpow-v1",
            ParametersJson = parameters, ProfileHash = Hash(new { kind = "daily", version = CardCalculationProfile.LegacyDailyVersion,
                calculator = CardCalculationProfile.CalculatorVersion, numeric = "decimal-mathpow-v1", parameters }), CreatedAt = DateTimeOffset.UtcNow };
        await using var db = Context(connection); db.CardProfiles.Add(profile); await db.SaveChangesAsync(); return profile;
    }

    private static async Task<long> SeedLegacyDataset(string connection, HistoricalCalculationInput input, CardProfileRecord profile,
        DateOnly? selectedFrom = null, DateOnly? selectedTo = null)
    {
        var source = input.Source;
        var fromDate = selectedFrom ?? Day(1); var toDate = selectedTo ?? Day(5);
        var days = source.Games.Select(g => g.GameDate).Where(date => date >= fromDate && date <= toDate).Distinct().Order().Select(date => new
        {
            AsOfDateExclusive = date, ExpectedPlayerCount = input.References.Select(r => r.PlayerId)
                .Concat(source.Games.Where(g => g.GameDate < date).SelectMany(g => g.RosterPlayerIds)).Distinct().Count()
        }).ToArray();
        var dataset = new HistoricalPlayerDatasetRecord { SourceId = source.SourceId, ReferencePublicationId = input.ReferencePublicationId,
            ProfileId = profile.ProfileId, SeasonEndYear = 2024, FromDate = fromDate, ToDate = toDate,
            ContractVersion = HistoricalExclusionPolicy.Contract(source.ExclusionPolicy),
            ExpectedDayCount = days.Length, ExpectedPlayerDayCount = days.Sum(day => (long)day.ExpectedPlayerCount), CreatedAt = DateTimeOffset.UtcNow,
            DatasetHash = Hash(new { contractVersion = HistoricalExclusionPolicy.Contract(source.ExclusionPolicy), source.SourceId, source.SourceHash,
                source.SnapshotId, referencePublicationId = input.ReferencePublicationId, referenceManifestHash = input.ReferenceManifestHash,
                profileHash = profile.ProfileHash, fromDate, toDate, days }) };
        await using var db = Context(connection); db.HistoricalPlayerDatasets.Add(dataset); await db.SaveChangesAsync(); return dataset.DatasetId;
    }

    private static async Task<string> LegacyFingerprint(string connection, long dataset, long profile)
    {
        await using var db = Context(connection);
        var ids = await db.HistoricalPlayerDays.Where(p => p.DatasetId == dataset).Select(p => p.PlayerDayId).ToArrayAsync();
        return Json(new { profile = await db.CardProfiles.AsNoTracking().SingleAsync(p => p.ProfileId == profile),
            dataset = await db.HistoricalPlayerDatasets.AsNoTracking().SingleAsync(p => p.DatasetId == dataset),
            days = await db.HistoricalDatasetDays.AsNoTracking().Where(d => d.DatasetId == dataset).OrderBy(d => d.AsOfDateExclusive).ToArrayAsync(),
            players = await db.HistoricalPlayerDays.AsNoTracking().Where(p => p.DatasetId == dataset).OrderBy(p => p.PlayerDayId).ToArrayAsync(),
            windows = await db.HistoricalPlayerWindows.AsNoTracking().Where(w => ids.Contains(w.PlayerDayId)).OrderBy(w => w.PlayerDayId).ThenBy(w => w.WindowSize).ToArrayAsync(),
            halves = await db.HistoricalPlayerWindowHalves.AsNoTracking().Where(h => ids.Contains(h.PlayerDayId)).OrderBy(h => h.PlayerDayId).ThenBy(h => h.WindowSize).ThenBy(h => h.Scope).ToArrayAsync() });
    }

    private sealed class Manifest(HistoricalPlayerDayVerification.Fixture fixture) : ISeasonCardManifestBuilder
    {
        public Task<SeasonCardManifestReport> BuildAsync(int year, CancellationToken cancellationToken = default)
        {
            long[] players = [fixture.Known, fixture.Newcomer, fixture.Future];
            var dates = new[] { Day(1), Day(2), Day(3), Day(3), Day(5) };
            var evidence = JsonSerializer.Serialize(new { sourceRegularGameBindings = fixture.Games.Select((id, index) =>
                new { gameId = id, gameDate = dates[index].ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }) });
            var request = new CardInputReadRequest("annual", year, null, players, fixture.Games, true,
                "inactive-catalogue", true, players, "inactive-universe", evidence, "exclude_pending_reviews_v1");
            return Task.FromResult(new SeasonCardManifestReport(request, 5, 3, new(2024, 4, 15), 1, "{}"));
        }
        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int year, CancellationToken cancellationToken = default) => BuildAsync(year, cancellationToken);
    }

    private static ServiceProvider Provider(string connection, ISeasonCardManifestBuilder? manifest = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddInfrastructure(config);
        services.AddScoped<IDailyStateGenerationService, DailyStateGenerationService>();
        if (manifest is not null) services.AddSingleton(manifest);
        return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<TResult> Call<TService, TResult>(IServiceProvider provider, Func<TService, Task<TResult>> action) where TService : notnull
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<TService>()); }
    // Use the production canonical encoder to seed archived identities, not to derive assertions.
    private static readonly Type Encoder = typeof(CardPersistenceStore).Assembly.GetType("NbaBetMotor.Infrastructure.PlayerCards.CardStorageJson")!;
    private static string Json<T>(T value) => (string)Encoder.GetMethod("Write", BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(typeof(T)).Invoke(null, [value])!;
    private static string Hash<T>(T value) => (string)Encoder.GetMethod("Hash", BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(typeof(T)).Invoke(null, [value])!;
    private static string HashText(string value) => (string)Encoder.GetMethod("HashText", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [value])!;
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static async Task Reject(Func<Task> action, string message)
    { try { await action(); } catch (ArgumentException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
}
