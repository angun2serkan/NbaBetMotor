using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

internal static class PlayerCardPersistenceVerification
{
    private const string TestPrefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(TestPrefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Player-card persistence verification requires an isolated workflow database.");

        _checks = 0;
        var freshName = TestPrefix + "cards_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {freshName} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = freshName;
        var isolated = settings.ConnectionString;
        try
        {
            await VerifySchemaAsync(isolated);
            var fixture = await SeedAsync(isolated);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = isolated }).Build();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddInfrastructure(configuration);
            await using var provider = services.BuildServiceProvider();

            await VerifyReaderAsync(isolated, fixture);
            await VerifyFrozenPersistenceAsync(isolated, provider, fixture);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {freshName} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Player-card persistence verification passed: {_checks} isolated checks for migration, review-aware capture, frozen replay, semantic deduplication, constraints, runs and atomic publication.");
    }

    private static async Task VerifySchemaAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        Check(!db.Database.HasPendingModelChanges(), "Player-card runtime model differs from the migration snapshot.");
        Check((await db.Database.GetAppliedMigrationsAsync()).Count() == db.Database.GetMigrations().Count(),
            "Fresh player-card migration was not repeatable.");
        var expected = new[]
        {
            "card_calculation_profiles", "card_input_snapshots", "card_input_rows", "player_season_cards",
            "player_season_daily_states", "card_generation_runs", "card_run_items", "card_publications",
            "card_publication_items", "card_publication_heads", "player_profile_curve_points"
        };
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE' ORDER BY table_name", connection);
        var actual = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) actual.Add(reader.GetString(0));
        Check(actual.ToHashSet().SetEquals(expected), "The ML schema did not contain the exact eleven player-card tables.");
        Check(db.Model.GetEntityTypes().Count(entity => entity.GetSchema() == "ml") == 11,
            "The eleven ML tables were not explicitly mapped in EF.");
        await using var foreignKeys = new NpgsqlCommand("""
            SELECT count(*) FROM pg_constraint c
            JOIN pg_class t ON t.oid=c.conrelid JOIN pg_namespace n ON n.oid=t.relnamespace
            WHERE n.nspname='ml' AND c.contype='f' AND c.confdeltype NOT IN ('a','r')
            """, connection);
        Check(Convert.ToInt64(await foreignKeys.ExecuteScalarAsync()) == 0,
            "Player-card history has a cascading or nulling foreign-key delete action.");
        await using var canonicalTargets = new NpgsqlCommand("""
            SELECT DISTINCT target.relname FROM pg_constraint c
            JOIN pg_class origin ON origin.oid=c.conrelid JOIN pg_namespace ns ON ns.oid=origin.relnamespace
            JOIN pg_class target ON target.oid=c.confrelid JOIN pg_namespace tn ON tn.oid=target.relnamespace
            WHERE ns.nspname='ml' AND tn.nspname='nba' AND c.contype='f'
            """, connection);
        var targets = new HashSet<string>();
        await using (var reader = await canonicalTargets.ExecuteReaderAsync())
            while (await reader.ReadAsync()) targets.Add(reader.GetString(0));
        Check(new[] { "players", "games", "seasons", "franchises", "team_seasons" }.All(targets.Contains),
            "Frozen identities were not protected by canonical foreign keys.");
    }

    private static async Task VerifyReaderAsync(string connectionString, Fixture fixture)
    {
        await using var db = Context(connectionString);
        var reader = new CardInputReader(db, TimeProvider.System);
        var request = DailyRequest(fixture, new(2026, 10, 24));
        var capture = await reader.ReadAsync(request);
        Check(db.Database.CurrentTransaction is null, "Standalone card read left an ambient transaction behind.");
        Check(capture.SourceCoverage == "complete" && capture.QualityStatus == "accepted",
            "Explicit catalogue and quality attestations were not reported independently.");
        Check(capture.GameIds.ToHashSet().SetEquals(fixture.CurrentGameIds)
            && capture.Rows.Count(row => row.Game.PlayerId == fixture.FirstPlayerId) == 2,
            "Source completeness was inferred only from a selected player's appearances.");
        var first = capture.Rows.Single(row => row.Game.GameId == fixture.FirstCurrentGameId && row.Game.PlayerId == fixture.FirstPlayerId);
        Check(first.Game.Periods.Single(period => period.ScopeNo == 4).Stats.Fga is null
            && first.Game.Periods.Single(period => period.ScopeNo == 4).Stats.SecondsPlayed == 600,
            "Review-aware capture discarded unrelated fields or backfilled an unknown quarter FGA.");
        using (var provenance = JsonDocument.Parse(first.ProvenanceJson))
            Check(provenance.RootElement.GetProperty("sources").GetArrayLength() > 0
                && provenance.RootElement.GetProperty("warnings").GetArrayLength() == 1
                && provenance.RootElement.GetProperty("coverage").GetArrayLength() > 0,
                "Source, field-warning or coverage provenance was lost.");
        var dnp = capture.Rows.Single(row => row.Game.GameId == fixture.SecondCurrentGameId && row.Game.PlayerId == fixture.FirstPlayerId);
        var unknown = capture.Rows.Single(row => row.Game.GameId == fixture.SecondCurrentGameId && row.Game.PlayerId == fixture.SecondPlayerId);
        Check(dnp.Game.Participation == CardParticipation.DidNotPlay
            && dnp.Game.Periods.All(period => period.Participated == false && period.Stats.SecondsPlayed is null),
            "Capture changed nullable nonappearance source values instead of leaving zero derivation to the projector.");
        Check(unknown.Game.Participation == CardParticipation.Unknown
            && unknown.Game.Periods.All(period => period.Participated is null && period.Stats.SecondsPlayed is null),
            "Unknown participation was converted into a verified zero.");
        var selectedPlayer = await reader.ReadAsync(request with { PlayerIds = [fixture.FirstPlayerId] });
        Check(selectedPlayer.GameIds.Count == 3 && selectedPlayer.Rows.Count == 2,
            "A game without the selected player disappeared from the expected source universe.");
        var unspecified = await reader.ReadAsync(request with { ExpectedGameIds = null, SourceCatalogVersion = null, QualityAccepted = false });
        Check(unspecified.SourceCoverage == "unknown" && unspecified.QualityStatus == "unknown",
            "A successful read manufactured source-completeness or quality acceptance.");
        var mismatched = await reader.ReadAsync(request with { ExpectedGameIds = [fixture.FirstCurrentGameId] });
        Check(mismatched.SourceCoverage == "partial", "A mismatched expected-game set was reported complete.");
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead))
        {
            _ = await reader.ReadAsync(request);
            Check(ReferenceEquals(db.Database.CurrentTransaction, tx), "Reader replaced the caller's repeatable-read transaction.");
            await tx.RollbackAsync();
        }
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            await ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync(request),
                "Reader accepted a read-committed capture with mixed source versions.");
            await tx.RollbackAsync();
        }
    }

    private static async Task VerifyFrozenPersistenceAsync(string connectionString, ServiceProvider provider, Fixture fixture)
    {
        var profiles = await Task.WhenAll(
            WithStoreAsync(provider, store => store.EnsureProfileAsync("annual")),
            WithStoreAsync(provider, store => store.EnsureProfileAsync("annual")));
        Check(profiles[0].ProfileId == profiles[1].ProfileId && IsHash(profiles[0].ProfileHash),
            "Concurrent profile creation did not deduplicate the fixed semantic profile.");
        var annualRequest = new CardInputReadRequest("annual", 2026, null, fixture.PlayerIds,
            [fixture.AnnualGameId], true, "player-card-fixture-catalogue-v1", true,
            ExpectedPlayerIds: fixture.PlayerIds, PlayerUniverseVersion: "player-card-fixture-universe-v1");
        var annualSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(annualRequest));
        var annualAgain = await WithStoreAsync(provider, store => store.CaptureAsync(annualRequest with { PlayerIds = fixture.PlayerIds.Reverse().ToArray() }));
        Check(annualAgain.SnapshotId == annualSnapshot.SnapshotId && annualAgain.InputHash == annualSnapshot.InputHash,
            "Capture time or requested-player order changed the frozen semantic input identity.");
        Check(annualSnapshot.Capture.IsSeasonClosed && IsHash(annualSnapshot.InputHash),
            "Closed annual capture lost its attestation or content hash.");
        var annualFirst = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(annualSnapshot.SnapshotId, fixture.FirstPlayerId));
        var annualSecondRace = await Task.WhenAll(
            WithStoreAsync(provider, store => store.CalculateSeasonAsync(annualSnapshot.SnapshotId, fixture.SecondPlayerId)),
            WithStoreAsync(provider, store => store.CalculateSeasonAsync(annualSnapshot.SnapshotId, fixture.SecondPlayerId)));
        Check(annualSecondRace[0].CardId == annualSecondRace[1].CardId
            && annualSecondRace[0].ResultHash == annualSecondRace[1].ResultHash,
            "Concurrent calculation duplicated the same annual result.");
        var annualSecond = annualSecondRace[0];
        var annualRoundTrip = await WithStoreAsync(provider, store => store.GetSeasonAsync(annualFirst.CardId));
        Check(JsonSerializer.Serialize(annualRoundTrip.Value) == JsonSerializer.Serialize(annualFirst.Value)
            && annualRoundTrip.ResultHash == annualFirst.ResultHash && IsHash(annualRoundTrip.ResultHash),
            "Stored annual JSON did not round-trip the calculator result.");
        var annualPublication = await WithStoreAsync(provider, store => store.PublishAsync(new(annualSnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, AnnualCardId: annualFirst.CardId), new(fixture.SecondPlayerId, AnnualCardId: annualSecond.CardId)])));
        Check(annualPublication.Items.Count == 2 && annualPublication.Kind == "annual",
            "Complete annual publication lost its expected players.");

        var dailyRequest = DailyRequest(fixture, new(2026, 10, 24));
        var dailySnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(dailyRequest));
        var dailyFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(dailySnapshot.SnapshotId, fixture.FirstPlayerId, annualFirst.CardId));
        var dailySecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(dailySnapshot.SnapshotId, fixture.SecondPlayerId, annualSecond.CardId));
        var dailyRoundTrip = await WithStoreAsync(provider, store => store.GetDailyAsync(dailyFirst.StateId));
        Check(JsonSerializer.Serialize(dailyRoundTrip.Value) == JsonSerializer.Serialize(dailyFirst.Value)
            && dailyRoundTrip.AnnualCardId == annualFirst.CardId && IsHash(dailyRoundTrip.AnnualDependencyHash),
            "Stored daily JSON or its annual dependency did not round-trip.");
        Check(dailyRoundTrip.Value.SeasonToDate.Halves[CardScope.H2].Metrics["fga"].Total is null
            && dailyRoundTrip.Value.SeasonToDate.Halves[CardScope.H2].Metrics["secondsPlayed"].Total == 1200m,
            "Frozen replay filled an unknown half field from the full-game source.");
        var noPrior = await WithStoreAsync(provider, store => store.CalculateDailyAsync(dailySnapshot.SnapshotId, fixture.FirstPlayerId));
        Check(noPrior.StateId != dailyFirst.StateId && noPrior.AnnualCardId is null
            && IsHash(noPrior.AnnualDependencyHash)
            && noPrior.Value.ReferenceStatus == "annual_reference_missing",
            "Nullable annual references collapsed different daily semantic identities.");
        var entries = new[] { new CardPublicationEntry(fixture.FirstPlayerId, DailyStateId: dailyFirst.StateId),
            new CardPublicationEntry(fixture.SecondPlayerId, DailyStateId: dailySecond.StateId) };
        var publicationRequest = new CardPublicationRequest(dailySnapshot.SnapshotId, entries,
            ReferencePublicationId: annualPublication.PublicationId);
        var publication = await WithStoreAsync(provider, store => store.PublishAsync(publicationRequest));
        var duplicatePublication = await WithStoreAsync(provider, store => store.PublishAsync(publicationRequest));
        Check(publication.PublicationId == duplicatePublication.PublicationId
            && publication.ManifestHash == duplicatePublication.ManifestHash,
            "Identical publication was not idempotent.");

        await VerifyRunRecordsAsync(provider, fixture, dailySnapshot, dailyFirst, dailySecond, annualPublication);
        await VerifyPublicationGuardsAsync(connectionString, provider, fixture, dailySnapshot,
            publication, publicationRequest, dailyFirst, dailySecond, annualFirst, annualSecond, annualPublication);
        await VerifyPlayerUniverseAsync(connectionString, provider, fixture, annualFirst, annualSecond, annualPublication);
        await VerifyDatabaseGuardsAsync(connectionString, fixture, annualSnapshot, annualFirst, dailyFirst, publication);
        await VerifyFrozenCorrectionAsync(connectionString, provider, fixture, dailyRequest, dailySnapshot,
            dailyFirst, annualFirst);
        await VerifyAnnualReferenceRevisionAsync(provider, fixture, annualRequest, annualPublication,
            annualFirst, annualSecond, dailySnapshot, dailyFirst, dailySecond, publicationRequest);
        await VerifyReviewVisibilityAsync(connectionString, provider, fixture, dailyRequest);
    }

    private static async Task VerifyRunRecordsAsync(ServiceProvider provider, Fixture fixture, StoredCardSnapshot snapshot,
        StoredDailyState first, StoredDailyState second, CardPublicationInfo annualPublication)
    {
        var request = new CardRunRequest("daily", 2027, snapshot.Capture.AsOfDateExclusive, snapshot.SnapshotId,
            fixture.PlayerIds, "player-card-run-fixture", "player-card-logical-fixture",
            ReferencePublicationId: annualPublication.PublicationId);
        var run = await WithStoreAsync(provider, store => store.CreateRunAsync(request));
        var repeated = await WithStoreAsync(provider, store => store.CreateRunAsync(request));
        Check(run.RunId == repeated.RunId && run.ExpectedPlayerIds.ToHashSet().SetEquals(fixture.PlayerIds),
            "Run idempotency or its frozen full player universe was lost.");
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider,
            store => store.CreateRunAsync(request with { LogicalJobKey = "changed-body" })),
            "The same run idempotency key accepted a changed request body.");
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider,
            store => store.CreateRunAsync(request with { IdempotencyKey = "competing-active-request" })),
            "The same logical work was accepted twice while its first run was active.");
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(run.RunId, fixture.FirstPlayerId,
            "succeeded", dailyStateId: first.StateId));
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(run.RunId, fixture.SecondPlayerId,
            "failed", errorCode: "synthetic_failure"));
        var partial = await WithStoreAsync(provider, store => store.CompleteRunAsync(run.RunId));
        Check(partial.Status == "partial" && partial.Items.Count == 2
            && partial.Items.Any(item => item.Status == "failed" && item.ErrorCode == "synthetic_failure"),
            "A partial run was marked as a complete successful publication.");
        var retry = await WithStoreAsync(provider, store => store.CreateRunAsync(request with
        { IdempotencyKey = "player-card-run-retry", ParentRunId = run.RunId }));
        Check(retry.Items.Single(item => item.PlayerId == fixture.FirstPlayerId).DailyStateId == first.StateId
            && retry.Items.Single(item => item.PlayerId == fixture.FirstPlayerId).Status == "succeeded",
            "Retry lost the successful parent item instead of reusing its immutable result.");
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(retry.RunId, fixture.FirstPlayerId,
            "succeeded", dailyStateId: first.StateId));
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(retry.RunId, fixture.SecondPlayerId,
            "succeeded", dailyStateId: second.StateId));
        var complete = await WithStoreAsync(provider, store => store.CompleteRunAsync(retry.RunId));
        Check(complete.Status == "succeeded" && complete.ExpectedPlayerIds.ToHashSet().SetEquals(fixture.PlayerIds),
            "Retry did not retain the complete player universe or reuse previous successful results.");
        Check((await WithStoreAsync(provider, store => store.GetRunAsync(run.RunId))).Status == "partial",
            "Retry overwrote the previous run's recorded outcome.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider,
            store => store.CreateRunAsync(request with { IdempotencyKey = "narrowed-retry", ParentRunId = run.RunId,
                PlayerIds = [fixture.SecondPlayerId] })),
            "A retry shrank the frozen full player universe to only its failed item.");
    }

    private static async Task VerifyPublicationGuardsAsync(string connectionString, ServiceProvider provider, Fixture fixture,
        StoredCardSnapshot snapshot, CardPublicationInfo published, CardPublicationRequest request,
        StoredDailyState first, StoredDailyState second, StoredSeasonCard annualFirst, StoredSeasonCard annualSecond,
        CardPublicationInfo annualPublication)
    {
        var beforeCount = await CountAsync<CardPublicationRecord>(connectionString);
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(request with { Items = [request.Items[0]] })),
            "A one-player item set silently replaced a full two-player publication.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(request with { ReferencePublicationId = null })),
            "A daily state with annual dependencies was published without an annual reference manifest.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(request with { Items = [new(fixture.FirstPlayerId, DailyStateId: second.StateId),
                new(fixture.SecondPlayerId, DailyStateId: first.StateId)] })),
            "Publication accepted another player's immutable daily result.");
        Check(await CountAsync<CardPublicationRecord>(connectionString) == beforeCount,
            "Rejected publication left a partial manifest behind.");
        Check((await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == published.PublicationId,
            "Rejected publication moved the previously valid current head.");
        var subset = await WithStoreAsync(provider, store => store.PublishAsync(request with
        { Items = [request.Items[0]], PublicationScope = "subset" }));
        Check(subset.PublicationScope == "subset"
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == published.PublicationId,
            "Subset publication was promoted to the full daily head.");

        var unknown = await WithStoreAsync(provider, store => store.CaptureAsync(DailyRequest(fixture, new(2026, 10, 24)) with
        { ExpectedGameIds = null, SourceCatalogVersion = null, QualityAccepted = false }));
        var unknownFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(unknown.SnapshotId, fixture.FirstPlayerId));
        var unknownSecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(unknown.SnapshotId, fixture.SecondPlayerId));
        var unknownRun = await WithStoreAsync(provider, store => store.CreateRunAsync(new("daily", 2027,
            unknown.Capture.AsOfDateExclusive, unknown.SnapshotId, fixture.PlayerIds,
            "calculated-but-unready", "calculated-but-unready")));
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(unknownRun.RunId,
            fixture.FirstPlayerId, "succeeded", dailyStateId: unknownFirst.StateId));
        await UseStoreAsync(provider, store => store.SaveRunItemAsync(unknownRun.RunId,
            fixture.SecondPlayerId, "succeeded", dailyStateId: unknownSecond.StateId));
        var calculatedButUnready = await WithStoreAsync(provider, store => store.CompleteRunAsync(unknownRun.RunId));
        Check(calculatedButUnready.Status == "succeeded" && calculatedButUnready.ReadinessStatus == "waiting_source",
            "Technical run success was incorrectly treated as complete source evidence.");
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider, store => store.PublishAsync(new(unknown.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: unknownFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: unknownSecond.StateId)]))),
            "A technically calculated result bypassed unknown source/quality readiness.");

        var newerSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(DailyRequest(fixture, new(2026, 10, 25))));
        var newerFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(newerSnapshot.SnapshotId, fixture.FirstPlayerId, annualFirst.CardId));
        var newerSecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(newerSnapshot.SnapshotId, fixture.SecondPlayerId, annualSecond.CardId));
        var newer = await WithStoreAsync(provider, store => store.PublishAsync(new(newerSnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: newerFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: newerSecond.StateId)],
            ReferencePublicationId: annualPublication.PublicationId)));
        Check((await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == newer.PublicationId,
            "A newer complete daily manifest did not advance the current head.");

        var olderRequest = DailyRequest(fixture, new(2026, 10, 23)) with
        { ExpectedGameIds = [fixture.FirstCurrentGameId, fixture.SecondCurrentGameId] };
        var olderSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(olderRequest));
        var olderFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(olderSnapshot.SnapshotId, fixture.FirstPlayerId, annualFirst.CardId));
        var olderSecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(olderSnapshot.SnapshotId, fixture.SecondPlayerId, annualSecond.CardId));
        var older = await WithStoreAsync(provider, store => store.PublishAsync(new(olderSnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: olderFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: olderSecond.StateId)],
            ReferencePublicationId: annualPublication.PublicationId)));
        Check((await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, new(2026, 10, 23))))?.PublicationId == older.PublicationId
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == newer.PublicationId,
            "Historical backfill regressed the global current head or failed its own exact-cutoff publication.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider, store => store.PublishAsync(new(snapshot.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: newerFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: newerSecond.StateId)],
            ReferencePublicationId: annualPublication.PublicationId))),
            "Publication accepted results belonging to another input snapshot/cutoff.");
    }

    private static async Task VerifyPlayerUniverseAsync(string connectionString, ServiceProvider provider, Fixture fixture,
        StoredSeasonCard annualFirst, StoredSeasonCard annualSecond, CardPublicationInfo annualPublication)
    {
        var before = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true));
        var selectedSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(DailyRequest(fixture, new(2026, 10, 24)) with
        { PlayerIds = [fixture.FirstPlayerId] }));
        Check(selectedSnapshot.Capture.PlayerIds.Count == 1
            && selectedSnapshot.Capture.ExpectedPlayerIds!.ToHashSet().SetEquals(fixture.PlayerIds)
            && selectedSnapshot.Capture.PlayerUniverseVersion == "player-card-fixture-universe-v1",
            "Capture lost the distinction between selected players and the separately attested full player universe.");
        var selectedState = await WithStoreAsync(provider, store => store.CalculateDailyAsync(selectedSnapshot.SnapshotId,
            fixture.FirstPlayerId, annualFirst.CardId));
        var selectedRequest = new CardPublicationRequest(selectedSnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: selectedState.StateId)], ReferencePublicationId: annualPublication.PublicationId);
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider, store => store.PublishAsync(selectedRequest)),
            "A one-player capture was promoted to a full publication despite a two-player expected universe.");
        var subsetHead = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, new(2026, 10, 24), publicationScope: "subset"));
        var subset = await WithStoreAsync(provider, store => store.PublishAsync(selectedRequest with
        { PublicationScope = "subset", ExpectedHeadPublicationId = subsetHead?.PublicationId }));
        Check(subset.PublicationScope == "subset"
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == before!.PublicationId,
            "Explicit player subset capture could not publish separately or changed the global full head.");
        await RejectSqlAsync(connectionString, $"""
            DO $verify$
            DECLARE manifest_id bigint;
            BEGIN
                INSERT INTO ml.card_publications(kind,season_end_year,as_of_date_exclusive,profile_id,snapshot_id,
                    reference_publication_id,publication_scope,expected_player_ids,manifest_hash,status)
                SELECT kind,season_end_year,as_of_date_exclusive,profile_id,snapshot_id,
                    reference_publication_id,'full',expected_player_ids,repeat('d',64),'draft'
                FROM ml.card_publications WHERE publication_id={subset.PublicationId}
                RETURNING publication_id INTO manifest_id;
                INSERT INTO ml.card_publication_items(publication_id,player_id,annual_card_id,daily_state_id)
                SELECT manifest_id,player_id,annual_card_id,daily_state_id FROM ml.card_publication_items
                WHERE publication_id={subset.PublicationId};
                UPDATE ml.card_publications SET status='published',published_at=now() WHERE publication_id=manifest_id;
            END $verify$;
            """, GuardStates);

        var unproven = await WithStoreAsync(provider, store => store.CaptureAsync(DailyRequest(fixture, new(2026, 10, 24)) with
        { ExpectedPlayerIds = null, PlayerUniverseVersion = null }));
        var unprovenFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(unproven.SnapshotId,
            fixture.FirstPlayerId, annualFirst.CardId));
        var unprovenSecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(unproven.SnapshotId,
            fixture.SecondPlayerId, annualSecond.CardId));
        var unprovenRequest = new CardPublicationRequest(unproven.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: unprovenFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: unprovenSecond.StateId)],
            ReferencePublicationId: annualPublication.PublicationId);
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider, store => store.PublishAsync(unprovenRequest)),
            "A source-complete capture without player-universe evidence was published as full.");
        var latestSubset = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, new(2026, 10, 24), publicationScope: "subset"));
        _ = await WithStoreAsync(provider, store => store.PublishAsync(unprovenRequest with
        { PublicationScope = "subset", ExpectedHeadPublicationId = latestSubset?.PublicationId }));
        Check((await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == before!.PublicationId,
            "Subset publication without global player-universe proof advanced the global full current head.");
    }

    private static async Task VerifyFrozenCorrectionAsync(string connectionString, ServiceProvider provider, Fixture fixture,
        CardInputReadRequest request, StoredCardSnapshot snapshot, StoredDailyState before, StoredSeasonCard annual)
    {
        var frozenJson = JsonSerializer.Serialize(snapshot.Capture.Rows);
        await using (var db = Context(connectionString))
        {
            await db.PlayerBoxScores.IgnoreQueryFilters().Where(row => row.GameId == fixture.FirstCurrentGameId
                && row.PlayerId == fixture.FirstPlayerId && row.ScopeNo == 2).ExecuteUpdateAsync(set => set
                    .SetProperty(row => row.Ftm, row => row.Ftm + 1)
                    .SetProperty(row => row.Fta, row => row.Fta + 1)
                    .SetProperty(row => row.Pts, row => row.Pts + 1));
        }
        var reloaded = await WithStoreAsync(provider, store => store.LoadSnapshotAsync(snapshot.SnapshotId));
        var replay = await WithStoreAsync(provider, store => store.CalculateDailyAsync(snapshot.SnapshotId, fixture.FirstPlayerId, annual.CardId));
        Check(JsonSerializer.Serialize(reloaded.Capture.Rows) == frozenJson
            && replay.StateId == before.StateId && replay.ResultHash == before.ResultHash,
            "Canonical correction rewrote frozen evidence or the earlier calculator result.");
        var corrected = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        var changed = await WithStoreAsync(provider, store => store.CalculateDailyAsync(corrected.SnapshotId, fixture.FirstPlayerId, annual.CardId));
        Check(corrected.SnapshotId != snapshot.SnapshotId && corrected.InputHash != snapshot.InputHash
            && changed.StateId != before.StateId && changed.ResultHash != before.ResultHash,
            "Changed canonical counts silently reused the old immutable snapshot/result.");
        Check((await WithStoreAsync(provider, store => store.GetDailyAsync(before.StateId))).ResultHash == before.ResultHash,
            "Reading a new source version changed an old card's stored semantic hash.");
    }

    private static async Task VerifyAnnualReferenceRevisionAsync(ServiceProvider provider, Fixture fixture,
        CardInputReadRequest annualRequest, CardPublicationInfo annualPublication,
        StoredSeasonCard annualFirst, StoredSeasonCard annualSecond, StoredCardSnapshot dailySnapshot,
        StoredDailyState dailyFirst, StoredDailyState dailySecond, CardPublicationRequest originalDailyRequest)
    {
        var revisedSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(annualRequest with
        { SourceCatalogVersion = "player-card-fixture-catalogue-v2" }));
        var revisedFirst = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(revisedSnapshot.SnapshotId, fixture.FirstPlayerId));
        var revisedSecond = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(revisedSnapshot.SnapshotId, fixture.SecondPlayerId));
        Check(revisedFirst.CardId != annualFirst.CardId && revisedSecond.CardId != annualSecond.CardId
            && revisedFirst.ResultHash == annualFirst.ResultHash && revisedSecond.ResultHash == annualSecond.ResultHash,
            "A provenance-only revision failed to retain equal numbers as a distinct annual source version.");
        var revisedAnnualRequest = new CardPublicationRequest(revisedSnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, AnnualCardId: revisedFirst.CardId), new(fixture.SecondPlayerId, AnnualCardId: revisedSecond.CardId)]);
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(revisedAnnualRequest)),
            "A new annual manifest replaced its exact head without compare-and-set confirmation.");
        var revisedAnnual = await WithStoreAsync(provider, store => store.PublishAsync(revisedAnnualRequest with
        { ExpectedHeadPublicationId = annualPublication.PublicationId }));
        var nextFirst = await WithStoreAsync(provider, store => store.CalculateDailyAsync(dailySnapshot.SnapshotId, fixture.FirstPlayerId, revisedFirst.CardId));
        var nextSecond = await WithStoreAsync(provider, store => store.CalculateDailyAsync(dailySnapshot.SnapshotId, fixture.SecondPlayerId, revisedSecond.CardId));
        Check(nextFirst.StateId != dailyFirst.StateId && nextFirst.AnnualDependencyHash != dailyFirst.AnnualDependencyHash
            && nextFirst.ResultHash == dailyFirst.ResultHash && nextFirst.AnnualCardId == revisedFirst.CardId
            && nextSecond.AnnualCardId == revisedSecond.CardId,
            "Daily semantic reuse discarded an exact revised annual-card reference with equal numerical values.");
        var revisedDailyRequest = new CardPublicationRequest(dailySnapshot.SnapshotId,
            [new(fixture.FirstPlayerId, DailyStateId: nextFirst.StateId), new(fixture.SecondPlayerId, DailyStateId: nextSecond.StateId)],
            ReferencePublicationId: revisedAnnual.PublicationId);
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(revisedDailyRequest with { ReferencePublicationId = annualPublication.PublicationId })),
            "Daily publication accepted numerically equal cards from another annual reference manifest.");
        var previousExact = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, dailySnapshot.Capture.AsOfDateExclusive));
        var previousCurrent = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true));
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider,
            store => store.PublishAsync(revisedDailyRequest)),
            "A revised daily manifest replaced its exact cutoff head without compare-and-set confirmation.");
        var revisedRequest = revisedDailyRequest with { ExpectedHeadPublicationId = previousExact!.PublicationId };
        var published = await Task.WhenAll(
            WithStoreAsync(provider, store => store.PublishAsync(revisedRequest)),
            WithStoreAsync(provider, store => store.PublishAsync(revisedRequest)));
        Check(published[0].PublicationId == published[1].PublicationId
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, dailySnapshot.Capture.AsOfDateExclusive)))?.PublicationId == published[0].PublicationId
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == previousCurrent!.PublicationId,
            "Concurrent identical publication duplicated a manifest, missed its exact head or regressed a newer current head.");
        _ = await WithStoreAsync(provider, store => store.PublishAsync(originalDailyRequest));
        Check((await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, dailySnapshot.Capture.AsOfDateExclusive)))?.PublicationId == published[0].PublicationId,
            "An idempotent retry of an old manifest undid the exact-head correction.");
    }

    private static async Task VerifyReviewVisibilityAsync(string connectionString, ServiceProvider provider, Fixture fixture,
        CardInputReadRequest request)
    {
        long reviewId;
        await using (var db = Context(connectionString))
        {
            var review = new DataReviewCase { GameId = fixture.FirstCurrentGameId, SourceSnapshotId = fixture.CurrentSourceSnapshotId,
                SourceFingerprint = new string('b', 64), SourceJson = "{}", DraftJson = "[]", Status = "pending", IsCurrent = true };
            db.Add(review); await db.SaveChangesAsync(); reviewId = review.ReviewId;
        }
        var blocked = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        var hidden = blocked.Capture.Rows.Single(row => row.Game.GameId == fixture.FirstCurrentGameId
            && row.Game.PlayerId == fixture.FirstPlayerId);
        Check(blocked.Capture.QualityStatus == "blocked"
            && hidden.Game.Periods.All(period => !period.HasCompleteCoverage && period.Stats.Pts is null),
            "An open unprotected review leaked raw basic facts into frozen model input.");
        using (var provenance = JsonDocument.Parse(hidden.ProvenanceJson))
        {
            Check(provenance.RootElement.GetProperty("reviews").GetArrayLength() > 0
                && provenance.RootElement.GetProperty("coverage").EnumerateArray().Any(row => row.GetProperty("State").GetString() == "available")
                && provenance.RootElement.GetProperty("periods").EnumerateArray().All(row => row.GetProperty("effectivePlayerCoverage").GetString() == "unavailable"),
                "Raw coverage and review-aware effective coverage were not preserved separately.");
        }
        await using (var db = Context(connectionString))
        {
            db.Add(new DataReviewCase { GameId = fixture.FirstCurrentGameId, SourceSnapshotId = fixture.CurrentSourceSnapshotId,
                SourceFingerprint = new string('b', 64), SourceJson = "{}", DraftJson = "[]", Status = "approved", IsCurrent = false,
                ApprovedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.DataReviewCases.Where(review => review.ReviewId == reviewId).ExecuteUpdateAsync(set => set
                .SetProperty(review => review.Status, "draft").SetProperty(review => review.KeepsApprovedData, true));
        }
        var protectedCapture = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(protectedCapture.Capture.QualityStatus == "accepted"
            && protectedCapture.Capture.Rows.Single(row => row.Game.GameId == fixture.FirstCurrentGameId
                && row.Game.PlayerId == fixture.FirstPlayerId).Game.Periods.All(period => period.HasCompleteCoverage),
            "Protected approved-data visibility was replaced by a blanket all-review exclusion.");
    }

    private static async Task VerifyDatabaseGuardsAsync(string connectionString, Fixture fixture,
        StoredCardSnapshot snapshot, StoredSeasonCard annual, StoredDailyState daily, CardPublicationInfo publication)
    {
        await RejectSqlAsync(connectionString, "INSERT INTO ml.card_calculation_profiles(kind,version,calculator_version,numeric_contract_version,parameters_json,profile_hash) VALUES('annual','bad-hash-fixture','fixture','fixture','{}','BAD')", ["23514"]);
        await RejectSqlAsync(connectionString, "INSERT INTO ml.card_calculation_profiles(kind,version,calculator_version,numeric_contract_version,parameters_json,profile_hash) VALUES('unsupported','bad-kind-fixture','fixture','fixture','{}','aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa')", ["23514"]);
        await RejectSqlAsync(connectionString, $"UPDATE ml.card_calculation_profiles SET parameters_json='{{}}'::jsonb WHERE profile_id={annual.ProfileId}", GuardStates);
        await RejectSqlAsync(connectionString, $"UPDATE ml.card_input_snapshots SET evidence_json='{{\"changed\":true}}'::jsonb WHERE snapshot_id={snapshot.SnapshotId}", GuardStates);
        await RejectSqlAsync(connectionString, $"UPDATE ml.card_input_rows SET input_json='{{}}'::jsonb WHERE snapshot_id={snapshot.SnapshotId}", GuardStates);
        await RejectSqlAsync(connectionString, $"DELETE FROM ml.card_input_rows WHERE snapshot_id={snapshot.SnapshotId}", GuardStates);
        await RejectSqlAsync(connectionString, $"UPDATE ml.player_season_cards SET payload_json='{{}}'::jsonb WHERE card_id={annual.CardId}", GuardStates);
        await RejectSqlAsync(connectionString, $"UPDATE ml.player_season_daily_states SET payload_json='{{}}'::jsonb WHERE state_id={daily.StateId}", GuardStates);
        await RejectSqlAsync(connectionString, $"UPDATE ml.card_publications SET status='draft' WHERE publication_id={publication.PublicationId}", GuardStates);
        await RejectSqlAsync(connectionString, $"DELETE FROM ml.card_publication_items WHERE publication_id={publication.PublicationId}", GuardStates);
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.card_input_rows(snapshot_id,player_id,game_id,game_date,franchise_id,team_season_id,row_hash,input_json,provenance_json)
            SELECT snapshot_id,player_id,game_id,game_date,franchise_id,team_season_id,row_hash,input_json,provenance_json
            FROM ml.card_input_rows WHERE snapshot_id={snapshot.SnapshotId} LIMIT 1
            """, GuardStates);
        await RejectSqlAsync(connectionString, $"""
            INSERT INTO ml.player_season_daily_states(player_id,season_end_year,as_of_date_exclusive,snapshot_id,profile_id,annual_card_id,annual_dependency_hash,input_hash,payload_json,result_hash,calculated_at)
            SELECT player_id,season_end_year,as_of_date_exclusive,snapshot_id,profile_id,annual_card_id,
                repeat('0',64),input_hash,payload_json,result_hash,calculated_at
            FROM ml.player_season_daily_states WHERE state_id={daily.StateId}
            """, GuardStates);
        await RejectSqlAsync(connectionString, $"""
            UPDATE ml.card_publication_heads h SET publication_id=p.publication_id,
                as_of_date_exclusive=p.as_of_date_exclusive,revision=h.revision+1
            FROM ml.card_publications p WHERE h.is_current AND p.publication_id={publication.PublicationId}
                AND h.kind='daily' AND h.season_end_year=2027 AND h.publication_scope='full'
            """, GuardStates);
        await RejectSqlAsync(connectionString, $"""
            DO $verify$
            DECLARE manifest_id bigint;
            BEGIN
                INSERT INTO ml.card_publications(kind,season_end_year,as_of_date_exclusive,profile_id,snapshot_id,
                    reference_publication_id,publication_scope,expected_player_ids,manifest_hash,status)
                SELECT kind,season_end_year,as_of_date_exclusive,profile_id,snapshot_id,
                    reference_publication_id,publication_scope,expected_player_ids,repeat('c',64),'draft'
                FROM ml.card_publications WHERE publication_id={publication.PublicationId}
                RETURNING publication_id INTO manifest_id;
                UPDATE ml.card_publications SET status='published',published_at=now() WHERE publication_id=manifest_id;
            END $verify$;
            """, GuardStates);
        await RejectSqlAsync(connectionString, $"DELETE FROM nba.players WHERE player_id={fixture.FirstPlayerId}", ["23503"]);
        await using var db = Context(connectionString);
        var annualCurve = new PlayerProfileCurvePointRecord { PlayerId = fixture.FirstPlayerId, Kind = "annual",
            SeasonEndYear = 2026, SourceDate = new(2026, 1, 1), AnnualCardId = annual.CardId, Scope = "H1",
            MetricKey = "minutesPlayed", ValueKind = "perGame", Value = 20.123456789012345678m,
            SupportJson = "{\"validGames\":1,\"missingGames\":0}", SemanticKey = "annual-curve-fixture" };
        var dailyCurve = new PlayerProfileCurvePointRecord { PlayerId = fixture.FirstPlayerId, Kind = "daily",
            SeasonEndYear = 2027, SourceDate = new(2026, 10, 23), DailyStateId = daily.StateId, Scope = "H2",
            MetricKey = "fga", WindowSize = 5, ValueKind = "perGame", Value = null,
            SupportJson = "{\"validGames\":0,\"missingGames\":1}", SemanticKey = "daily-curve-fixture" };
        db.AddRange(annualCurve, dailyCurve);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var stored = await db.PlayerProfileCurvePoints.SingleAsync(point => point.CurvePointId == annualCurve.CurvePointId);
        Check(stored.Value == 20.123456789012345678m && stored.AnnualCardId == annual.CardId
            && (await db.PlayerProfileCurvePoints.SingleAsync(point => point.CurvePointId == dailyCurve.CurvePointId)).Value is null,
            "Curve foundations lost decimal precision, nullable values or ownership during persistence.");
        await RejectSqlAsync(connectionString, $"UPDATE ml.player_profile_curve_points SET value=0 WHERE curve_point_id={annualCurve.CurvePointId}", GuardStates);
    }

    private static readonly string[] GuardStates = ["P0001", "23514", "55000"];

    private static async Task RejectSqlAsync(string connectionString, string sql, IReadOnlyList<string> acceptedStates)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var rejected = false;
        try { await using var command = new NpgsqlCommand(sql, connection, tx); await command.ExecuteNonQueryAsync(); }
        catch (PostgresException exception) when (acceptedStates.Contains(exception.SqlState)) { rejected = true; }
        finally { await tx.RollbackAsync(); }
        Check(rejected, "PostgreSQL did not reject a protected card-history mutation or invalid foreign-key delete.");
    }

    private static CardInputReadRequest DailyRequest(Fixture fixture, DateOnly cutoff) =>
        new("daily", 2027, cutoff, fixture.PlayerIds, fixture.CurrentGameIds,
            SourceCatalogVersion: "player-card-fixture-catalogue-v1", QualityAccepted: true,
            ExpectedPlayerIds: fixture.PlayerIds, PlayerUniverseVersion: "player-card-fixture-universe-v1");

    private static async Task<Fixture> SeedAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        var annual = new Season { StartYear = 2025, EndYear = 2026, Label = "Card annual fixture" };
        var current = new Season { StartYear = 2026, EndYear = 2027, Label = "Card current fixture" };
        var home = new Franchise { Name = "Card home fixture" };
        var away = new Franchise { Name = "Card away fixture" };
        var first = new Player { BrefPlayerId = "cardfixture01", FullName = "Card first fixture" };
        var second = new Player { BrefPlayerId = "cardfixture02", FullName = "Card second fixture" };
        var run = new ScrapeRun { Mode = "manual", ParserVersion = "card-persistence-fixture", Status = "succeeded" };
        db.AddRange(annual, current, home, away, first, second, run);
        await db.SaveChangesAsync();
        var annualHome = new TeamSeason { SeasonId = annual.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "CPH", Name = home.Name };
        var annualAway = new TeamSeason { SeasonId = annual.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "CPA", Name = away.Name };
        var currentHome = new TeamSeason { SeasonId = current.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "CPH", Name = home.Name };
        var currentAway = new TeamSeason { SeasonId = current.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "CPA", Name = away.Name };
        var source = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion, HttpStatus = 200,
            Url = "https://www.basketball-reference.com/card-persistence-fixture", BodySha256 = new string('a', 64), RawHtmlPath = "card-fixture.html" };
        db.AddRange(annualHome, annualAway, currentHome, currentAway, source);
        await db.SaveChangesAsync();
        var annualGame = await AddGameAsync(db, annual, annualHome, annualAway, source, new(2026, 1, 1), first.PlayerId, second.PlayerId);
        var firstGame = await AddGameAsync(db, current, currentHome, currentAway, source, new(2026, 10, 21), first.PlayerId, second.PlayerId,
            missingFourthFga: true);
        var secondGame = await AddGameAsync(db, current, currentHome, currentAway, source, new(2026, 10, 22), first.PlayerId, second.PlayerId,
            firstStatus: ParticipationStatuses.Dnp, secondStatus: ParticipationStatuses.Unknown);
        var thirdGame = await AddGameAsync(db, current, currentHome, currentAway, source, new(2026, 10, 23), null, second.PlayerId);
        return new(first.PlayerId, second.PlayerId, annualGame.GameId, firstGame.GameId,
            secondGame.GameId, thirdGame.GameId, source.SnapshotId);
    }

    private static async Task<Game> AddGameAsync(NbaDbContext db, Season season, TeamSeason home, TeamSeason away,
        SourceSnapshot source, DateOnly date, long? firstPlayerId, long secondPlayerId,
        string firstStatus = ParticipationStatuses.Played, string secondStatus = ParticipationStatuses.Played,
        bool missingFourthFga = false)
    {
        var game = new Game { SeasonId = season.SeasonId, GameDate = date, Status = "final", GameType = "regular_season",
            CountsTowardRegularSeason = true, OvertimeCount = 0, SourceUrl = "https://www.basketball-reference.com/card-game-" + date.ToString("yyyyMMdd") };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home", ReportedScore = 20, ScheduleSnapshotId = source.SnapshotId },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away", ReportedScore = 24, ScheduleSnapshotId = source.SnapshotId });
        for (short scope = 0; scope <= 4; scope++)
            db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        if (firstPlayerId.HasValue) db.Add(new GamePlayer { GameId = game.GameId, TeamSeasonId = home.TeamSeasonId,
            PlayerId = firstPlayerId.Value, ParticipationStatus = firstStatus, IsStarter = firstStatus == "played" ? true : null });
        db.Add(new GamePlayer { GameId = game.GameId, TeamSeasonId = away.TeamSeasonId,
            PlayerId = secondPlayerId, ParticipationStatus = secondStatus, IsStarter = secondStatus == "played" ? true : null });
        await db.SaveChangesAsync();
        foreach (var (team, homeSide) in new[] { (home, true), (away, false) })
        for (short scope = 0; scope <= 4; scope++)
        {
            var factor = scope == 0 ? 4 : 1;
            db.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = scope,
                SourceSnapshotId = source.SnapshotId, SecondsPlayed = 3600 * factor,
                Fgm = 2 * factor, Fga = 4 * factor, Fg3m = 0, Fg3a = factor, Ftm = (homeSide ? 1 : 2) * factor,
                Fta = 2 * factor, Orb = 0, Drb = 0, Trb = 0, Ast = 0, Stl = 0, Blk = 0, Tov = 0, Pf = 0,
                Pts = (homeSide ? 5 : 6) * factor });
            foreach (var dataset in new[] { BoxScoreDatasets.PlayerBasic, BoxScoreDatasets.TeamBasic })
                db.Add(new BoxScoreCoverage { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = scope,
                    Dataset = dataset, State = BoxScoreCoverageStates.Available, SourceSnapshotId = source.SnapshotId });
            if (scope > 0) db.Add(new LineScore { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId,
                ScopeNo = scope, Pts = (homeSide ? 5 : 6), SourceSnapshotId = source.SnapshotId });
        }
        if (firstPlayerId.HasValue) AddPlayer(firstPlayerId.Value, home.TeamSeasonId, firstStatus, true);
        AddPlayer(secondPlayerId, away.TeamSeasonId, secondStatus, false);
        if (missingFourthFga && firstPlayerId.HasValue)
            db.Add(new BoxScoreWarning { GameId = game.GameId, TeamSeasonId = home.TeamSeasonId, PlayerId = firstPlayerId,
                ScopeNo = 4, Dataset = BoxScoreDatasets.PlayerBasic, Statistic = "fga", SourceStatistic = "fga",
                RawValue = "invalid-fixture", Reason = "Card fixture rejected source field", SourceSnapshotId = source.SnapshotId });
        await db.SaveChangesAsync();
        return game;

        void AddPlayer(long playerId, long teamId, string status, bool homeSide)
        {
            for (short scope = 0; scope <= 4; scope++)
            {
                if (scope == 0 && status != ParticipationStatuses.Played) continue;
                var played = status == ParticipationStatuses.Played;
                var factor = scope == 0 ? 4 : 1;
                db.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = playerId, TeamSeasonId = teamId,
                    ScopeNo = scope, SourceSnapshotId = source.SnapshotId,
                    ParticipatedInScope = played ? true : status == ParticipationStatuses.Unknown ? null : false,
                    SecondsPlayed = played ? 600 * factor : null, Fgm = played ? 2 * factor : null,
                    Fga = played && !(homeSide && missingFourthFga && scope == 4) ? 4 * factor : null,
                    Fg3m = played ? 0 : null, Fg3a = played ? factor : null,
                    Ftm = played ? (homeSide ? 1 : 2) * factor : null, Fta = played ? 2 * factor : null,
                    Orb = played ? 0 : null, Drb = played ? 0 : null, Trb = played ? 0 : null, Ast = played ? 0 : null,
                    Stl = played ? 0 : null, Blk = played ? 0 : null, Tov = played ? 0 : null, Pf = played ? 0 : null,
                    Pts = played ? (homeSide ? 5 : 6) * factor : null });
            }
        }
    }

    private sealed record Fixture(long FirstPlayerId, long SecondPlayerId, long AnnualGameId,
        long FirstCurrentGameId, long SecondCurrentGameId, long ThirdCurrentGameId, long CurrentSourceSnapshotId)
    {
        public IReadOnlyList<long> PlayerIds => new[] { FirstPlayerId, SecondPlayerId };
        public IReadOnlyList<long> CurrentGameIds => new[] { FirstCurrentGameId, SecondCurrentGameId, ThirdCurrentGameId };
    }

    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        return new(options.Options);
    }

    private static async Task<T> WithStoreAsync<T>(ServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    {
        await using var scope = provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>());
    }

    private static async Task UseStoreAsync(ServiceProvider provider, Func<ICardPersistenceStore, Task> action)
    {
        await using var scope = provider.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>());
    }

    private static async Task<int> CountAsync<TEntity>(string connectionString) where TEntity : class
    {
        await using var db = Context(connectionString);
        return await db.Set<TEntity>().CountAsync();
    }

    private static bool IsHash(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static async Task ThrowsAsync<TException>(Func<Task> action, string message) where TException : Exception
    {
        var rejected = false;
        try { await action(); }
        catch (TException) { rejected = true; }
        Check(rejected, message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
