using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Real canonical reads and immutable storage, with synthetic source attestations and no live HTTP.</summary>
internal static class HistoricalDatasetSourceVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical source checks require an explicitly isolated workflow database.");
        _checks = 0;
        var database = Prefix + "hsource_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = database;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var seedProvider = BuildProvider(isolated);
            var fixture = await SeedAsync(isolated);
            var manifest = new Manifest(fixture);
            var control = new ReadControl();
            await using var provider = BuildProvider(isolated, manifest, control);
            var originalSource = await VerifyReferenceFreeConcurrentCaptureAsync(isolated, provider, fixture);
            fixture = await AddReferenceAsync(isolated, seedProvider, fixture);
            await VerifyPreviewAsync(isolated, provider, manifest, control, fixture, originalSource);
            await VerifyFullExclusionGuardsAsync(isolated, provider, manifest, fixture, originalSource);
            await VerifyMissingReviewRosterAsync(isolated, provider, fixture, originalSource);
            await VerifyAtomicFailureAsync(isolated, provider, manifest, control);
            await VerifyFrozenReuseAsync(isolated, provider, manifest, fixture, originalSource);
            await VerifySourceFailuresAsync(isolated, provider, manifest, control, fixture);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical source verification passed: {_checks} isolated checks for read-only scope, strict chronology, reference-free capture, concurrent reuse, atomic rollback and frozen evidence.");
    }

    private static ServiceProvider BuildProvider(string connectionString, Manifest? manifest = null, ReadControl? control = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = connectionString }).Build();
        var services = new ServiceCollection();
        services.AddLogging(); services.AddInfrastructure(configuration);
        services.AddSingleton<TimeProvider>(new Clock());
        if (manifest is not null) services.AddSingleton<ISeasonCardManifestBuilder>(manifest);
        if (control is not null)
        {
            services.AddScoped<CardInputReader>();
            services.AddScoped<ICardInputReader>(scope => new ControlledReader(scope.GetRequiredService<CardInputReader>(), control));
        }
        return services.BuildServiceProvider();
    }

    private static async Task<StoredHistoricalCardSource> VerifyReferenceFreeConcurrentCaptureAsync(
        string connectionString, IServiceProvider provider, Fixture fixture)
    {
        Check((await MlCountsAsync(connectionString)).All(count => count == 0), "Source bootstrap did not begin with empty ML storage.");
        var before = await FingerprintAsync(connectionString, includeSources: false);
        var captured = await Task.WhenAll(Source(provider, service => service.CaptureAsync(2024)),
            Source(provider, service => service.CaptureAsync(2024)));
        Check(captured[0].Source.SourceId == captured[1].Source.SourceId && captured.Count(result => result.Reused) == 1,
            "Concurrent identical captures created multiple raw sources or failed their idempotent reuse.");
        var source = captured[0].Source;
        Check(source.SeasonEndYear == 2024 && source.Games.Count == 3 && source.ObservationCount == 3
            && source.Games.Single(game => game.GameId == fixture.ExcludedGame).IsExcluded,
            "Reference-free raw-season capture lost games, observations or review exclusion identity.");
        Check(source.ExclusionPolicy == "exclude_review_games_v2"
            && source.Games.Single(game => game.GameId == fixture.ExcludedGame).RosterPlayerIds.Count == 0
            && source.Games.All(game => game.RowHash.Length == 64) && source.SourceHash.Length == 64,
            "The frozen source retained an excluded roster or lost its explicit policy/hash evidence.");
        await using (var db = Context(connectionString))
        {
            Check(await db.CardInputSnapshots.CountAsync() == 1 && await db.CardInputRows.CountAsync() == 3
                && await db.Set<NbaBetMotor.Domain.Entities.PlayerCards.HistoricalCardSourceRecord>().CountAsync() == 1
                && await db.Set<NbaBetMotor.Domain.Entities.PlayerCards.HistoricalCardSourceGameRecord>().CountAsync() == 3,
                "Shared source preparation duplicated raw history or stored an incomplete catalogue.");
            Check(await db.CardProfiles.CountAsync() == 0 && await db.PlayerSeasonCards.CountAsync() == 0,
                "Raw target-season preparation required or generated a calculation profile/annual card.");
        }
        Check(await FingerprintAsync(connectionString, includeSources: false) == before,
            "Source capture wrote a dataset, job, player-day, daily result or canonical source row.");
        var fingerprint = await FingerprintAsync(connectionString);
        var replay = await Source(provider, service => service.CaptureAsync(2024));
        Check(replay.Reused && replay.Source.SourceId == source.SourceId && await FingerprintAsync(connectionString) == fingerprint,
            "A capture replay wrote data or switched source identity.");
        return source;
    }

    private static async Task VerifyPreviewAsync(string connectionString, IServiceProvider provider,
        Manifest manifest, ReadControl control, Fixture fixture, StoredHistoricalCardSource source)
    {
        var before = await FingerprintAsync(connectionString);
        var selection = new HistoricalSourceSelection(2024, fixture.ReferencePublicationId);
        var preview = await Source(provider, service => service.PreviewAsync(selection));
        Check(preview is { CanCapture: true, Status: "ready", ErrorCode: null }
            && preview.Scope.FromDate == new DateOnly(2023, 10, 1) && preview.Scope.ToDate == new DateOnly(2024, 9, 30),
            "A completed source with a pinned previous annual publication did not normalize its range correctly.");
        Check(preview.ExistingSourceId == source.SourceId && preview.ExistingSnapshotId == source.SnapshotId
            && preview.InputHash == source.SourceHash,
            "Read-only preview failed to identify an exactly compatible frozen source and snapshot.");
        var coverage = preview.Coverage!;
        Check(coverage.SeasonGameCount == 3 && coverage.IncludedSeasonGameCount == 2
            && coverage.ExcludedSeasonGameCount == 1 && coverage.ObservationCount == 3
            && coverage.SeasonRosterPlayerCount == 2 && coverage.MatchDayCount == 3 && coverage.ExpectedPlayerDayCount == 6,
            "Scope preview counted the full-season universe on early days or lost excluded games.");
        Check(coverage.Days.Select(day => day.PlayerCount).SequenceEqual([2, 2, 2])
            && coverage.Days.Select(day => day.GameCount).SequenceEqual([1, 1, 1])
            && coverage.Days.Select(day => day.ExcludedGameCount).SequenceEqual([0, 1, 0]),
            "Scope preview leaked same/future-day newcomers or removed an excluded-only match day.");
        var subset = await Source(provider, service => service.PreviewAsync(selection with { FromDate = Day(2), ToDate = Day(3) }));
        Check(subset.Coverage is { MatchDayCount: 2, ExpectedPlayerDayCount: 4 }
            && subset.Coverage.Days[0].PlayerCount == 2 && subset.Coverage.Days[1].PlayerCount == 2,
            "A subrange discarded earlier source history or counted days outside its range.");
        await Throws<ArgumentException>(() => Source(provider, service => service.PreviewAsync(selection with { FromDate = Day(3), ToDate = Day(1) })),
            "Preview accepted a reversed range.");
        await Throws<ArgumentException>(() => Source(provider, service => service.PreviewAsync(selection with { FromDate = new(2022, 1, 1) })),
            "Preview accepted a date outside the target season.");
        await Throws<ArgumentException>(() => Source(provider, service => service.PreviewAsync(selection with { SeasonEndYear = 2027 })),
            "Preview accepted the current season as a completed historical season.");
        await Throws<ArgumentException>(() => Source(provider, service => service.CaptureAsync(1946)),
            "Source capture accepted an invalid season year.");
        var missing = await Source(provider, service => service.PreviewAsync(selection with { ReferencePublicationId = long.MaxValue }));
        Check(!missing.CanCapture && missing.ErrorCode is not null, "A missing pinned annual publication was accepted.");
        var draft = await Source(provider, service => service.PreviewAsync(selection with { ReferencePublicationId = fixture.DraftPublicationId }));
        Check(!draft.CanCapture && draft.ErrorCode is not null, "An unpublished annual draft was accepted as a complete previous reference.");
        var wrongSeason = await Source(provider, service => service.PreviewAsync(selection with { SeasonEndYear = 2023 }));
        Check(!wrongSeason.CanCapture && wrongSeason.ErrorCode == "historical_reference_missing",
            "A published target-season annual card was accepted as the previous season reference.");
        var noDays = await Source(provider, service => service.PreviewAsync(selection with { FromDate = Day(10), ToDate = Day(20) }));
        Check(!noDays.CanCapture && noDays.ErrorCode == "historical_no_match_days",
            "An interval without a match day was offered as a complete historical dataset scope.");
        manifest.Revision++;
        var changed = await Source(provider, service => service.PreviewAsync(selection));
        Check(changed.CanCapture && changed.InputHash != source.SourceHash && changed.ExistingSourceId is null,
            "Changed catalogue evidence reused an incompatible frozen source.");
        manifest.Revision--;
        control.QualityRejected = true;
        var blocked = await Source(provider, service => service.PreviewAsync(selection));
        Check(!blocked.CanCapture && blocked.Status == "blocked_quality", "Unaccepted raw input quality was exposed as ready.");
        control.QualityRejected = false;
        Check(await FingerprintAsync(connectionString) == before,
            "A preview, invalid request or source-quality check wrote a profile, snapshot, historical source or result.");
    }

    private static async Task VerifyAtomicFailureAsync(string connectionString, IServiceProvider provider,
        Manifest manifest, ReadControl control)
    {
        var before = await FingerprintAsync(connectionString);
        manifest.Revision++;
        await SqlAsync(connectionString, """
            CREATE FUNCTION public.reject_historical_source_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Controlled catalogue write failure' USING ERRCODE='P0001'; END; $$;
            CREATE TRIGGER reject_historical_source_fixture BEFORE INSERT ON ml.historical_card_source_games
            FOR EACH ROW EXECUTE FUNCTION public.reject_historical_source_fixture();
            """);
        try
        {
            await Throws<DbUpdateException>(() => Source(provider, service => service.CaptureAsync(2024)),
                "A deliberate historical catalogue write failure was swallowed.");
        }
        finally
        {
            await SqlAsync(connectionString, "DROP TRIGGER reject_historical_source_fixture ON ml.historical_card_source_games; DROP FUNCTION public.reject_historical_source_fixture();");
        }
        Check(await FingerprintAsync(connectionString) == before,
            "Failed catalogue capture committed a raw snapshot or partial historical source.");
        control.Hold = true; control.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var running = Source(provider, service => service.CaptureAsync(2024, cancellation.Token));
        await control.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Throws<OperationCanceledException>(async () => await running, "In-flight source capture ignored cancellation.");
        control.Hold = false;
        Check(await FingerprintAsync(connectionString) == before,
            "Cancelled source capture left a snapshot, source or child row behind.");
    }

    private static async Task VerifyFullExclusionGuardsAsync(string connection, IServiceProvider provider,
        Manifest manifest, Fixture fixture, StoredHistoricalCardSource original)
    {
        var legacyRequest = (await manifest.BuildAsync(2024)).Request;
        var legacySnapshot = await Store(provider, store => store.CaptureAsync(legacyRequest));
        Check(legacySnapshot.InputHash != original.SourceHash,
            "Full exclusion reused an unversioned retained-roster snapshot hash.");
        await Throws<DbUpdateException>(async () =>
        {
            await using var db = Context(connection);
            db.HistoricalCardSources.Add(new HistoricalCardSourceRecord
            {
                SeasonEndYear = 2024, SnapshotId = legacySnapshot.SnapshotId, SourceHash = legacySnapshot.InputHash,
                ExclusionPolicy = "exclude_review_games_v2", GameCount = 3, ObservationCount = 3, CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }, "SQL accepted a v2 source without its exact snapshot policy attestation.");

        manifest.Revision += 100;
        var fullRequest = HistoricalCardSourceService.FullExclusionRequest((await manifest.BuildAsync(2024)).Request);
        var fullSnapshot = await Store(provider, store => store.CaptureAsync(fullRequest));
        manifest.Revision -= 100;
        await Throws<DbUpdateException>(async () =>
        {
            await using var db = Context(connection);
            db.HistoricalCardSources.Add(new HistoricalCardSourceRecord
            {
                SeasonEndYear = 2024, SnapshotId = fullSnapshot.SnapshotId, SourceHash = fullSnapshot.InputHash,
                ExclusionPolicy = "retain_review_rosters_v1", GameCount = 3, ObservationCount = 3, CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }, "SQL reinterpreted a full-exclusion snapshot as a legacy retained-roster source.");
        var fullId = await InsertSourceAsync(fullSnapshot.SnapshotId, fullSnapshot.InputHash, "exclude_review_games_v2");
        await Throws<DbUpdateException>(() => InsertGameAsync(fullId, fixture.ExcludedGame, Day(2), true, [fixture.Newcomer]),
            "SQL allowed a fully excluded catalogue row to retain a known roster.");
        await Throws<DbUpdateException>(() => InsertGameAsync(fullId, fixture.FirstGame, Day(1), false, []),
            "SQL allowed a nonexcluded catalogue game without its verified roster.");
        foreach (var game in original.Games)
            await InsertGameAsync(fullId, game.GameId, game.GameDate, game.IsExcluded, game.RosterPlayerIds.ToArray());
        await SealAsync(fullId);
        var full = await Source(provider, service => service.GetAsync(fullId));
        Check(full.ExclusionPolicy == "exclude_review_games_v2" && full.Games.Single(game => game.IsExcluded).RosterPlayerIds.Count == 0,
            "A sealed v2 source failed immutable readback or acquired an ignored roster.");

        var legacyId = await InsertSourceAsync(legacySnapshot.SnapshotId, legacySnapshot.InputHash, "retain_review_rosters_v1");
        await Throws<DbUpdateException>(() => InsertGameAsync(legacyId, fixture.ExcludedGame, Day(2), true, []),
            "The v2 migration weakened the legacy nonempty excluded-roster contract.");
        foreach (var game in original.Games)
            await InsertGameAsync(legacyId, game.GameId, game.GameDate, game.IsExcluded,
                game.IsExcluded ? [fixture.Newcomer] : game.RosterPlayerIds.ToArray());
        await SealAsync(legacyId);
        var legacy = await Source(provider, service => service.GetAsync(legacyId));
        Check(legacy.ExclusionPolicy == "retain_review_rosters_v1"
            && legacy.Games.Single(game => game.IsExcluded).RosterPlayerIds.SequenceEqual([fixture.Newcomer])
            && legacy.SourceHash == legacySnapshot.InputHash,
            "A legacy source lost its frozen excluded identity or semantic hash after the v2 migration.");

        var profile = await Store(provider, store => store.EnsureProfileAsync("daily"));
        await Throws<DbUpdateException>(async () =>
        {
            await using var db = Context(connection);
            db.HistoricalPlayerDatasets.Add(new HistoricalPlayerDatasetRecord
            {
                SourceId = fullId, ReferencePublicationId = fixture.ReferencePublicationId, ProfileId = profile.ProfileId,
                SeasonEndYear = 2024, FromDate = Day(1), ToDate = Day(3), ContractVersion = "historical-player-day-v1",
                DatasetHash = new('9', 64), ExpectedDayCount = 3, ExpectedPlayerDayCount = 6, CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }, "SQL bound a v1 dataset contract to a v2 full-exclusion source.");
        await using (var db = Context(connection))
            await Throws<PostgresException>(() => db.Database.MigrateAsync("20261031195536_AddHistoricalDatasetCaptureRequests"),
                "Migration downgrade silently removed the policy while v2 frozen sources existed.");
        Check((await Source(provider, service => service.GetAsync(fullId))).ExclusionPolicy == "exclude_review_games_v2",
            "A rejected migration downgrade changed the sealed full-exclusion source.");

        async Task<long> InsertSourceAsync(long snapshotId, string hash, string policy)
        {
            await using var db = Context(connection);
            var source = new HistoricalCardSourceRecord
            {
                SeasonEndYear = 2024, SnapshotId = snapshotId, SourceHash = hash, ExclusionPolicy = policy,
                GameCount = 3, ObservationCount = 3, CreatedAt = DateTimeOffset.UtcNow
            };
            db.HistoricalCardSources.Add(source); await db.SaveChangesAsync(); return source.SourceId;
        }
        async Task InsertGameAsync(long sourceId, long gameId, DateOnly date, bool excluded, long[] players)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                gameDate = date, gameId, isExcluded = excluded, rosterPlayerIds = players
            });
            await using var db = Context(connection);
            db.HistoricalCardSourceGames.Add(new HistoricalCardSourceGameRecord
            {
                SourceId = sourceId, GameId = gameId, GameDate = date, IsExcluded = excluded, RosterPlayerIds = players,
                RowHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
            });
            await db.SaveChangesAsync();
        }
        async Task SealAsync(long id)
        {
            await using var db = Context(connection);
            await db.HistoricalCardSources.Where(source => source.SourceId == id).ExecuteUpdateAsync(set => set
                .SetProperty(source => source.Status, "ready").SetProperty(source => source.SealedAt, DateTimeOffset.UtcNow));
        }
    }

    private static async Task VerifyMissingReviewRosterAsync(string connection, IServiceProvider provider,
        Fixture fixture, StoredHistoricalCardSource original)
    {
        GamePlayer[] excludedRoster;
        PlayerBoxScore[] excludedBoxes;
        await using (var db = Context(connection))
        {
            excludedRoster = await db.GamePlayers.AsNoTracking().Where(player => player.GameId == fixture.ExcludedGame).ToArrayAsync();
            excludedBoxes = await db.PlayerBoxScores.AsNoTracking().Where(row => row.GameId == fixture.ExcludedGame).ToArrayAsync();
            await db.PlayerBoxScores.Where(row => row.GameId == fixture.ExcludedGame).ExecuteDeleteAsync();
            await db.GamePlayers.Where(player => player.GameId == fixture.ExcludedGame).ExecuteDeleteAsync();
            await db.DataReviewCases.Where(review => review.ReviewId == fixture.ReviewId).ExecuteUpdateAsync(set => set
                .SetProperty(review => review.Status, "pending").SetProperty(review => review.KeepsApprovedData, false));
        }
        try
        {
            var preview = await Source(provider, service => service.PreviewAsync(new(2024, fixture.ReferencePublicationId)));
            Check(preview.CanCapture && preview.Coverage is { ExcludedSeasonGameCount: 1, SeasonRosterPlayerCount: 2, ExpectedPlayerDayCount: 6 },
                "An empty pending-review roster still blocked full exclusion or introduced its former player's identity.");
            await using (var db = Context(connection))
                await db.DataReviewCases.Where(review => review.ReviewId == fixture.ReviewId).ExecuteUpdateAsync(set => set
                    .SetProperty(review => review.Status, "draft"));
            var draft = await Source(provider, service => service.PreviewAsync(new(2024, fixture.ReferencePublicationId)));
            Check(draft.CanCapture && draft.Coverage is { ExcludedSeasonGameCount: 1, ExpectedPlayerDayCount: 6 },
                "An empty draft-review roster was treated differently from a fully excluded pending roster.");
            var captured = (await Source(provider, service => service.CaptureAsync(2024))).Source;
            Check(captured.SourceId != original.SourceId && captured.SourceHash != original.SourceHash
                && captured.Games.Single(game => game.IsExcluded).RosterPlayerIds.Count == 0 && captured.ObservationCount == 3,
                "Empty-review capture retained an unknown roster, changed usable observations, or overwrote an older source.");
            var loaded = await Source(provider, service => service.GetAsync(original.SourceId));
            Check(loaded.SourceHash == original.SourceHash && loaded.ExclusionPolicy == original.ExclusionPolicy,
                "Current review/roster corrections changed a previously sealed source version.");
        }
        finally
        {
            await using var db = Context(connection);
            db.GamePlayers.AddRange(excludedRoster); await db.SaveChangesAsync();
            db.PlayerBoxScores.AddRange(excludedBoxes); await db.SaveChangesAsync();
            await db.DataReviewCases.Where(review => review.ReviewId == fixture.ReviewId).ExecuteUpdateAsync(set => set
                .SetProperty(review => review.Status, "pending").SetProperty(review => review.KeepsApprovedData, true));
        }

        GamePlayer[] includedRoster;
        PlayerBoxScore[] includedBoxes;
        await using (var db = Context(connection))
        {
            includedRoster = await db.GamePlayers.AsNoTracking().Where(player => player.GameId == fixture.LastGame).ToArrayAsync();
            includedBoxes = await db.PlayerBoxScores.AsNoTracking().Where(row => row.GameId == fixture.LastGame).ToArrayAsync();
            await db.PlayerBoxScores.Where(row => row.GameId == fixture.LastGame).ExecuteDeleteAsync();
            await db.GamePlayers.Where(player => player.GameId == fixture.LastGame).ExecuteDeleteAsync();
        }
        try
        {
            var preview = await Source(provider, service => service.PreviewAsync(new(2024, fixture.ReferencePublicationId)));
            Check(!preview.CanCapture && preview.ErrorCode == "historical_source_catalogue_changed",
                "The full-exclusion policy accepted a missing roster on a nonexcluded game.");
        }
        finally
        {
            await using var db = Context(connection); db.GamePlayers.AddRange(includedRoster); await db.SaveChangesAsync();
            db.PlayerBoxScores.AddRange(includedBoxes); await db.SaveChangesAsync();
        }
    }

    private static async Task VerifyFrozenReuseAsync(string connectionString, IServiceProvider provider,
        Manifest manifest, Fixture fixture, StoredHistoricalCardSource first)
    {
        var request = HistoricalCardSourceService.FullExclusionRequest((await manifest.BuildAsync(2024)).Request);
        var preparedSnapshot = await Store(provider, store => store.CaptureAsync(request));
        var beforeOther = await FingerprintAsync(connectionString, includeSources: false);
        var next = await Source(provider, service => service.CaptureAsync(2024));
        Check(!next.Reused && next.Source.SourceId != first.SourceId && next.Source.SourceHash != first.SourceHash,
            "New retained catalogue evidence did not create a separate frozen source version.");
        Check(next.Source.SnapshotId == preparedSnapshot.SnapshotId && next.Source.SourceHash == preparedSnapshot.InputHash,
            "Historical source preparation failed to reuse an independently captured exact raw-season snapshot.");
        Check(await FingerprintAsync(connectionString, includeSources: false) == beforeOther,
            "A second source version changed cards, publications, profiles or historical result layers.");
        await SqlAsync(connectionString, $"UPDATE nba.games SET game_date='2024-01-04' WHERE game_id={fixture.LastGame}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId};");
        var beforeRead = await FingerprintAsync(connectionString);
        var calls = manifest.Calls; manifest.Missing = true;
        var loaded = await Source(provider, service => service.GetAsync(first.SourceId));
        Check(loaded.SourceId == first.SourceId && loaded.SourceHash == first.SourceHash
            && loaded.Games.Single(game => game.GameId == fixture.LastGame).GameDate == Day(3)
            && loaded.Games.Single(game => game.GameId == fixture.ExcludedGame).IsExcluded
            && loaded.Games.Single(game => game.GameId == fixture.ExcludedGame).RosterPlayerIds.Count == 0,
            "Reading a frozen source replaced its dates, exclusions or roster with corrected canonical values.");
        Check(manifest.Calls == calls && await FingerprintAsync(connectionString) == beforeRead,
            "Frozen source lookup reread the current source catalogue or wrote data.");
        await Throws<KeyNotFoundException>(() => Source(provider, service => service.GetAsync(long.MaxValue)),
            "An unknown source identifier was returned as a usable frozen source.");
        manifest.Missing = false;
        var stale = await Source(provider, service => service.PreviewAsync(new(2024, fixture.ReferencePublicationId)));
        Check(!stale.CanCapture && stale.ErrorCode == "historical_source_catalogue_changed",
            "Stale retained catalogue dates were accepted after a canonical source correction.");
        await Throws<HistoricalSourceNotReadyException>(() => Source(provider, service => service.CaptureAsync(2024)),
            "A stale catalogue committed a raw snapshot or historical source.");
        Check(await FingerprintAsync(connectionString) == beforeRead,
            "A rejected stale catalogue capture left a partial raw snapshot or changed a frozen source.");
    }

    private static async Task VerifySourceFailuresAsync(string connectionString, IServiceProvider provider,
        Manifest manifest, ReadControl control, Fixture fixture)
    {
        var before = await FingerprintAsync(connectionString);
        manifest.Missing = true;
        var preview = await Source(provider, service => service.PreviewAsync(new(2024, fixture.ReferencePublicationId)));
        Check(!preview.CanCapture && preview.Status == "waiting_source" && preview.ErrorCode == "annual_source_catalogue_missing",
            "Missing source evidence was not reported with a safe, actionable source code.");
        await Throws<HistoricalSourceNotReadyException>(() => Source(provider, service => service.CaptureAsync(2024)),
            "Capture accepted a missing completed-season source catalogue.");
        manifest.Missing = false; control.QualityRejected = true;
        await Throws<HistoricalSourceNotReadyException>(() => Source(provider, service => service.CaptureAsync(2024)),
            "Capture accepted unapproved input quality.");
        control.QualityRejected = false;
        Check(await FingerprintAsync(connectionString) == before,
            "A rejected source or quality failure committed partial capture data.");
    }

    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero); }

    private sealed record Fixture(long Known, long Dormant, long Newcomer, long Future,
        long FirstGame, long ExcludedGame, long LastGame, long ReviewId, long SourceSnapshotId,
        long ReferencePublicationId, long DraftPublicationId)
    {
        public long[] Players => [Known, Newcomer, Future];
        public long[] Games => [FirstGame, ExcludedGame, LastGame];
    }

    private sealed class Manifest(Fixture fixture) : ISeasonCardManifestBuilder
    {
        public int Calls;
        public int Revision = 1;
        public bool Missing;
        public Task<SeasonCardManifestReport> BuildAsync(int year, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Calls);
            if (Missing) throw new SeasonCardSourceNotReadyException("annual_source_catalogue_missing", "Synthetic source catalogue is absent.");
            var evidence = JsonSerializer.Serialize(new
            {
                fixture = "three verified game dates",
                sourceRegularGameBindings = new[]
                {
                    new { gameId = fixture.FirstGame, gameDate = "2024-01-01" },
                    new { gameId = fixture.ExcludedGame, gameDate = "2024-01-02" },
                    new { gameId = fixture.LastGame, gameDate = "2024-01-03" }
                }
            });
            var request = new CardInputReadRequest("annual", year, null, fixture.Players, fixture.Games,
                true, "historical-source-fixture-" + Revision, true, fixture.Players,
                "historical-source-universe-v1", evidence, "exclude_pending_reviews_v1");
            return Task.FromResult(new SeasonCardManifestReport(request, 3, 3, new(2024, 4, 15), 1, "{}"));
        }
        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int year, CancellationToken cancellationToken = default) =>
            BuildAsync(year, cancellationToken);
    }

    private sealed class ReadControl
    {
        public bool Hold;
        public bool QualityRejected;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ControlledReader(CardInputReader inner, ReadControl control) : ICardInputReader
    {
        public async Task<CardInputCapture> ReadAsync(CardInputReadRequest request, CancellationToken cancellationToken = default)
        {
            var capture = await inner.ReadAsync(request, cancellationToken);
            if (control.Hold)
            {
                control.Started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return control.QualityRejected ? capture with { QualityStatus = "blocked" } : capture;
        }
    }

    private static async Task<Fixture> SeedAsync(string connectionString)
    {
        long knownId, dormantId, newcomerId, futureId, firstId, excludedId, lastId, reviewId, sourceId;
        await using (var db = Context(connectionString))
        {
            var previous = new Season { StartYear = 2022, EndYear = 2023, Label = "Historical source prior" };
            var target = new Season { StartYear = 2023, EndYear = 2024, Label = "Historical source target" };
            var players = new[] { "Known", "Dormant", "Newcomer", "Future" }.Select((name, index) =>
                new Player { FullName = "Source " + name, BrefPlayerId = "hsource0" + index }).ToArray();
            var home = new Franchise { Name = "Source home" };
            var away = new Franchise { Name = "Source away" };
            var run = new ScrapeRun { Mode = "manual", ParserVersion = "historical-source-verification", Status = "succeeded" };
            db.AddRange(previous, target, home, away, run); db.AddRange(players); await db.SaveChangesAsync();
            var homeTeam = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "HSH", Name = home.Name };
            var awayTeam = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "HSA", Name = away.Name };
            var raw = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion, HttpStatus = 200,
                Url = "https://example.invalid/historical-source", BodySha256 = new('a', 64), RawHtmlPath = "fixture-not-fetched.html" };
            db.AddRange(homeTeam, awayTeam, raw); await db.SaveChangesAsync();
            firstId = await AddGameAsync(db, target, homeTeam, awayTeam, raw, Day(1), [players[0]]);
            excludedId = await AddGameAsync(db, target, homeTeam, awayTeam, raw, Day(2), [players[2]]);
            lastId = await AddGameAsync(db, target, homeTeam, awayTeam, raw, Day(3), [players[0], players[3]]);
            var review = new DataReviewCase { GameId = excludedId, SourceSnapshotId = raw.SnapshotId,
                SourceFingerprint = new('b', 64), SourceJson = "{}", DraftJson = "[]", IssuesJson = "[]",
                KeepsApprovedData = true, Version = 1, Status = "pending", IsCurrent = true,
                Reason = "Historical source exclusion fixture", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.Add(review); await db.SaveChangesAsync();
            knownId = players[0].PlayerId; dormantId = players[1].PlayerId; newcomerId = players[2].PlayerId;
            futureId = players[3].PlayerId; reviewId = review.ReviewId; sourceId = raw.SnapshotId;
        }
        return new(knownId, dormantId, newcomerId, futureId, firstId, excludedId, lastId, reviewId, sourceId, 0, 0);
    }

    private static async Task<Fixture> AddReferenceAsync(string connectionString, IServiceProvider provider, Fixture fixture)
    {
        var referenceSnapshot = await Store(provider, store => store.CaptureAsync(new("annual", 2023, null, [fixture.Known, fixture.Dormant], [],
            true, "historical-source-prior-catalogue", true, [fixture.Known, fixture.Dormant], "historical-source-prior-universe")));
        var knownCard = await Store(provider, store => store.CalculateSeasonAsync(referenceSnapshot.SnapshotId, fixture.Known));
        var dormantCard = await Store(provider, store => store.CalculateSeasonAsync(referenceSnapshot.SnapshotId, fixture.Dormant));
        var reference = await Store(provider, store => store.PublishAsync(new(referenceSnapshot.SnapshotId,
            [new(fixture.Known, AnnualCardId: knownCard.CardId), new(fixture.Dormant, AnnualCardId: dormantCard.CardId)])));
        long draftId;
        await using (var db = Context(connectionString))
        {
            var draft = new NbaBetMotor.Domain.Entities.PlayerCards.CardPublicationRecord { Kind = "annual", SeasonEndYear = 2023,
                ProfileId = knownCard.ProfileId, SnapshotId = referenceSnapshot.SnapshotId,
                ExpectedPlayerIds = [fixture.Known, fixture.Dormant], ManifestHash = new('f', 64) };
            db.Add(draft); await db.SaveChangesAsync(); draftId = draft.PublicationId;
        }
        return fixture with { ReferencePublicationId = reference.PublicationId, DraftPublicationId = draftId };
    }

    private static async Task<long> AddGameAsync(NbaDbContext db, Season season, TeamSeason home,
        TeamSeason away, SourceSnapshot source, DateOnly date, Player[] players)
    {
        var game = new Game { SeasonId = season.SeasonId, GameDate = date, Status = "final",
            GameType = "regular_season", CountsTowardRegularSeason = true };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home" },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away" });
        for (short scope = 0; scope <= 4; scope++)
            db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        foreach (var player in players)
            db.Add(new GamePlayer { GameId = game.GameId, TeamSeasonId = home.TeamSeasonId, PlayerId = player.PlayerId,
                ParticipationStatus = ParticipationStatuses.Played, IsStarter = true });
        await db.SaveChangesAsync();
        foreach (var player in players)
        for (short scope = 1; scope <= 4; scope++)
            db.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = home.TeamSeasonId,
                ScopeNo = scope, SourceSnapshotId = source.SnapshotId, ParticipatedInScope = true,
                SecondsPlayed = 600, Fgm = 2, Fga = 4, Fg3m = 0, Fg3a = 1, Ftm = 1, Fta = 2,
                Orb = 0, Drb = 0, Trb = 0, Ast = 0, Stl = 0, Blk = 0, Tov = 0, Pf = 0, Pts = 5 });
        await db.SaveChangesAsync();
        return game.GameId;
    }

    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<T> Store<T>(IServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task<T> Source<T>(IServiceProvider provider, Func<IHistoricalCardSourceService, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IHistoricalCardSourceService>()); }
    private static async Task<long[]> MlCountsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var tables = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE' ORDER BY table_name", connection);
        var names = new List<string>();
        await using (var reader = await tables.ExecuteReaderAsync()) while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        var counts = new List<long>();
        foreach (var name in names)
        {
            await using var command = new NpgsqlCommand("SELECT count(*) FROM ml.\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"", connection);
            counts.Add((long)(await command.ExecuteScalarAsync())!);
        }
        return counts.ToArray();
    }
    private static async Task<string> FingerprintAsync(string connectionString, bool includeSources = true)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var list = new NpgsqlCommand("""
            SELECT table_schema,table_name FROM information_schema.tables
            WHERE table_type='BASE TABLE' AND table_schema IN ('nba','ml')
            ORDER BY table_schema,table_name
            """, connection);
        var tables = new List<(string Schema, string Table)>();
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var fingerprints = new List<string>();
        foreach (var (schema, table) in tables.Where(row => includeSources
            || row.Schema != "ml" || row.Table is not ("historical_card_sources" or "historical_card_source_games" or "card_input_snapshots" or "card_input_rows")))
        {
            var identifier = '"' + schema.Replace("\"", "\"\"", StringComparison.Ordinal) + "\".\""
                + table.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
            await using var query = new NpgsqlCommand("SELECT count(*)::text || ':' || md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM "
                + identifier + " t) rows", connection);
            fingerprints.Add(schema + '.' + table + ':' + (string)(await query.ExecuteScalarAsync())!);
        }
        return string.Join('|', fingerprints);
    }
    private static async Task SqlAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection); await command.ExecuteNonQueryAsync();
    }
    private static async Task Throws<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { _checks++; return; } throw new InvalidOperationException(message); }
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Interlocked.Increment(ref _checks); }
}
