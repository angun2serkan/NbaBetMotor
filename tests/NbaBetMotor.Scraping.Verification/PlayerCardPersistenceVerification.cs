using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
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
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Infrastructure.Scraping;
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
            await VerifyAnnualGenerationAsync(isolated, provider, fixture);
            await VerifyReviewExclusionAsync(isolated, provider, fixture);
            await VerifyDailyReviewExclusionAsync(isolated, provider, fixture);
            await VerifyDailyManifestAsync(isolated, provider, fixture);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {freshName} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Player-card persistence verification passed: {_checks} isolated checks for migration, review-aware capture, frozen replay, semantic deduplication, constraints, runs and atomic publication.");
    }

    private static async Task VerifyAnnualGenerationAsync(string connectionString, ServiceProvider provider, Fixture fixture)
    {
        long noHistoryId;
        await using (var db = Context(connectionString))
        {
            var player = new Player { BrefPlayerId = "cardnohistory01", FullName = "Annual no-history fixture" };
            db.Add(player); await db.SaveChangesAsync(); noHistoryId = player.PlayerId;
        }
        var players = fixture.PlayerIds.Append(noHistoryId).ToArray();
        var request = new CardInputReadRequest("annual", 2026, null, players, [fixture.AnnualGameId],
            true, "annual-generation-fixture-catalogue-v1", true, players, "annual-generation-fixture-universe-v1",
            "{\"closure\":\"independent fixture catalogue verified\",\"qualityPolicy\":\"nullable-v1\"}");
        var snapshot = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        using (var evidence = JsonDocument.Parse(snapshot.Capture.EvidenceJson))
            Check(evidence.RootElement.GetProperty("callerAttestationEvidence").GetProperty("qualityPolicy").GetString() == "nullable-v1",
                "Manual annual evidence was lost or encoded as an opaque JSON string.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider, store => store.CaptureAsync(request with
            { PlayerIds = [fixture.FirstPlayerId], ExpectedPlayerIds = [fixture.FirstPlayerId] })),
            "An annual preflight with a stale, narrowed roster universe was silently accepted.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider, store => store.CaptureAsync(request with
            { AttestationEvidenceJson = "[]" })), "Non-object attestation evidence was accepted.");

        await using (var scope = provider.CreateAsyncScope())
        {
            var lease = scope.ServiceProvider.GetRequiredService<ISeasonCardGenerationLease>();
            await using (var owner = await lease.TryAcquireAsync(2026))
            {
                Check(owner is not null && await lease.TryAcquireAsync(2026) is null,
                    "Two annual producers acquired the same PostgreSQL season lease.");
                await using var differentSeason = await lease.TryAcquireAsync(2025);
                Check(differentSeason is not null, "Different seasons unnecessarily shared one producer lease.");
            }
            await using var reacquired = await lease.TryAcquireAsync(2026);
            Check(reacquired is not null, "Disposing an annual producer failed to release its session lease.");
        }

        var previous = await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026));
        var generation = new SeasonCardGenerationRequest(snapshot.SnapshotId, "annual-generator-first", Publish: true,
            ExpectedHeadPublicationId: previous!.PublicationId);
        var result = await Generate(generation);
        Check(result.Run.Status == "succeeded" && result.CalculatedPlayers == 3 && result.Quality.NoHistoryPlayers == 1
            && result.PublicationStatus == "published", "Real annual batch did not publish its complete universe, including no-history support.");
        var replay = await Generate(generation);
        Check(replay.Run.RunId == result.Run.RunId && replay.CalculatedPlayers == 0 && replay.ReusedPlayers == 3
            && replay.PublicationId == result.PublicationId, "Annual batch replay created duplicate work or lost its published manifest.");
        var manifestPath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(request));
            var captureCount = await CountAsync<CardInputSnapshotRecord>(connectionString);
            using var inspection = await CliAsync("inspect", "--manifest", manifestPath);
            Check(inspection.RootElement.GetProperty("capture").GetProperty("publicationReady").GetBoolean()
                && await CountAsync<CardInputSnapshotRecord>(connectionString) == captureCount,
                "CLI inspection wrote data or misreported a complete annual fixture.");
            using var captured = await CliAsync("capture", "--manifest", manifestPath);
            Check(captured.RootElement.GetProperty("snapshotId").GetInt64() == snapshot.SnapshotId,
                "CLI capture did not share the same frozen semantic snapshot identity.");
            using var generated = await CliAsync("generate", "--snapshot", snapshot.SnapshotId.ToString(),
                "--key", "annual-generator-first", "--publish");
            Check(generated.RootElement.GetProperty("run").GetProperty("runId").GetInt64() == result.Run.RunId
                && generated.RootElement.GetProperty("publication").GetProperty("publicationId").GetInt64() == result.PublicationId,
                "CLI generation failed to resolve DI or to reuse the existing exact annual publication.");
        }
        finally { File.Delete(manifestPath); }
        var firstCardId = result.Run.Items.Single(item => item.PlayerId == fixture.FirstPlayerId).AnnualCardId!.Value;
        var before = await WithStoreAsync(provider, store => store.GetSeasonAsync(firstCardId));
        await using (var db = Context(connectionString))
        {
            await db.PlayerBoxScores.Where(row => row.GameId == fixture.FirstCurrentGameId && row.ScopeNo == 2)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Pts, 99));
            await db.PlayerBoxScores.Where(row => row.GameId == fixture.AnnualGameId && row.PlayerId == fixture.FirstPlayerId && row.ScopeNo == 3)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Fga, 9));
        }
        var recomputed = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(snapshot.SnapshotId, fixture.FirstPlayerId));
        Check(recomputed.CardId == firstCardId && recomputed.ResultHash == before.ResultHash,
            "Canonical corrections or subsequent-season facts changed an existing frozen annual card.");
        var revisedSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(revisedSnapshot.SnapshotId != snapshot.SnapshotId, "Changed annual canonical values did not create a new capture revision.");
        var revisedRequest = new SeasonCardGenerationRequest(revisedSnapshot.SnapshotId, "annual-generator-revised", Publish: true);
        var conflict = await Generate(revisedRequest);
        Check(conflict.Run.Status == "succeeded" && conflict.PublicationStatus == "conflict"
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026)))!.PublicationId == result.PublicationId,
            "An annual correction replaced an existing head without explicit compare-and-set confirmation.");
        var corrected = await Generate(revisedRequest with { ExpectedHeadPublicationId = result.PublicationId });
        Check(corrected.Run.RunId == conflict.Run.RunId && corrected.CalculatedPlayers == 0 && corrected.ReusedPlayers == 3
            && corrected.PublicationStatus == "published" && corrected.PublicationId != result.PublicationId,
            "Retrying annual publication failed to reuse committed successful results.");
        Check((await WithStoreAsync(provider, store => store.GetSeasonAsync(firstCardId))).ResultHash == before.ResultHash,
            "Publishing an annual correction rewrote historical annual payloads.");
        await using (var db = Context(connectionString))
        {
            db.Add(new DataReviewCase { GameId = fixture.AnnualGameId, SourceSnapshotId = fixture.CurrentSourceSnapshotId,
                SourceFingerprint = new string('d', 64), SourceJson = "{}", DraftJson = "[]", Status = "pending", IsCurrent = true });
            await db.SaveChangesAsync();
        }
        var blockedSnapshot = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        var blocked = await Generate(new(blockedSnapshot.SnapshotId, "annual-generator-blocked", Publish: true));
        Check(blocked.Run.Status == "succeeded" && blocked.Run.ReadinessStatus == "blocked_quality"
            && blocked.PublicationStatus == "blocked_quality" && blocked.PublicationId is null
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026)))!.PublicationId == corrected.PublicationId,
            "A technically successful annual batch published despite an active source review.");

        async Task<SeasonCardGenerationResult> Generate(SeasonCardGenerationRequest generationRequest)
        {
            await using var scope = provider.CreateAsyncScope();
            var service = new SeasonCardGenerationService(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>(),
                scope.ServiceProvider.GetRequiredService<ISeasonCardGenerationLease>(), new AnnualVerificationClock());
            return await service.GenerateAsync(generationRequest);
        }

        async Task<JsonDocument> CliAsync(params string[] arguments)
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "tools", "NbaBetMotor.PlayerCards.Cli")))
                directory = directory.Parent;
            var executable = Path.Combine(directory?.FullName ?? throw new InvalidOperationException("CLI project not found."),
                "tools", "NbaBetMotor.PlayerCards.Cli", "bin", "Debug", "net8.0", "NbaBetMotor.PlayerCards.Cli.dll");
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(executable);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            start.Environment["ConnectionStrings__NbaBetMotor"] = connectionString;
            using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI verification could not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
            var text = await stdout;
            _ = await stderr;
            Check(process.ExitCode == 0, "Annual CLI isolated operation failed; build the solution before running PostgreSQL checks.");
            Check(!text.Contains(connectionString, StringComparison.Ordinal), "CLI output contained its database connection string.");
            return JsonDocument.Parse(text);
        }
    }

    private static async Task VerifyReviewExclusionAsync(string connectionString, ServiceProvider provider, Fixture fixture)
    {
        const string policy = "exclude_pending_reviews_v1";
        long retainedGameId, excludedOnlyPlayerId, noHistoryPlayerId, currentReviewId;
        await using (var db = Context(connectionString))
        {
            var season = await db.Seasons.SingleAsync(row => row.EndYear == 2026);
            var home = await db.TeamSeasons.SingleAsync(row => row.SeasonId == season.SeasonId && row.BrefCode == "CPH");
            var away = await db.TeamSeasons.SingleAsync(row => row.SeasonId == season.SeasonId && row.BrefCode == "CPA");
            var source = await db.SourceSnapshots.SingleAsync(row => row.SnapshotId == fixture.CurrentSourceSnapshotId);
            var excludedOnly = new Player { BrefPlayerId = "cardexclonly01", FullName = "Annual excluded-only fixture" };
            var noHistory = new Player { BrefPlayerId = "cardexclnone01", FullName = "Annual exclusion no-history fixture" };
            db.AddRange(excludedOnly, noHistory); await db.SaveChangesAsync();
            excludedOnlyPlayerId = excludedOnly.PlayerId; noHistoryPlayerId = noHistory.PlayerId;
            db.Add(new GamePlayer { GameId = fixture.AnnualGameId, TeamSeasonId = home.TeamSeasonId,
                PlayerId = excludedOnlyPlayerId, ParticipationStatus = ParticipationStatuses.Dnp });
            for (short quarter = 1; quarter <= 4; quarter++)
                db.Add(new PlayerBoxScore { GameId = fixture.AnnualGameId, PlayerId = excludedOnlyPlayerId,
                    TeamSeasonId = home.TeamSeasonId, ScopeNo = quarter, ParticipatedInScope = false,
                    SourceSnapshotId = source.SnapshotId });
            await db.SaveChangesAsync();
            var retainedGame = await AddGameAsync(db, season, home, away, source, new(2026, 1, 2),
                fixture.FirstPlayerId, fixture.SecondPlayerId);
            retainedGameId = retainedGame.GameId;
            currentReviewId = await db.DataReviewCases.Where(review => review.GameId == fixture.AnnualGameId && review.IsCurrent)
                .Select(review => review.ReviewId).SingleAsync();
            await db.GamePlayers.Where(row => row.GameId == fixture.AnnualGameId && row.PlayerId == fixture.FirstPlayerId)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.IsStarter, false));
            await db.PlayerBoxScores.IgnoreQueryFilters().Where(row => row.GameId == fixture.AnnualGameId
                    && row.PlayerId == fixture.FirstPlayerId && row.ScopeNo >= 1 && row.ScopeNo <= 4)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Fgm, 0).SetProperty(row => row.Fga, 20)
                    .SetProperty(row => row.Fg3m, 0).SetProperty(row => row.Fg3a, 0));
            await db.TeamBoxScores.IgnoreQueryFilters().Where(row => row.GameId == fixture.AnnualGameId
                    && row.ScopeNo >= 1 && row.ScopeNo <= 4)
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.Fga, 40));
        }
        var players = fixture.PlayerIds.Concat([excludedOnlyPlayerId, noHistoryPlayerId]).Order().ToArray();
        var games = new[] { fixture.AnnualGameId, retainedGameId }.Order().ToArray();
        var request = new CardInputReadRequest("annual", 2026, null, players, games, true,
            "review-exclusion-catalogue-v1", true, players, "review-exclusion-universe-v1",
            "{\"reviewExclusion\":\"explicit whole-game policy\"}", ReviewPolicy: policy);

        var blocked = await WithStoreAsync(provider, store => store.CaptureAsync(request with { ReviewPolicy = "block" }));
        Check(blocked.Capture.QualityStatus == "blocked" && blocked.Capture.Rows.Any(row => row.Game.GameId == fixture.AnnualGameId),
            "Default review policy changed its blocked, review-aware observation behavior.");
        var snapshot = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        var repeated = await WithStoreAsync(provider, store => store.CaptureAsync(request with { PlayerIds = players.Reverse().ToArray() }));
        Check(snapshot.SnapshotId == repeated.SnapshotId && snapshot.InputHash == repeated.InputHash,
            "Identical explicit exclusion policy and decision were not semantically deduplicated.");
        Check(snapshot.Capture.ReviewPolicy == policy && snapshot.Capture.SourceCoverage == "complete"
            && snapshot.Capture.QualityStatus == "accepted" && snapshot.Capture.IsSeasonClosed
            && snapshot.Capture.GameIds.ToHashSet().SetEquals(games)
            && snapshot.Capture.ExpectedGameIds!.ToHashSet().SetEquals(games),
            "Review exclusion shrank the authoritative source catalogue or lost explicit quality/closure acceptance.");
        Check(snapshot.Capture.Rows.Count == 2 && snapshot.Capture.Rows.All(row => row.Game.GameId == retainedGameId)
            && snapshot.Capture.PlayerIds.ToHashSet().SetEquals(players)
            && snapshot.Capture.ExpectedPlayerIds!.ToHashSet().SetEquals(players),
            "Whole-game exclusion retained a player's row or removed an excluded-only player from the publication universe.");
        var exclusion = snapshot.Capture.ExcludedGames!.Single();
        Check(exclusion.GameId == fixture.AnnualGameId
            && exclusion.PlayerIds.ToHashSet().SetEquals(fixture.PlayerIds.Append(excludedOnlyPlayerId))
            && exclusion.Reviews.Single().ReviewId == currentReviewId && exclusion.Reviews.Single().Status == "pending"
            && !string.IsNullOrWhiteSpace(exclusion.Reason),
            "Exclusion metadata lost the canonical all-player roster or the current review that caused exclusion.");
        var subset = await WithStoreAsync(provider, store => store.CaptureAsync(request with { PlayerIds = [fixture.FirstPlayerId] }));
        Check(subset.Capture.ExcludedGames!.Single().PlayerIds.ToHashSet().SetEquals(exclusion.PlayerIds)
            && subset.Capture.Rows.Count == 1, "Selected-player capture narrowed global excluded-game roster evidence.");
        var cloneHeaderSql = $"""
            INSERT INTO ml.card_input_snapshots(kind,season_end_year,as_of_date_exclusive,input_hash,
                player_ids,game_ids,expected_game_ids,source_captured_at,source_coverage,quality_status,
                is_season_closed,evidence_json,status,expected_player_ids,player_universe_version,review_policy,excluded_games_json)
            SELECT kind,season_end_year,as_of_date_exclusive,repeat('f',64),player_ids,game_ids,expected_game_ids,
                source_captured_at,source_coverage,quality_status,is_season_closed,evidence_json,'capturing',
                expected_player_ids,player_universe_version,review_policy,excluded_games_json
            FROM ml.card_input_snapshots WHERE snapshot_id={snapshot.SnapshotId}
            RETURNING snapshot_id INTO clone_id;
            """;
        await RejectSqlAsync(connectionString, $"""
            DO $verify$
            DECLARE clone_id bigint;
            BEGIN
                {cloneHeaderSql}
                INSERT INTO ml.card_input_rows(snapshot_id,player_id,game_id,game_date,franchise_id,team_season_id,row_hash,input_json,provenance_json)
                SELECT clone_id,player_id,game_id,game_date,franchise_id,team_season_id,row_hash,input_json,provenance_json
                FROM ml.card_input_rows WHERE snapshot_id={blocked.SnapshotId}
                    AND game_id={fixture.AnnualGameId} AND player_id={fixture.FirstPlayerId};
            END $verify$;
            """, GuardStates);
        await RejectSqlAsync(connectionString, $"""
            DO $verify$
            DECLARE clone_id bigint;
            BEGIN
                {cloneHeaderSql}
                UPDATE ml.card_input_snapshots SET status='ready' WHERE snapshot_id=clone_id;
            END $verify$;
            """, GuardStates);

        var cards = new List<StoredSeasonCard>();
        foreach (var player in players)
            cards.Add(await WithStoreAsync(provider, store => store.CalculateSeasonAsync(snapshot.SnapshotId, player)));
        var first = cards.Single(card => card.Value.PlayerId == fixture.FirstPlayerId);
        foreach (var scope in new[] { CardScope.H1, CardScope.H2 })
        {
            var half = first.Value.Summary.Halves[scope];
            Check(half.Metrics["fga"].Total == 8m && half.Metrics["fga"].PerGame == 8m
                && half.Metrics["fga"].ValidGames == 1 && half.Metrics["fga"].MissingGames == 0
                && half.Metrics["secondsPlayed"].Total == 1200m && half.Metrics["secondsPlayed"].PerGame == 1200m,
                "Excluded game volume entered half totals, per-game denominators or missing-field support.");
            Check(half.Ratios["efg"].Value == .5m && half.Ratios["efg"].Numerator == 4m
                && half.Ratios["efg"].Denominator == 8m && half.Ratios["efg"].ValidGames == 1
                && half.Ratios["teamFgaShare"].Value == 1m,
                "Shooting or paired player/team ratio included an excluded game's counts.");
        }
        Check(first.Value.Summary.GamesObserved == 1 && first.Value.Summary.GamesPlayed == 1
            && first.Value.Summary.GamesParticipationKnown == 1 && first.Value.Summary.Participation.Value == 1m
            && first.Value.Summary.StarterFrequency.Value == 1m
            && first.Value.Summary.PlayedGameIds.SequenceEqual([retainedGameId])
            && first.Value.Summary.RosterGameIds.SequenceEqual([retainedGameId]),
            "Excluded observations remained in participation, starter, played-game or roster denominators.");
        Check(first.Value.Coverage is { ReviewPolicy: policy, SeasonGameCount: 2, IncludedSeasonGameCount: 1,
                ExcludedSeasonGameCount: 1, IncludedPlayerGames: 1, ExcludedPlayerGames: 1 }
            && first.Value.Coverage.ExcludedPlayerGameIds.SequenceEqual([fixture.AnnualGameId]),
            "Per-card coverage did not describe its exact included/excluded season and player observation counts.");
        var excludedOnlyCard = cards.Single(card => card.Value.PlayerId == excludedOnlyPlayerId);
        var noHistoryCard = cards.Single(card => card.Value.PlayerId == noHistoryPlayerId);
        Check(excludedOnlyCard.Value.Status == "no_usable_history" && excludedOnlyCard.Value.Summary.GamesObserved == 0
            && excludedOnlyCard.Value.Coverage is { IncludedPlayerGames: 0, ExcludedPlayerGames: 1 }
            && excludedOnlyCard.Value.Coverage.ExcludedPlayerGameIds.SequenceEqual([fixture.AnnualGameId])
            && excludedOnlyCard.Value.Summary.Halves[CardScope.H1].Metrics["fga"] is { Total: null, ValidGames: 0 },
            "A player known only through excluded games was presented as usable zero history.");
        Check(noHistoryCard.Value.Status == "no_history" && noHistoryCard.Value.Coverage is { ExcludedPlayerGames: 0 }
            && noHistoryCard.Value.Coverage.ExcludedPlayerGameIds.Count == 0,
            "A never-observed player inherited other players' review exclusions.");
        Check(first.Value.ProfileVersion == "season-card-v3"
            && first.Value.CalculatorVersion == "player-cards-calculator-v1",
            "Annual exclusion payload changed its numerical calculator identity or failed to version annual coverage semantics.");

        var unaccepted = await WithStoreAsync(provider, store => store.CaptureAsync(request with { QualityAccepted = false }));
        Check(unaccepted.Capture.QualityStatus == "unknown", "Explicit exclusion policy manufactured caller quality acceptance.");
        var unacceptedCards = new List<CardPublicationEntry>();
        foreach (var player in players)
        {
            var card = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(unaccepted.SnapshotId, player));
            unacceptedCards.Add(new(player, AnnualCardId: card.CardId));
        }
        await ThrowsAsync<InvalidOperationException>(() => WithStoreAsync(provider, store => store.PublishAsync(
            new(unaccepted.SnapshotId, unacceptedCards))), "Excluded review games bypassed unknown quality readiness.");
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider, store => store.CaptureAsync(request with
            { ReviewPolicy = "unknown_policy" })), "Unknown review policy was accepted.");
        var dailyExclusion = await WithStoreAsync(provider, store => store.CaptureAsync(
            DailyRequest(fixture, new(2026, 10, 24)) with { ReviewPolicy = policy }));
        Check(dailyExclusion.Capture.ExcludedGames!.Any(game => game.GameId == fixture.FirstCurrentGameId)
            && dailyExclusion.Capture.Rows.All(row => row.Game.GameId != fixture.FirstCurrentGameId),
            "Explicit daily exclusion retained a protected current draft game's rows.");

        var previousHead = await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026));
        var entries = cards.Select(card => new CardPublicationEntry(card.Value.PlayerId, AnnualCardId: card.CardId)).ToArray();
        var published = await WithStoreAsync(provider, store => store.PublishAsync(new(snapshot.SnapshotId, entries,
            ExpectedHeadPublicationId: previousHead!.PublicationId)));
        Check(published.Items.Count == players.Length
            && (await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026)))?.PublicationId == published.PublicationId,
            "Accepted whole-game exclusion could not publish the full versioned player universe.");

        await using (var db = Context(connectionString))
        {
            var currentReview = await db.DataReviewCases.SingleAsync(review => review.ReviewId == currentReviewId);
            db.Add(new DataReviewCase { GameId = fixture.AnnualGameId, SourceSnapshotId = fixture.CurrentSourceSnapshotId,
                SourceFingerprint = currentReview.SourceFingerprint, SourceJson = "{}", DraftJson = "[]",
                Status = "approved", IsCurrent = false, ApprovedAt = DateTimeOffset.UtcNow });
            db.Add(new DataReviewCase { GameId = retainedGameId, SourceSnapshotId = fixture.CurrentSourceSnapshotId,
                SourceFingerprint = new string('e', 64), SourceJson = "{}", DraftJson = "[]", Status = "pending", IsCurrent = false });
            await db.SaveChangesAsync();
            await db.DataReviewCases.Where(review => review.ReviewId == currentReviewId).ExecuteUpdateAsync(set => set
                .SetProperty(review => review.Status, "draft").SetProperty(review => review.KeepsApprovedData, true));
        }
        var protectedDefault = await WithStoreAsync(provider, store => store.CaptureAsync(request with { ReviewPolicy = "block" }));
        var protectedExcluded = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(protectedDefault.Capture.QualityStatus == "accepted"
            && protectedDefault.Capture.Rows.Any(row => row.Game.GameId == fixture.AnnualGameId),
            "Default policy lost protected approved-data visibility during a new draft review.");
        Check(protectedExcluded.Capture.Rows.All(row => row.Game.GameId == retainedGameId)
            && protectedExcluded.Capture.ExcludedGames!.Single().Reviews.Single().KeepsApprovedData
            && protectedExcluded.Capture.ExcludedGames!.Single().Reviews.Single().Status == "draft",
            "Explicit whole-game exclusion retained a protected draft or excluded historical non-current review data.");

        await using (var db = Context(connectionString))
            await db.DataReviewCases.Where(review => review.ReviewId == currentReviewId).ExecuteUpdateAsync(set => set
                .SetProperty(review => review.Status, "approved").SetProperty(review => review.ApprovedAt, DateTimeOffset.UtcNow));
        var approved = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(approved.SnapshotId != snapshot.SnapshotId && approved.InputHash != snapshot.InputHash
            && approved.Capture.ExcludedGames!.Count == 0 && approved.Capture.Rows.Count == 5
            && approved.Capture.Rows.Any(row => row.Game.GameId == fixture.AnnualGameId && row.Game.PlayerId == excludedOnlyPlayerId),
            "Review approval did not restore canonical rows through a new immutable input revision.");
        var approvedCards = new List<StoredSeasonCard>();
        foreach (var player in players)
            approvedCards.Add(await WithStoreAsync(provider, store => store.CalculateSeasonAsync(approved.SnapshotId, player)));
        var approvedFirst = approvedCards.Single(card => card.Value.PlayerId == fixture.FirstPlayerId);
        Check(approvedFirst.CardId != first.CardId && approvedFirst.ResultHash != first.ResultHash
            && approvedFirst.Value.Summary.Halves[CardScope.H1].Metrics["fga"].Total == 48m
            && approvedFirst.Value.Coverage is { IncludedPlayerGames: 2, ExcludedPlayerGames: 0 }
            && approvedCards.Single(card => card.Value.PlayerId == excludedOnlyPlayerId).Value.Status == "no_played_games",
            "Approved games remained excluded or changed the interpretation of restored verified DNP history.");
        var approvedEntries = approvedCards.Select(card => new CardPublicationEntry(card.Value.PlayerId, AnnualCardId: card.CardId)).ToArray();
        await ThrowsAsync<CardPublicationConflictException>(() => WithStoreAsync(provider, store => store.PublishAsync(
            new(approved.SnapshotId, approvedEntries))), "An approved review revision overwrote its previous annual head without CAS.");
        var corrected = await WithStoreAsync(provider, store => store.PublishAsync(new(approved.SnapshotId, approvedEntries,
            ExpectedHeadPublicationId: published.PublicationId)));
        Check(corrected.PublicationId != published.PublicationId, "Approved review revision reused the exclusion publication identity.");
        var frozen = await WithStoreAsync(provider, store => store.LoadSnapshotAsync(snapshot.SnapshotId));
        var frozenCard = await WithStoreAsync(provider, store => store.CalculateSeasonAsync(snapshot.SnapshotId, fixture.FirstPlayerId));
        Check(frozen.Capture.ExcludedGames!.Single().Reviews.Single().Status == "pending"
            && frozen.Capture.Rows.All(row => row.Game.GameId == retainedGameId)
            && frozenCard.CardId == first.CardId && frozenCard.ResultHash == first.ResultHash
            && frozenCard.Value.Coverage!.ExcludedPlayerGameIds.SequenceEqual([fixture.AnnualGameId]),
            "Later review approval rewrote a previously frozen exclusion decision or annual card.");
        var approvedDefault = await WithStoreAsync(provider, store => store.CaptureAsync(request with { ReviewPolicy = "block" }));
        Check(JsonSerializer.Serialize(approvedDefault.Capture.Rows.Select(row => row.Game))
                == JsonSerializer.Serialize(approved.Capture.Rows.Select(row => row.Game))
            && approvedDefault.InputHash != approved.InputHash,
            "Review policy was absent from semantic input identity when both policies retained the same approved games.");
    }

    private static async Task VerifyDailyReviewExclusionAsync(string connectionString, ServiceProvider provider, Fixture fixture)
    {
        var reference = (await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026)))!;
        long excludedOnlyId;
        await using (var db = Context(connectionString))
        {
            var player = new Player { BrefPlayerId = "dailyexclonly01", FullName = "Daily excluded-only fixture" };
            db.Add(player); await db.SaveChangesAsync(); excludedOnlyId = player.PlayerId;
            var team = await db.GameTeams.SingleAsync(row => row.GameId == fixture.FirstCurrentGameId && row.Side == GameSides.Home);
            db.Add(new GamePlayer { GameId = fixture.FirstCurrentGameId, PlayerId = excludedOnlyId,
                TeamSeasonId = team.TeamSeasonId, ParticipationStatus = ParticipationStatuses.Dnp });
            await db.SaveChangesAsync();
        }
        var players = reference.Items.Select(item => item.PlayerId).Append(excludedOnlyId).Distinct().Order().ToArray();
        var request = DailyRequest(fixture, new(2026, 10, 24)) with
        {
            PlayerIds = players, ExpectedPlayerIds = players, PlayerUniverseVersion = "daily-exclusion-fixture-universe-v1",
            ReviewPolicy = "exclude_pending_reviews_v1"
        };
        await ThrowsAsync<ArgumentException>(() => WithStoreAsync(provider, store => store.CaptureAsync(request with
        {
            PlayerIds = fixture.PlayerIds, ExpectedPlayerIds = fixture.PlayerIds
        })), "Daily capture silently omitted a canonical prefix roster identity from its declared universe.");
        var snapshot = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(snapshot.Capture.QualityStatus == "accepted" && snapshot.Capture.SourceCoverage == "complete"
            && !snapshot.Capture.IsSeasonClosed && snapshot.Capture.GameIds.Count == 3
            && snapshot.Capture.Rows.All(row => row.Game.GameId != fixture.FirstCurrentGameId)
            && snapshot.Capture.ExcludedGames!.Single().Reviews.Single().KeepsApprovedData,
            "Daily exclusion failed to retain the full prefix catalogue or excluded protected-review evidence.");
        var generation = new DailyStateGenerationRequest(snapshot.SnapshotId, "daily-exclusion-generator",
            reference.PublicationId, ExpectedHeadPublicationId:
                (await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, new(2026, 10, 24))))?.PublicationId);
        DailyStateGenerationResult result;
        await using (var scope = provider.CreateAsyncScope())
            result = await new DailyStateGenerationService(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>())
                .GenerateAsync(generation);
        Check(result.Run.Status == "succeeded" && result.PublicationStatus == "published"
            && result.Run.Items.Count == players.Length && result.Quality.ExcludedSeasonGameCount == 1
            && result.Quality.NoUsableHistoryPlayers == 1 && result.Quality.MissingAnnualReferencePlayers == 1,
            "Daily full generation lost excluded-only/no-prior players or failed to publish an accepted prefix.");
        var state = await WithStoreAsync(provider, store => store.GetDailyAsync(result.Run.Items
            .Single(item => item.PlayerId == excludedOnlyId).DailyStateId!.Value));
        Check(state.Value.ProfileVersion == CardCalculationProfile.DailyVersion && state.Value.Status == "no_usable_history"
            && state.Value.ReferenceStatus == "annual_reference_missing"
            && state.Value.Coverage is { IncludedPlayerGames: 0, ExcludedPlayerGames: 1, ExcludedSeasonGameCount: 1 }
            && state.Value.Coverage.ExcludedPlayerGameIds.SequenceEqual([fixture.FirstCurrentGameId])
            && state.Value.SeasonToDate.Halves[CardScope.H1].Metrics["fga"] is { Total: null, ValidGames: 0 },
            "Daily excluded-only player was represented as usable zero history or lost coverage/profile semantics.");
        var first = await WithStoreAsync(provider, store => store.GetDailyAsync(result.Run.Items
            .Single(item => item.PlayerId == fixture.FirstPlayerId).DailyStateId!.Value));
        Check(first.Value.SeasonToDate.GamesPlayed == 0 && first.Value.SeasonToDate.GamesObserved == 1
            && first.Value.SeasonToDate.RosterGameIds.SequenceEqual([fixture.SecondCurrentGameId])
            && first.Value.Windows.Values.All(window => window.GamesPlayed == 0
                && window.RosterGameIds.All(id => id != fixture.FirstCurrentGameId)),
            "Excluded daily game entered form/role windows or participation denominators.");
        Check(reference.Items.Single(item => item.PlayerId == fixture.FirstPlayerId).AnnualCardId == first.AnnualCardId,
            "Daily producer selected a different annual revision than its pinned reference manifest.");
        await using (var scope = provider.CreateAsyncScope())
        {
            var replay = await new DailyStateGenerationService(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>())
                .GenerateAsync(generation);
            Check(replay.CalculatedPlayers == 0 && replay.ReusedPlayers == players.Length
                && replay.PublicationId == result.PublicationId, "Daily replay duplicated frozen results or publication.");
        }
        var current = await WithStoreAsync(provider, store => store.GetHeadAsync("daily", 2027, current: true));
        Check(current!.AsOfDateExclusive == new DateOnly(2026, 10, 25),
            "Producing an older historical prefix regressed the current daily publication head.");
        var beforeHash = state.ResultHash;
        await using (var db = Context(connectionString))
            await db.DataReviewCases.Where(review => review.GameId == fixture.FirstCurrentGameId && review.IsCurrent)
                .ExecuteUpdateAsync(set => set.SetProperty(review => review.Status, "approved")
                    .SetProperty(review => review.ApprovedAt, DateTimeOffset.UtcNow));
        var revised = await WithStoreAsync(provider, store => store.CaptureAsync(request));
        Check(revised.SnapshotId != snapshot.SnapshotId && revised.Capture.ExcludedGames!.Count == 0
            && revised.Capture.Rows.Any(row => row.Game.PlayerId == excludedOnlyId),
            "A review approval did not restore daily observations through a new snapshot revision.");
        var frozen = await WithStoreAsync(provider, store => store.GetDailyAsync(state.StateId));
        Check(frozen.ResultHash == beforeHash && frozen.Value.Coverage!.ExcludedPlayerGames == 1,
            "A later review approval mutated an old daily state.");
    }

    private static async Task VerifyDailyManifestAsync(string connectionString, ServiceProvider provider, Fixture fixture)
    {
        var reference = (await WithStoreAsync(provider, store => store.GetHeadAsync("annual", 2026)))!;
        var root = Path.Combine(Path.GetTempPath(), "nba-daily-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var body = Encoding.UTF8.GetBytes("<html>retained daily source fixture</html>");
        var hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        var path = Path.Combine(root, hash + ".html");
        await File.WriteAllBytesAsync(path, body);
        long futurePlayerId;
        try
        {
            await using (var db = Context(connectionString))
            {
                var source = await db.SourceSnapshots.SingleAsync(row => row.SnapshotId == fixture.CurrentSourceSnapshotId);
                var player = new Player { BrefPlayerId = "dailyfutureonly01", FullName = "Daily future-only fixture" };
                db.Add(player); await db.SaveChangesAsync(); futurePlayerId = player.PlayerId;
                var team = await db.GameTeams.SingleAsync(row => row.GameId == fixture.ThirdCurrentGameId && row.Side == GameSides.Home);
                db.Add(new GamePlayer { GameId = fixture.ThirdCurrentGameId, PlayerId = futurePlayerId,
                    TeamSeasonId = team.TeamSeasonId, ParticipationStatus = ParticipationStatuses.Dnp });
                db.AddRange(new SourceSnapshot { RunId = source.RunId, ParserVersion = "daily-manifest-fixture",
                    Provider = SourceProviders.BasketballReference, HttpStatus = 200, BodySha256 = hash,
                    RawHtmlPath = path, FetchedAt = DateTimeOffset.UtcNow,
                    Url = "https://www.basketball-reference.com/leagues/NBA_2027_games.html" },
                    new SourceSnapshot { RunId = source.RunId, ParserVersion = "daily-manifest-fixture",
                    Provider = SourceProviders.BasketballReference, HttpStatus = 200, BodySha256 = hash,
                    RawHtmlPath = path, FetchedAt = DateTimeOffset.UtcNow,
                    Url = "https://www.basketball-reference.com/leagues/NBA_2027_games-october.html" });
                await db.SaveChangesAsync();
                foreach (var (id, day) in new[] { (fixture.FirstCurrentGameId, 21), (fixture.SecondCurrentGameId, 22), (fixture.ThirdCurrentGameId, 23) })
                {
                    var identity = "202610" + day + "0CPH";
                    await db.Games.Where(game => game.GameId == id).ExecuteUpdateAsync(set =>
                        set.SetProperty(game => game.BrefGameId, identity)
                            .SetProperty(game => game.SourceUrl, "https://www.basketball-reference.com/boxscores/" + identity + ".html"));
                }
            }
            var snapshotCount = await CountAsync<CardInputSnapshotRecord>(connectionString);
            var stateCount = await CountAsync<PlayerDailyStateRecord>(connectionString);
            var runCount = await CountAsync<CardGenerationRunRecord>(connectionString);
            await using var scope = provider.CreateAsyncScope();
            await using var dbForBuilder = Context(connectionString);
            DailyCardManifestBuilder Builder(IScheduleHtmlParser parser) => new(dbForBuilder, parser,
                scope.ServiceProvider.GetRequiredService<IBoxScoreHtmlParser>(),
                new ScrapingOptions { RawHtmlDirectory = root }, new AnnualVerificationClock());
            var report = await Builder(new DailyManifestScheduleParser()).BuildAsync(2027, new(2026, 10, 22), reference.PublicationId);
            Check(report.GameCount == 1 && report.Request.ExpectedGameIds!.SequenceEqual([fixture.FirstCurrentGameId])
                && report.SourceCount == 2 && report.Request.ReviewPolicy == "exclude_pending_reviews_v1"
                && report.Request.AsOfDateExclusive == new DateOnly(2026, 10, 22),
                "Daily manifest did not bind the exact independently verified schedule prefix.");
            Check(report.Request.PlayerIds.Contains(fixture.FirstPlayerId)
                && reference.Items.All(item => report.Request.PlayerIds.Contains(item.PlayerId))
                && !report.Request.PlayerIds.Contains(futurePlayerId),
                "Daily universe lost previous-season references or leaked future-only roster identities.");
            var early = await Builder(new DailyManifestScheduleParser()).BuildAsync(2027, new(2026, 10, 1), reference.PublicationId);
            Check(early.GameCount == 0 && early.Request.ExpectedGameIds!.Count == 0
                && early.Request.PlayerIds.ToHashSet().SetEquals(reference.Items.Select(item => item.PlayerId)),
                "A verified empty season prefix could not preserve the annual player universe.");
            await ThrowsAsync<DailyCardSourceNotReadyException>(() => Builder(new DailyManifestScheduleParser(pending: true))
                .BuildAsync(2027, new(2026, 10, 22), reference.PublicationId),
                "Daily source readiness accepted an unresolved fixture before the cutoff.");
            await ThrowsAsync<DailyCardSourceNotReadyException>(() => Builder(new DailyManifestScheduleParser(missingMonth: true))
                .BuildAsync(2027, new(2026, 10, 22), reference.PublicationId),
                "Daily source readiness manufactured a complete catalogue with a missing linked month.");
            await File.WriteAllTextAsync(path, "tampered retained source");
            await ThrowsAsync<DailyCardSourceNotReadyException>(() => Builder(new DailyManifestScheduleParser())
                .BuildAsync(2027, new(2026, 10, 22), reference.PublicationId),
                "Daily manifest accepted a body that no longer matched its retained source hash.");
            Check(await CountAsync<CardInputSnapshotRecord>(connectionString) == snapshotCount
                && await CountAsync<PlayerDailyStateRecord>(connectionString) == stateCount
                && await CountAsync<CardGenerationRunRecord>(connectionString) == runCount,
                "Read-only daily manifest inspection produced snapshots, player states or generation runs.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class DailyManifestScheduleParser(bool pending = false, bool missingMonth = false) : IScheduleHtmlParser
    {
        public ParsedSchedulePage Parse(string html, Uri sourceUrl, short seasonEndYear) => new(
            Enumerable.Range(21, 3).Select(day => new ParsedScheduleGame(new Game
            {
                GameDate = new(2026, 10, day), BrefGameId = "202610" + day + "0CPH",
                Status = pending && day == 21 ? GameStatuses.Scheduled : GameStatuses.Final,
                GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true,
                SourceUrl = "https://www.basketball-reference.com/boxscores/202610" + day + "0CPH.html"
            }, new("CPA", "Card away fixture", "https://www.basketball-reference.com/teams/CPA/2027.html"),
                new("CPH", "Card home fixture", "https://www.basketball-reference.com/teams/CPH/2027.html"), 24, 20)).ToArray(),
            missingMonth ? [new("https://www.basketball-reference.com/leagues/NBA_2027_games-november.html")]
                : [new("https://www.basketball-reference.com/leagues/NBA_2027_games-october.html")]);
    }

    private sealed class AnnualVerificationClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);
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
            "card_publication_items", "card_publication_heads", "player_profile_curve_points", "daily_card_jobs", "daily_card_job_days", "annual_card_jobs",
            "historical_card_sources", "historical_card_source_games", "historical_player_datasets", "historical_dataset_days",
            "historical_player_days", "historical_player_windows", "historical_player_window_halves", "historical_dataset_jobs",
            "historical_cleanup_receipts", "historical_cleanup_jobs",
            "second_half_minutes_runs", "second_half_minutes_run_games", "second_half_minutes_run_scores"
        };
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE' ORDER BY table_name", connection);
        var actual = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) actual.Add(reader.GetString(0));
        Check(actual.ToHashSet().SetEquals(expected), "The ML schema did not contain the expected player-card and run tables.");
        Check(db.Model.GetEntityTypes().Count(entity => entity.GetSchema() == "ml") == expected.Length,
            "The ML tables were not explicitly mapped in EF.");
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
