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
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Frozen prefix calculation and transactional typed persistence in a disposable database.</summary>
internal static class HistoricalPlayerDayVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical player/day checks require an isolated workflow database.");
        _checks = 0;
        var database = Prefix + "hday_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = database;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var seedProvider = Provider(isolated);
            var fixture = await SeedAsync(isolated, seedProvider);
            await using var provider = Provider(isolated, new Manifest(fixture));
            var source = (await Source(provider, service => service.CaptureAsync(2024))).Source;
            var input = await Read(provider, reader => reader.LoadAsync(source.SourceId, fixture.PublicationId));
            await VerifyFrozenInputAndCalculationAsync(isolated, provider, fixture, input);
            await VerifyStorageAsync(isolated, provider, fixture, input);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical player/day verification passed: {_checks} isolated checks for frozen reads, chronological prefixes, typed decimal parity, idempotency and atomic failure/cancellation.");
    }

    private static async Task VerifyFrozenInputAndCalculationAsync(string connection, IServiceProvider provider,
        Fixture fixture, HistoricalCalculationInput input)
    {
        var before = await FingerprintAsync(connection);
        Check(input.Observations.Count == 6 && input.References.Select(row => row.PlayerId).Order().SequenceEqual(new[] { fixture.Known, fixture.Dormant }.Order()),
            "The immutable bundle did not contain exactly the frozen included observations and pinned annual references.");
        Check(input.References.Single(row => row.PlayerId == fixture.Known).AnnualCardId == fixture.AnnualCardId
            && input.Source.Games.Single(row => row.GameId == fixture.Games[0]).IsExcluded,
            "The bundle switched its exact annual card or lost whole-game review exclusion.");
        var calculator = new HistoricalPlayerDayCalculator();
        var timeline = new HistoricalPlayerDayTimeline(input);
        foreach (var day in Enumerable.Range(1, 5).Select(Day))
        {
            var direct = calculator.Calculate(input, day);
            var advanced = timeline.AdvanceTo(day);
            Check(JsonSerializer.Serialize(direct) == JsonSerializer.Serialize(advanced),
                "Chronological incremental calculation differs from the same frozen direct prefix.");
            foreach (var player in direct.Players)
            {
                var annual = input.References.SingleOrDefault(row => row.PlayerId == player.PlayerId)?.Value;
                var expected = new DailyStateCalculator().Calculate(player.PlayerId, 2024, day, input.Observations, annual);
                Check(JsonSerializer.Serialize(player.Value.SeasonToDate) == JsonSerializer.Serialize(expected.SeasonToDate)
                    && JsonSerializer.Serialize(player.Value.Windows) == JsonSerializer.Serialize(expected.Windows)
                    && JsonSerializer.Serialize(player.Value.TeamStints) == JsonSerializer.Serialize(expected.TeamStints),
                    "Historical prefix statistics diverged from the approved pure daily calculator.");
            }
        }
        Throws<ArgumentException>(() => timeline.AdvanceTo(Day(4)), "The forward timeline silently rewound its accumulated prefix.");
        var opening = calculator.Calculate(input, Day(1));
        Check(opening.Players.Count == 2 && opening.Players.All(row => row.Value.Status == "empty_current_season")
            && opening.Players.All(row => row.Value.Coverage!.Status == "complete"),
            "Opening-day cold start used same-day data or a future review exclusion.");
        var excluded = calculator.Calculate(input, Day(2));
        Check(input.Source.ExclusionPolicy == "exclude_review_games_v2"
            && input.Source.Games.Single(row => row.GameId == fixture.Games[0]).RosterPlayerIds.Count == 0
            && excluded.Players.All(row => row.PlayerId != fixture.Newcomer)
            && excluded.Players.All(row => row.Value.Coverage is { ReviewPolicy: "exclude_review_games_v2", ExcludedPlayerGames: 0, Status: "review_games_excluded" }),
            "A fully excluded roster introduced an identity or invented player-specific excluded membership.");
        Check(excluded.Players.Count == 2 && excluded.Players.All(row => row.PlayerId != fixture.Future)
            && excluded.Players.Single(row => row.PlayerId == fixture.Known).Value.SeasonToDate.GamesObserved == 0,
            "The strict cutoff leaked same-day statistics or a later player's identity.");
        var third = calculator.Calculate(input, Day(3)).Players.Single(row => row.PlayerId == fixture.Known).Value;
        Check(third.SeasonToDate.Halves[CardScope.H1].Metrics["ast"].Total is null
            && third.SeasonToDate.Halves[CardScope.H1].Metrics["stl"].Total == 0m,
            "Missing and observed-zero statistics became indistinguishable.");
        Check(third.SeasonToDate.Halves[CardScope.H1].Shooting["fg2"].AnnualReference.HasValue
            && third.SeasonToDate.Halves[CardScope.H1].Shooting["fg2"].PriorAttempts == 20m,
            "Pinned annual shooting information or its approved twenty-attempt prior was lost.");
        var fifth = calculator.Calculate(input, Day(5));
        var known = fifth.Players.Single(row => row.PlayerId == fixture.Known).Value;
        Check(known.SeasonToDate.GamesObserved == 3 && known.SeasonToDate.GamesPlayed == 1
            && known.SeasonToDate.GamesParticipationKnown == 2 && known.Windows[5].Participation.MissingGames == 1,
            "DNP and unknown participation were collapsed into played or known-zero observations.");
        Check(fifth.Players.Any(row => row.PlayerId == fixture.Future && row.AnnualCardId is null),
            "A newcomer did not enter the universe after its first source day.");
        var ambiguous = input with
        {
            Source = input.Source with { Games = input.Source.Games.Select(row => row.GameId == fixture.Games[3]
                ? row with { GameDate = Day(3) } : row).ToArray() },
            Observations = input.Observations.Select(row => row.GameId == fixture.Games[3]
                ? row with { GameDate = Day(3) } : row).ToArray()
        };
        Check(JsonSerializer.Serialize(calculator.Calculate(ambiguous, Day(2))) == JsonSerializer.Serialize(excluded),
            "A future ambiguous player/date changed an earlier valid prefix.");
        Throws<ArgumentException>(() => calculator.Calculate(ambiguous, Day(5)),
            "Multiple roster observations for one player/source day acquired an invented recency order.");
        var wrongReference = input with { References = input.References.Select(reference => reference.PlayerId != fixture.Known
            ? reference : reference with { Value = reference.Value with { PlayerId = fixture.Future } }).ToArray() };
        Throws<ArgumentException>(() => calculator.Calculate(wrongReference, Day(2)),
            "An annual card belonging to another player was accepted as a player's pinned reference.");
        await ThrowsAsync<KeyNotFoundException>(() => Read(provider, reader => reader.LoadAsync(long.MaxValue, fixture.PublicationId)),
            "A missing frozen source was returned as a valid calculation input.");
        await RejectAsync(() => Read(provider, reader => reader.LoadAsync(input.Source.SourceId, fixture.DraftPublicationId)),
            "An unpublished prior-season draft was accepted as an exact annual reference.");
        Check(await FingerprintAsync(connection) == before,
            "Reading or pure calculation wrote a profile, snapshot, daily state, dataset or job.");

        await SqlAsync(connection, $"UPDATE nba.games SET game_date='2024-01-10' WHERE game_id={fixture.Games[1]}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId};");
        before = await FingerprintAsync(connection);
        var reread = await Read(provider, reader => reader.LoadAsync(input.Source.SourceId, fixture.PublicationId));
        Check(JsonSerializer.Serialize(reread) == JsonSerializer.Serialize(input)
            && JsonSerializer.Serialize(calculator.Calculate(reread, Day(5))) == JsonSerializer.Serialize(fifth),
            "Canonical date/review corrections changed an already frozen calculation input or its results.");
        Check(await FingerprintAsync(connection) == before, "Frozen-input reread changed persistence.");
    }

    private static async Task VerifyStorageAsync(string connection, IServiceProvider provider,
        Fixture fixture, HistoricalCalculationInput input)
    {
        var unchanged = await FingerprintAsync(connection, excludeDatasetStorage: true, excludeProfiles: true);
        var prepared = await Task.WhenAll(Datasets(provider, store => store.PrepareAsync(input.Source.SourceId, fixture.PublicationId, Day(1), Day(5))),
            Datasets(provider, store => store.PrepareAsync(input.Source.SourceId, fixture.PublicationId, Day(1), Day(5))));
        var dataset = prepared[0].Dataset;
        Check(prepared[0].Dataset.DatasetId == prepared[1].Dataset.DatasetId && prepared.Count(row => row.Reused) == 1,
            "Concurrent preparation created different datasets for the same immutable envelope.");
        Check(dataset.Status == "building" && dataset.ExpectedDayCount == 5 && dataset.ExpectedPlayerDayCount == 13
            && dataset.Days.Select(day => day.ExpectedPlayerCount).SequenceEqual([2, 2, 2, 3, 4])
            && dataset.Days.All(day => day.Status == "pending" && day.ReadyAt is null),
            "The building dataset calendar did not use its exact strict-prefix universe.");
        await using (var db = Context(connection))
        {
            Check(await db.Set<HistoricalDatasetDayRecord>().CountAsync() == 0
                && await db.Set<HistoricalPlayerDayRecord>().CountAsync() == 0
                && await db.Set<HistoricalDatasetJobRecord>().CountAsync() == 0
                && await db.CardProfiles.CountAsync(row => row.Kind == "daily") == 1,
                "Preparing an envelope produced day records/jobs or more than its pinned daily profile.");
        }
        Check(await FingerprintAsync(connection, excludeDatasetStorage: true, excludeProfiles: true) == unchanged,
            "Dataset preparation changed raw source, annual publications or other card artifacts.");
        var calculator = new HistoricalPlayerDayCalculator();
        var excluded = calculator.Calculate(input, Day(2));
        var duplicate = await Task.WhenAll(Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, excluded)),
            Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, excluded)));
        Check(duplicate.Count(row => row.Reused) == 1 && duplicate.All(row => row.PlayerCount == 2),
            "Concurrent identical writes duplicated a day or failed replay recognition.");
        var beforeReplay = await FingerprintAsync(connection);
        var replay = await Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, excluded));
        Check(replay.Reused && await FingerprintAsync(connection) == beforeReplay, "An identical sealed-day replay wrote data.");
        await RejectAsync(() => Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId,
            excluded with { Players = excluded.Players.Skip(1).ToArray() })), "A partial player universe was accepted as a complete day.");
        await RejectAsync(() => Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, ChangedPoints(excluded, fixture.Known))),
            "A sealed day accepted a different typed result under the same source/reference identity.");
        await RejectAsync(() => Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId,
            excluded with { ReferenceManifestHash = new('0', 64) })), "A result with a different annual manifest was written.");
        Check(await FingerprintAsync(connection) == beforeReplay, "Rejected replay/coverage requests changed sealed rows.");
        var third = calculator.Calculate(input, Day(3));
        var fourth = calculator.Calculate(input, Day(4));
        var fifth = calculator.Calculate(input, Day(5));
        await Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, third));
        await Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, fifth));
        await VerifyTypedParityAsync(connection, dataset.DatasetId, fifth);
        await VerifyTypedParityAsync(connection, dataset.DatasetId, third);
        await VerifyAtomicDayFailuresAsync(connection, provider, dataset.DatasetId, fourth);
        var completed = await Datasets(provider, store => store.WriteDayAsync(dataset.DatasetId, fourth));
        Check(!completed.Reused && completed.PlayerCount == 3, "A failed/cancelled day could not be written cleanly afterward.");
        var actual = await Datasets(provider, store => store.GetAsync(dataset.DatasetId));
        Check(actual.Status == "building" && actual.Days.Count(day => day.Status == "ready") == 4
            && actual.Days.Single(day => day.AsOfDateExclusive == Day(1)).Status == "pending",
            "Writing individual days published the dataset or marked an unwritten day complete.");
        Check(await FingerprintAsync(connection, excludeDatasetStorage: true, excludeProfiles: true) == unchanged,
            "Typed day storage wrote snapshots, publications, jobs or existing daily-state rows.");
    }

    private static async Task VerifyTypedParityAsync(string connection, long datasetId, HistoricalCalculatedDay day)
    {
        await using var db = Context(connection);
        var stored = await db.Set<HistoricalPlayerDayRecord>().AsNoTracking().Where(row => row.DatasetId == datasetId
            && row.AsOfDateExclusive == day.AsOfDateExclusive).ToArrayAsync();
        var ids = stored.Select(row => row.PlayerDayId).ToArray();
        var windows = await db.Set<HistoricalPlayerWindowRecord>().AsNoTracking().Where(row => ids.Contains(row.PlayerDayId)).ToArrayAsync();
        var halves = await db.Set<HistoricalPlayerWindowHalfRecord>().AsNoTracking().Where(row => ids.Contains(row.PlayerDayId)).ToArrayAsync();
        Check(stored.Length == day.Players.Count && windows.Length == stored.Length * 4 && halves.Length == stored.Length * 8,
            "A ready day is missing a player, one of four windows or one of eight half summaries.");
        foreach (var player in day.Players)
        {
            var identity = stored.Single(row => row.PlayerId == player.PlayerId);
            Check(identity.AnnualCardId == player.AnnualCardId && identity.Status == player.Value.Status
                && identity.IncludedPlayerGames == player.Value.Coverage!.IncludedPlayerGames
                && identity.ExcludedPlayerGames == player.Value.Coverage.ExcludedPlayerGames,
                "Typed player provenance differs from its canonical calculated day.");
            foreach (var (size, expected) in new[] { (0, player.Value.SeasonToDate) }.Concat(player.Value.Windows.Select(pair => (pair.Key, pair.Value))))
            {
                var window = windows.Single(row => row.PlayerDayId == identity.PlayerDayId && row.WindowSize == size);
                Check(window.GamesObserved == expected.GamesObserved && window.GamesPlayed == expected.GamesPlayed
                    && window.GamesParticipationKnown == expected.GamesParticipationKnown
                    && (size == 0 ? window.PlayedGameIds is null && window.RosterGameIds is null
                        : window.PlayedGameIds!.SequenceEqual(expected.PlayedGameIds) && window.RosterGameIds!.SequenceEqual(expected.RosterGameIds)),
                    "Stored window bases changed or duplicated unbounded season-long game membership.");
                SameProperties(window.Participation, expected.Participation);
                SameProperties(window.StarterFrequency, expected.StarterFrequency);
                SameProperties(window.H2TimeShare, expected.H2TimeShare);
                foreach (var (scope, summary) in expected.Halves)
                {
                    var half = halves.Single(row => row.PlayerDayId == identity.PlayerDayId && row.WindowSize == size && row.Scope == scope.ToString());
                    foreach (var (metric, value) in summary.Metrics) SameProperties(Property(half, metric), value);
                    foreach (var (ratio, value) in summary.Ratios) SameProperties(Property(half, ratio), value);
                    foreach (var (shot, value) in summary.Shooting)
                    {
                        var shooting = (HistoricalShootingValues)Property(half, shot);
                        SameProperties(shooting.Raw, value.Raw);
                        SameProperties(shooting, value, "Raw");
                    }
                }
            }
        }
        Check(await db.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM information_schema.columns WHERE table_schema='ml' AND table_name IN ('historical_player_days','historical_player_windows','historical_player_window_halves') AND column_name IN ('result_json','input_json','provenance_json')").SingleAsync() == 0,
            "Typed historical outputs retain a repeated full result, raw input or provenance JSON blob.");
    }

    private static object Property(object value, string name) => value.GetType().GetProperty(name,
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)!.GetValue(value)!;

    private static void SameProperties(object actual, object expected, params string[] skip)
    {
        Check(expected.GetType().GetProperties().Where(property => !skip.Contains(property.Name))
            .All(property => Equals(Property(actual, property.Name), property.GetValue(expected))),
            "A typed metric, shooting or ratio summary lost exact decimal/null parity.");
    }

    private static async Task VerifyAtomicDayFailuresAsync(string connection, IServiceProvider provider,
        long datasetId, HistoricalCalculatedDay day)
    {
        var before = await FingerprintAsync(connection);
        await SqlAsync(connection, """
            CREATE FUNCTION public.reject_historical_half_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'Controlled typed half failure' USING ERRCODE='P0001'; END; $$;
            CREATE TRIGGER reject_historical_half_fixture BEFORE INSERT ON ml.historical_player_window_halves
            FOR EACH ROW EXECUTE FUNCTION public.reject_historical_half_fixture();
            """);
        try
        {
            await ThrowsAsync<DbUpdateException>(() => Datasets(provider, store => store.WriteDayAsync(datasetId, day)),
                "A deliberate typed-half insert failure was swallowed.");
        }
        finally
        { await SqlAsync(connection, "DROP TRIGGER reject_historical_half_fixture ON ml.historical_player_window_halves; DROP FUNCTION public.reject_historical_half_fixture();"); }
        Check(await FingerprintAsync(connection) == before, "A failed typed-half insert left a partial or ready day.");
        await SqlAsync(connection, """
            CREATE FUNCTION public.pause_historical_half_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN PERFORM pg_sleep(5); RETURN NEW; END; $$;
            CREATE TRIGGER pause_historical_half_fixture BEFORE INSERT ON ml.historical_player_window_halves
            FOR EACH ROW EXECUTE FUNCTION public.pause_historical_half_fixture();
            """);
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var writing = Datasets(provider, store => store.WriteDayAsync(datasetId, day, cancellation.Token));
            var deadline = DateTimeOffset.UtcNow.AddSeconds(6);
            var paused = false;
            while (!writing.IsCompleted && DateTimeOffset.UtcNow < deadline)
            {
                paused = await ScalarAsync<bool>(connection, "SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE datname=current_database() AND wait_event='PgSleep' AND query LIKE '%historical_player_window_halves%')");
                if (paused) break;
                await Task.Delay(20);
            }
            cancellation.Cancel();
            await ThrowsAsync<OperationCanceledException>(async () => await writing, "A typed day write ignored in-flight cancellation.");
            Check(paused, "The cancellation fixture did not reach the partial typed-half write boundary.");
        }
        finally
        { await SqlAsync(connection, "DROP TRIGGER pause_historical_half_fixture ON ml.historical_player_window_halves; DROP FUNCTION public.pause_historical_half_fixture();"); }
        Check(await FingerprintAsync(connection) == before, "Cancellation left player/window rows or a completed day checkpoint.");
    }

    private static HistoricalCalculatedDay ChangedPoints(HistoricalCalculatedDay day, long playerId) => day with
    {
        Players = day.Players.Select(player => player.PlayerId != playerId ? player : player with
        {
            Value = player.Value with
            {
                Windows = player.Value.Windows.ToDictionary(pair => pair.Key, pair => pair.Key != 5 ? pair.Value : pair.Value with
                {
                    Halves = pair.Value.Halves.ToDictionary(half => half.Key, half => half.Key != CardScope.H1 ? half.Value : half.Value with
                    {
                        Metrics = half.Value.Metrics.ToDictionary(metric => metric.Key, metric => metric.Key != "pts" ? metric.Value : metric.Value with { Total = (metric.Value.Total ?? 0m) + 1m })
                    })
                })
            }
        }).ToArray()
    };

    internal sealed record Fixture(long Known, long Dormant, long Newcomer, long Future, long[] Games,
        long ReviewId, long PublicationId, long DraftPublicationId, long AnnualCardId);

    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero); }

    internal sealed class Manifest(Fixture fixture) : ISeasonCardManifestBuilder
    {
        public Task<SeasonCardManifestReport> BuildAsync(int year, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long[] players = [fixture.Known, fixture.Newcomer, fixture.Future];
            var evidence = JsonSerializer.Serialize(new { sourceRegularGameBindings = fixture.Games.Select((id, index) =>
                new { gameId = id, gameDate = Day(index + 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }) });
            var request = new CardInputReadRequest("annual", year, null, players, fixture.Games, true,
                "historical-player-day-catalogue-v1", true, players, "historical-player-day-universe-v1", evidence,
                "exclude_pending_reviews_v1");
            return Task.FromResult(new SeasonCardManifestReport(request, 5, 3, new(2024, 4, 15), 1, "{}"));
        }
        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int year, CancellationToken cancellationToken = default) => BuildAsync(year, cancellationToken);
    }

    internal static async Task<Fixture> SeedAsync(string connection, IServiceProvider provider)
    {
        long[] playerIds, games; long priorGame, reviewId;
        await using (var db = Context(connection))
        {
            var previous = new Season { StartYear = 2022, EndYear = 2023, Label = "Historical day prior" };
            var target = new Season { StartYear = 2023, EndYear = 2024, Label = "Historical day target" };
            var players = new[] { "Known", "Dormant", "Newcomer", "Future" }.Select((name, index) =>
                new Player { FullName = "Historical day " + name, BrefPlayerId = "hday0" + index }).ToArray();
            var home = new Franchise { Name = "Historical day home" }; var away = new Franchise { Name = "Historical day away" };
            var run = new ScrapeRun { Mode = "manual", ParserVersion = "historical-day-verification", Status = "succeeded" };
            db.AddRange(previous, target, home, away, run); db.AddRange(players); await db.SaveChangesAsync();
            var targetHome = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "HDH", Name = home.Name };
            var targetAway = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "HDA", Name = away.Name };
            var previousHome = new TeamSeason { SeasonId = previous.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "HDH", Name = home.Name };
            var previousAway = new TeamSeason { SeasonId = previous.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "HDA", Name = away.Name };
            var raw = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion, HttpStatus = 200,
                Url = "https://example.invalid/historical-player-day", BodySha256 = new('a', 64), RawHtmlPath = "fixture-not-fetched.html" };
            db.AddRange(targetHome, targetAway, previousHome, previousAway, raw); await db.SaveChangesAsync();
            priorGame = await AddGameAsync(db, previous, previousHome, previousAway, raw, new(2023, 1, 1), [(players[0], ParticipationStatuses.Played)], 647, false);
            games = [await AddGameAsync(db, target, targetHome, targetAway, raw, Day(1), [(players[2], ParticipationStatuses.Played)], 603, false),
                await AddGameAsync(db, target, targetHome, targetAway, raw, Day(2), [(players[0], ParticipationStatuses.Played)], 641, true),
                await AddGameAsync(db, target, targetHome, targetAway, raw, Day(3), [(players[0], ParticipationStatuses.Dnp), (players[2], ParticipationStatuses.Played)], 607, false),
                await AddGameAsync(db, target, targetHome, targetAway, raw, Day(4), [(players[0], ParticipationStatuses.Unknown), (players[3], ParticipationStatuses.Played)], 613, false),
                await AddGameAsync(db, target, targetHome, targetAway, raw, Day(5), [(players[0], ParticipationStatuses.Played)], 619, false)];
            var review = new DataReviewCase { GameId = games[0], SourceSnapshotId = raw.SnapshotId,
                SourceFingerprint = new('b', 64), SourceJson = "{}", DraftJson = "[]", IssuesJson = "[]",
                KeepsApprovedData = true, Version = 1, Status = "pending", IsCurrent = true,
                Reason = "Historical player-day excluded-only prefix fixture" };
            db.Add(review); await db.SaveChangesAsync(); reviewId = review.ReviewId;
            playerIds = players.Select(player => player.PlayerId).ToArray();
            var verifiedQuarters = await db.PlayerPeriodBoxscore.AsNoTracking()
                .Where(row => row.GameId == games[1] && row.PlayerId == playerIds[0]
                    && row.ScopeNo >= 1 && row.ScopeNo <= 4)
                .Select(row => new { row.HasBasicBoxscore, row.BasicCoverageState, row.Ast, row.Stl })
                .ToArrayAsync();
            Check(verifiedQuarters.Length == 4 && verifiedQuarters.All(row => row.HasBasicBoxscore == true
                && row.BasicCoverageState == BoxScoreCoverageStates.Available && row.Ast == null && row.Stl == 0),
                "The synthetic fixture's canonical quarter view does not establish missing Ast and real zero Stl: "
                    + JsonSerializer.Serialize(verifiedQuarters));
        }
        var referenceSnapshot = await Cards(provider, store => store.CaptureAsync(new("annual", 2023, null,
            playerIds.Take(2).ToArray(), [priorGame], true, "historical-day-prior-catalogue", true,
            playerIds.Take(2).ToArray(), "historical-day-prior-universe")));
        var knownCard = await Cards(provider, store => store.CalculateSeasonAsync(referenceSnapshot.SnapshotId, playerIds[0]));
        var dormantCard = await Cards(provider, store => store.CalculateSeasonAsync(referenceSnapshot.SnapshotId, playerIds[1]));
        var publication = await Cards(provider, store => store.PublishAsync(new(referenceSnapshot.SnapshotId,
            [new(playerIds[0], AnnualCardId: knownCard.CardId), new(playerIds[1], AnnualCardId: dormantCard.CardId)])));
        long draftId;
        await using (var db = Context(connection))
        {
            var draft = new CardPublicationRecord { Kind = "annual", SeasonEndYear = 2023, ProfileId = knownCard.ProfileId,
                SnapshotId = referenceSnapshot.SnapshotId, ExpectedPlayerIds = playerIds.Take(2).ToArray(), ManifestHash = new('f', 64) };
            db.Add(draft); await db.SaveChangesAsync(); draftId = draft.PublicationId;
        }
        return new(playerIds[0], playerIds[1], playerIds[2], playerIds[3], games, reviewId, publication.PublicationId, draftId, knownCard.CardId);
    }

    private static async Task<long> AddGameAsync(NbaDbContext db, Season season, TeamSeason home, TeamSeason away,
        SourceSnapshot raw, DateOnly date, (Player Player, string Status)[] roster, int seconds, bool missingAssist)
    {
        var game = new Game { SeasonId = season.SeasonId, GameDate = date, Status = "final", GameType = "regular_season",
            CountsTowardRegularSeason = true, OvertimeCount = 0 };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home" },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away" });
        for (short scope = 0; scope <= 4; scope++) db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        // Availability is an independent source assertion: a box-score row alone does not
        // establish usable coverage in the review-aware canonical period view.
        for (short scope = 1; scope <= 4; scope++)
            db.Add(new BoxScoreCoverage { GameId = game.GameId, TeamSeasonId = home.TeamSeasonId,
                ScopeNo = scope, Dataset = BoxScoreDatasets.PlayerBasic, State = BoxScoreCoverageStates.Available,
                SourceSnapshotId = raw.SnapshotId });
        foreach (var (player, status) in roster)
            db.Add(new GamePlayer { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = home.TeamSeasonId,
                ParticipationStatus = status, IsStarter = status == ParticipationStatuses.Played ? true : null });
        await db.SaveChangesAsync();
        foreach (var (player, status) in roster)
        for (short scope = 1; scope <= 4; scope++)
        {
            var played = status == ParticipationStatuses.Played;
            db.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = home.TeamSeasonId,
                ScopeNo = scope, SourceSnapshotId = raw.SnapshotId, ParticipatedInScope = played,
                SecondsPlayed = played ? seconds : null, Fgm = played ? 2 : null, Fga = played ? 5 : null,
                Fg3m = played ? 1 : null, Fg3a = played ? 2 : null, Ftm = played ? 1 : null, Fta = played ? 3 : null,
                Orb = played ? 0 : null, Drb = played ? 1 : null, Trb = played ? 1 : null,
                Ast = played && !missingAssist ? 1 : null, Stl = played ? 0 : null, Blk = played ? 0 : null,
                Tov = played ? 1 : null, Pf = played ? 0 : null, Pts = played ? 6 : null });
        }
        await db.SaveChangesAsync(); return game.GameId;
    }

    private static ServiceProvider Provider(string connection, ISeasonCardManifestBuilder? manifest = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddInfrastructure(config);
        services.AddSingleton<TimeProvider>(new Clock());
        if (manifest is not null) services.AddSingleton(manifest);
        return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<T> Cards<T>(IServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task<T> Source<T>(IServiceProvider provider, Func<IHistoricalCardSourceService, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IHistoricalCardSourceService>()); }
    private static async Task<T> Read<T>(IServiceProvider provider, Func<IHistoricalCalculationInputReader, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IHistoricalCalculationInputReader>()); }
    private static async Task<T> Datasets<T>(IServiceProvider provider, Func<IHistoricalPlayerDatasetStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IHistoricalPlayerDatasetStore>()); }
    private static async Task<string> FingerprintAsync(string connectionString, bool excludeDatasetStorage = false, bool excludeProfiles = false)
    {
        await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
        var tables = new List<(string Schema, string Name)>();
        await using (var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY table_schema,table_name", connection))
        await using (var reader = await command.ExecuteReaderAsync()) while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var fingerprints = new List<string>();
        foreach (var (schema, name) in tables.Where(table => (!excludeDatasetStorage || table.Schema != "ml"
            || table.Name is not ("historical_player_datasets" or "historical_dataset_days"
                or "historical_player_days" or "historical_player_windows" or "historical_player_window_halves"))
            && (!excludeProfiles || table.Name != "card_calculation_profiles")))
        {
            var identifier = '"' + schema.Replace("\"", "\"\"", StringComparison.Ordinal) + "\".\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
            await using var command = new NpgsqlCommand("SELECT count(*)::text || ':' || md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM " + identifier + " t) rows", connection);
            fingerprints.Add(schema + '.' + name + ':' + (string)(await command.ExecuteScalarAsync())!);
        }
        return string.Join('|', fingerprints);
    }
    private static async Task SqlAsync(string connectionString, string sql)
    { await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync(); await using var command = new NpgsqlCommand(sql, connection); await command.ExecuteNonQueryAsync(); }
    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    { await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync(); await using var command = new NpgsqlCommand(sql, connection); return (T)(await command.ExecuteScalarAsync())!; }
    private static void Throws<T>(Action action, string message) where T : Exception
    { try { action(); } catch (T) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task ThrowsAsync<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectAsync(Func<Task> action, string message)
    { try { await action(); } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or KeyNotFoundException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
}
