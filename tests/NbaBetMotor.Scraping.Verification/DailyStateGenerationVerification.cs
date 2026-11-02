using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;

/// <summary>Exercises explicit daily batches entirely in memory; no source HTTP or database writes.</summary>
internal static class DailyStateGenerationVerification
{
    private static int _checks;

    public static async Task RunAsync()
    {
        _checks = 0;
        await VerifySuccessAndReplayAsync();
        await VerifyPreconditionsAsync();
        await VerifyExactAnnualDependenciesAsync();
        await VerifyPartialAndRetryAsync();
        await VerifyPublicationOutcomesAsync();
        await VerifyCancellationAndResumeAsync();
        await VerifyEmptyPrefixAndQualityAsync();
        Console.WriteLine($"Daily-state generation verification passed: {_checks} offline checks for exact annual dependencies, frozen cutoffs, full manifests, result reuse, cold starts, explicit failures and publication isolation.");
    }

    private static async Task VerifySuccessAndReplayAsync()
    {
        var store = new Store();
        var service = new DailyStateGenerationService(store);
        var request = new DailyStateGenerationRequest(1, "success", Store.ReferenceId, OwningDailyJobId: 700);
        var result = await service.GenerateAsync(request);
        Check(result.Run.Status == "succeeded" && result.SeasonEndYear == 2027
            && result.AsOfDateExclusive == Store.Cutoff && result.CalculatedPlayers == Store.Players.Length
            && result.ReusedPlayers == 0, "Daily generation lost its explicit season, date or complete player scope.");
        Check(result.Run.Items.All(item => item.Status == "succeeded" && item.DailyStateId.HasValue && item.AnnualCardId is null)
            && result.PublicationStatus == "published" && result.PublicationId == store.HeadPublicationId,
            "A complete daily batch did not produce one daily result per player and publish its full manifest.");
        var published = store.PublishedRequests.Single();
        Check(published.ReferencePublicationId == Store.ReferenceId && published.OwningDailyJobId == 700
            && published.OwningDailyRunId == result.Run.RunId && published.PublicationScope == "full"
            && published.Items.Select(item => item.PlayerId).Order().SequenceEqual(Store.Players)
            && published.Items.All(item => item.DailyStateId.HasValue && item.AnnualCardId is null),
            "Daily publication dropped players, mixed annual results or omitted the exact annual reference publication.");
        Check(store.Runs.Values.Single().Request.LogicalJobKey == $"daily:2027:{Store.Cutoff:yyyy-MM-dd}:200:full"
            && store.ProfileKinds.SequenceEqual(["daily"]), "Daily logical job identity omitted its cutoff/profile or requested an annual profile.");
        var states = store.States.Values.ToDictionary(state => state.Value.PlayerId);
        Check(states[1].AnnualCardId == Store.CardId(1) && states[1].Value.ReferenceStatus == "available"
            && states[1].Value.SeasonToDate.Halves[CardScope.H2].Shooting["fg2"].PriorAttempts == 20m
            && states[1].Value.SeasonToDate.Halves[CardScope.H2].Shooting["fg2"].AnnualReference == .5m,
            "Daily shooting did not preserve the previous season's same-half/type prior and its twenty-attempt weight.");
        Check(states[2].Value.Status == "no_played_games" && states[3].Value.Status == "empty_current_season"
            && states[3].Value.SeasonToDate.Halves[CardScope.H1].Shooting["fg2"].AnnualOnly,
            "DNP history or an annual-only cold start was treated as a calculation failure.");
        Check(states[4].AnnualCardId is null && states[4].Value.ReferenceStatus == "annual_reference_missing"
            && states[4].Value.SeasonToDate.Halves[CardScope.H1].Shooting["fg2"].SmoothedValue is null,
            "A new player inherited another player's annual card or an invented shooting prior.");
        Check(states[5].Value.SeasonToDate.Halves[CardScope.H1].Metrics["fga"].Total is null
            && states[5].Value.SeasonToDate.Halves[CardScope.H1].Metrics["secondsPlayed"].Total == 120m
            && result.Quality.IssueCounts.ContainsKey("source_field_warning"),
            "Daily generation coerced a missing count to zero, erased independent minutes or hid source issues.");
        Check(result.Quality.ReadyPlayers == 3 && result.Quality.NoPlayedGamesPlayers == 1
            && result.Quality.EmptyCurrentSeasonPlayers == 1 && result.Quality.MissingAnnualReferencePlayers == 1,
            "Daily quality summary confused readiness, DNP, no current games and a missing annual reference.");
        var firstStates = store.States.Values.Select(state => (state.StateId, state.ResultHash, state.AnnualCardId)).OrderBy(state => state.StateId).ToArray();
        var replay = await service.GenerateAsync(request);
        Check(replay.Run.RunId == result.Run.RunId && replay.PublicationId == result.PublicationId
            && replay.CalculatedPlayers == 0 && replay.ReusedPlayers == Store.Players.Length
            && store.CalculationCalls.Count == Store.Players.Length,
            "Replaying a terminal daily request recalculated players or duplicated run/publication identities.");
        Check(firstStates.SequenceEqual(store.States.Values.Select(state => (state.StateId, state.ResultHash, state.AnnualCardId)).OrderBy(state => state.StateId))
            && store.CaptureCalls == 0 && store.HeadReads == 0,
            "Frozen daily generation recaptured live sources, selected a latest head or changed immutable results.");

        var stagedStore = new Store();
        var staged = await new DailyStateGenerationService(stagedStore).GenerateAsync(new(1, "staged", Store.ReferenceId, Publish: false));
        Check(staged.Run.Status == "succeeded" && staged.PublicationStatus == "not_requested"
            && staged.PublicationId is null && stagedStore.PublishCalls == 0,
            "Calculation-only daily generation implicitly advanced a publication.");
    }

    private static async Task VerifyPreconditionsAsync()
    {
        foreach (var request in new DailyStateGenerationRequest[]
        {
            new(0, "invalid", Store.ReferenceId), new(1, " ", Store.ReferenceId), new(1, "invalid", 0),
            new(1, "invalid", Store.ReferenceId, ParentRunId: 0),
            new(1, "invalid", Store.ReferenceId, ExpectedHeadPublicationId: 0),
            new(1, "invalid", Store.ReferenceId, Publish: false, ExpectedHeadPublicationId: 900)
        })
        {
            var store = new Store();
            await ThrowsValidationAsync(() => new DailyStateGenerationService(store).GenerateAsync(request),
                "Malformed daily generation keys or publication-only options were accepted.");
            Check(store.Runs.Count == 0 && store.CalculationCalls.Count == 0 && store.PublishCalls == 0,
                "Malformed daily generation created a run or performed result/publication writes.");
        }
        foreach (var mutate in new Func<CardInputCapture, CardInputCapture>[]
        {
            capture => capture with { Kind = "annual" },
            capture => capture with { AsOfDateExclusive = null },
            capture => capture with { SeasonEndYear = 1 },
            capture => capture with { AsOfDateExclusive = new(2026, 9, 30) },
            capture => capture with { AsOfDateExclusive = new(2027, 10, 2) },
            capture => capture with { SourceCoverage = "partial" },
            capture => capture with { ExpectedGameIds = null },
            capture => capture with { ExpectedGameIds = [999] },
            capture => capture with { PlayerIds = [] },
            capture => capture with { ExpectedPlayerIds = null },
            capture => capture with { PlayerUniverseVersion = " " },
            capture => capture with { ExpectedPlayerIds = [1, 2, 3, 4] },
            capture => capture with { Rows = [capture.Rows[0] with { Game = capture.Rows[0].Game with { GameDate = Store.Cutoff } }] },
            capture => capture with { Rows = [capture.Rows[0] with { Game = capture.Rows[0].Game with { SeasonEndYear = 2026 } }] }
        })
        {
            var store = new Store();
            store.Snapshots[1] = store.Snapshots[1] with { Capture = mutate(store.Snapshots[1].Capture) };
            await ThrowsValidationAsync(() => new DailyStateGenerationService(store).GenerateAsync(new(1, "invalid", Store.ReferenceId)),
                "Daily generation accepted an incompatible date, future row, incomplete catalogue or unproven full player universe.");
            Check(store.Runs.Count == 0 && store.CalculationCalls.Count == 0 && store.PublishCalls == 0,
                "Invalid frozen daily scope performed calculation or publication work.");
        }
        foreach (var mutate in new Func<CardPublicationInfo, CardPublicationInfo>[]
        {
            reference => reference with { Kind = "daily" },
            reference => reference with { SeasonEndYear = 2025 },
            reference => reference with { SeasonEndYear = 2027 },
            reference => reference with { PublicationScope = "subset" }
        })
        {
            var store = new Store();
            store.Publications[Store.ReferenceId] = mutate(store.Publications[Store.ReferenceId]);
            await ThrowsValidationAsync(() => new DailyStateGenerationService(store).GenerateAsync(new(1, "invalid-reference", Store.ReferenceId)),
                "Daily generation accepted a daily, wrong-season or subset annual reference publication.");
            Check(store.Runs.Count == 0 && store.CalculationCalls.Count == 0,
                "An incompatible annual publication created a daily run or calculated results.");
        }
    }

    private static async Task VerifyExactAnnualDependenciesAsync()
    {
        var store = new Store();
        var revisedItems = store.Publications[Store.ReferenceId].Items.Select(item =>
        {
            var original = store.AnnualCards[item.AnnualCardId!.Value];
            var revised = original with { CardId = original.CardId + 1000 };
            store.AnnualCards.Add(revised.CardId, revised);
            return item with { AnnualCardId = revised.CardId };
        }).ToArray();
        store.Publications[51] = store.Publications[Store.ReferenceId] with { PublicationId = 51, Items = revisedItems };
        var service = new DailyStateGenerationService(store);
        var first = await service.GenerateAsync(new(1, "original-reference", Store.ReferenceId));
        var second = await service.GenerateAsync(new(1, "revised-reference", 51, ExpectedHeadPublicationId: first.PublicationId));
        Check(second.Run.Status == "succeeded" && second.Run.RunId != first.Run.RunId
            && store.Runs[second.Run.RunId].Request.ReferencePublicationId == 51,
            "A daily run silently substituted the latest annual head or discarded a selected annual revision.");
        foreach (var player in Store.Players.Where(player => player != 4))
        {
            var original = store.States[first.Run.Items.Single(item => item.PlayerId == player).DailyStateId!.Value];
            var revised = store.States[second.Run.Items.Single(item => item.PlayerId == player).DailyStateId!.Value];
            Check(original.StateId != revised.StateId && original.AnnualCardId != revised.AnnualCardId
                && original.AnnualDependencyHash != revised.AnnualDependencyHash && original.ResultHash == revised.ResultHash,
                "Numerically equal revised annual cards lost their exact immutable dependency in daily results.");
        }
        Check(store.HeadReads == 0 && store.PublishedRequests.Last().ReferencePublicationId == 51,
            "Exact daily annual revision selection invoked a latest-head lookup or published a different reference.");
        await ThrowsAsync<InvalidOperationException>(() => service.GenerateAsync(new(1, "original-reference", 51)),
            "The same daily idempotency key accepted a different annual reference publication.");
    }

    private static async Task VerifyPartialAndRetryAsync()
    {
        foreach (var error in new Exception[]
        {
            new ArgumentException("fixture"), new InvalidOperationException("fixture"), new ArithmeticException("fixture")
        })
        {
            var store = new Store { HeadPublicationId = 900 };
            store.CalculationErrors[2] = error;
            var service = new DailyStateGenerationService(store);
            var partial = await service.GenerateAsync(new(1, "partial", Store.ReferenceId));
            Check(partial.Run.Status == "partial" && partial.Run.Items.Single(item => item.PlayerId == 2).ErrorCode == "daily_calculation_failed"
                && partial.Run.Items.Count(item => item.Status == "succeeded") == 4,
                "An ordinary daily player calculation failure stopped the batch or was not recorded explicitly.");
            Check(partial.PublicationStatus == "incomplete" && store.PublishCalls == 0 && store.HeadPublicationId == 900,
                "Partial daily generation published an incomplete full manifest or replaced the previous head.");
            var replay = await service.GenerateAsync(new(1, "partial", Store.ReferenceId));
            Check(replay.Run.RunId == partial.Run.RunId && replay.CalculatedPlayers == 0 && replay.ReusedPlayers == 4
                && store.CalculationCalls.Count == 5 && replay.PublicationStatus == "incomplete",
                "Replaying a terminal partial daily run retried errors implicitly or recalculated successful items.");
            store.CalculationErrors.Clear();
            var retry = await service.GenerateAsync(new(1, "retry", Store.ReferenceId, ParentRunId: partial.Run.RunId,
                ExpectedHeadPublicationId: 900));
            Check(retry.Run.Status == "succeeded" && retry.CalculatedPlayers == 1 && retry.ReusedPlayers == 4
                && retry.Run.ExpectedPlayerIds.SequenceEqual(Store.Players) && store.CalculationCalls.Count(call => call.PlayerId == 1) == 1
                && store.CalculationCalls.Count(call => call.PlayerId == 2) == 2,
                "Daily retry shrank its full frozen universe or recalculated successful parent items.");
            Check(retry.PublicationStatus == "published" && store.HeadPublicationId == retry.PublicationId
                && store.Runs[partial.Run.RunId].Info.Status == "partial",
                "Daily retry failed its complete publication or rewrote its parent's terminal status.");
        }

        var ambiguous = new Store { HeadPublicationId = 900 };
        var capture = ambiguous.Snapshots[1].Capture;
        var first = capture.Rows.First(row => row.Game.PlayerId == 1);
        ambiguous.Snapshots[1] = ambiguous.Snapshots[1] with
        { Capture = capture with { Rows = capture.Rows.Append(first with { Game = first.Game with { GameId = 11, FranchiseId = 8, TeamSeasonId = 80 } }).ToArray() } };
        var result = await new DailyStateGenerationService(ambiguous).GenerateAsync(new(1, "same-date", Store.ReferenceId));
        Check(result.Run.Status == "partial" && result.Run.Items.Single(item => item.PlayerId == 1).ErrorCode == "daily_same_date_roster_ambiguous"
            && result.Run.Items.Count(item => item.Status == "succeeded") == 4,
            "A same-date roster ambiguity invented a recency order or lost its explicit player failure classification.");
        Check(result.PublicationStatus == "incomplete" && ambiguous.PublishCalls == 0 && ambiguous.HeadPublicationId == 900,
            "Same-date roster ambiguity replaced the previous complete daily publication.");
        Check(result.CalculationErrorMessage is not null
            && result.CalculationErrorMessage.Contains("Oyuncu 1", StringComparison.Ordinal)
            && result.CalculationErrorMessage.Contains(first.Game.GameDate.ToString("yyyy-MM-dd"), StringComparison.Ordinal)
            && result.CalculationErrorMessage.Contains("11", StringComparison.Ordinal),
            "A rejected same-date group lost its controlled player/date/game explanation.");

        var allFailed = new Store();
        foreach (var player in Store.Players) allFailed.CalculationErrors[player] = new ArithmeticException("fixture");
        var failure = await new DailyStateGenerationService(allFailed).GenerateAsync(new(1, "all-failed", Store.ReferenceId));
        Check(failure.Run.Status == "failed" && failure.Run.Items.All(item => item.ErrorCode == "daily_calculation_failed")
            && allFailed.PublishCalls == 0, "An entirely failed daily batch was reported successful or published.");
    }

    private static async Task VerifyPublicationOutcomesAsync()
    {
        foreach (var (quality, expected) in new[] { ("blocked", "blocked_quality"), ("unknown", "unknown") })
        {
            var store = new Store { HeadPublicationId = 900 };
            store.Snapshots[1] = store.Snapshots[1] with { Capture = store.Snapshots[1].Capture with { QualityStatus = quality } };
            var result = await new DailyStateGenerationService(store).GenerateAsync(new(1, quality, Store.ReferenceId));
            Check(result.Run.Status == "succeeded" && result.Run.ReadinessStatus == expected && result.PublicationStatus == expected
                && result.PublicationId is null && store.PublishCalls == 0 && store.HeadPublicationId == 900,
                "Unaccepted daily source quality was silently published or destroyed auditable calculation results.");
        }
        var conflictStore = new Store { HeadPublicationId = 900 };
        var service = new DailyStateGenerationService(conflictStore);
        var conflict = await service.GenerateAsync(new(1, "conflict", Store.ReferenceId));
        Check(conflict.Run.Status == "succeeded" && conflict.PublicationStatus == "conflict"
            && conflict.PublicationErrorCode == "daily_publication_head_conflict" && conflictStore.HeadPublicationId == 900,
            "A daily publication compare-and-set conflict overwrote the head or changed technical calculation success.");
        var corrected = await service.GenerateAsync(new(1, "conflict", Store.ReferenceId, ExpectedHeadPublicationId: 900));
        Check(corrected.Run.RunId == conflict.Run.RunId && corrected.CalculatedPlayers == 0 && corrected.ReusedPlayers == 5
            && corrected.PublicationStatus == "published", "Retrying only daily publication failed to reuse completed immutable results.");

        var failingStore = new Store { NextPublicationError = new TimeoutException("sensitive storage details") };
        var failingService = new DailyStateGenerationService(failingStore);
        var failed = await failingService.GenerateAsync(new(1, "publication-error", Store.ReferenceId));
        Check(failed.Run.Status == "succeeded" && failed.PublicationStatus == "failed"
            && failed.PublicationErrorCode == "daily_publication_failed" && failed.PublicationId is null,
            "Publication failure destroyed daily calculation success or exposed raw storage diagnostics.");
        var recovered = await failingService.GenerateAsync(new(1, "publication-error", Store.ReferenceId));
        Check(recovered.Run.RunId == failed.Run.RunId && recovered.CalculatedPlayers == 0
            && recovered.ReusedPlayers == 5 && recovered.PublicationStatus == "published",
            "Daily publication recovery recalculated results or duplicated the frozen batch.");
        var cancelledStore = new Store { NextPublicationError = new OperationCanceledException("fixture") };
        await ThrowsAsync<OperationCanceledException>(() => new DailyStateGenerationService(cancelledStore)
            .GenerateAsync(new(1, "publication-cancel", Store.ReferenceId)), "Daily publication cancellation was swallowed as a normal storage failure.");
        Check(cancelledStore.Runs.Values.Single().Info.Status == "succeeded" && cancelledStore.HeadPublicationId is null,
            "Publication cancellation rewrote completed daily calculation or installed a partial publication.");
    }

    private static async Task VerifyCancellationAndResumeAsync()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var before = new Store();
        await ThrowsAsync<OperationCanceledException>(() => new DailyStateGenerationService(before)
            .GenerateAsync(new(1, "cancel-before", Store.ReferenceId), cancelled.Token), "Pre-cancelled daily generation performed work.");
        Check(before.Runs.Count == 0 && before.CalculationCalls.Count == 0 && before.PublishCalls == 0,
            "Pre-cancelled daily generation created persisted work.");
        using var midCancellation = new CancellationTokenSource();
        var mid = new Store { AfterSuccessfulItem = player => { if (player == 1) midCancellation.Cancel(); } };
        var service = new DailyStateGenerationService(mid);
        await ThrowsAsync<OperationCanceledException>(() => service.GenerateAsync(new(1, "cancel-mid", Store.ReferenceId), midCancellation.Token),
            "Daily cancellation between players was converted into an ordinary failed item.");
        var interrupted = mid.Runs.Values.Single().Info;
        Check(interrupted.Items.Single(item => item.PlayerId == 1).Status == "succeeded"
            && interrupted.Items.Where(item => item.PlayerId != 1).All(item => item.Status == "queued" && item.ErrorCode is null)
            && mid.PublishCalls == 0, "Cancellation invented remaining outcomes or published an incomplete daily universe.");
        mid.AfterSuccessfulItem = null;
        var resumed = await service.GenerateAsync(new(1, "cancel-mid", Store.ReferenceId));
        Check(resumed.Run.RunId == interrupted.RunId && resumed.Run.Status == "succeeded"
            && resumed.CalculatedPlayers == 4 && resumed.ReusedPlayers == 1 && mid.CalculationCalls.Count(call => call.PlayerId == 1) == 1
            && resumed.PublicationStatus == "published", "Same-key daily resume lost committed success, duplicated the run or omitted remaining players.");
        var fatal = new Store();
        fatal.CalculationErrors[1] = new IOException("fixture unexpected storage failure");
        await ThrowsAsync<IOException>(() => new DailyStateGenerationService(fatal).GenerateAsync(new(1, "fatal", Store.ReferenceId)),
            "An unexpected daily storage failure was mislabeled as an ordinary player calculation failure.");
        Check(fatal.PublishCalls == 0 && fatal.Runs.Values.Single().Info.Items.All(item => item.ErrorCode is null),
            "Fatal daily storage failure published data or invented an item calculation error.");
    }

    private static async Task VerifyEmptyPrefixAndQualityAsync()
    {
        var empty = new Store();
        empty.Snapshots[1] = empty.Snapshots[1] with
        { Capture = empty.Snapshots[1].Capture with { GameIds = [], ExpectedGameIds = [], Rows = [], AsOfDateExclusive = new(2026, 10, 1) } };
        var firstDay = await new DailyStateGenerationService(empty).GenerateAsync(new(1, "season-start", Store.ReferenceId));
        Check(firstDay.Run.Status == "succeeded" && firstDay.PublicationStatus == "published"
            && firstDay.Quality.EmptyCurrentSeasonPlayers == 5 && firstDay.Quality.MissingAnnualReferencePlayers == 1,
            "A proven empty season prefix could not publish annual-only or missing-reference cold starts for the full player universe.");
        Check(empty.States.Values.All(state => state.Value.SeasonToDate.GamesObserved == 0
            && state.Value.Windows.Values.All(window => window.GamesObserved == 0 && window.GamesPlayed == 0)),
            "Season-start windows were padded with previous-season games.");

        var exclusions = new Store();
        var snapshot = exclusions.Snapshots[1];
        exclusions.Snapshots[1] = snapshot with { Capture = snapshot.Capture with
        { ExcludedGames = [new(20, "pending_data_review", [3], [new(30, 1, "pending", true, "fixture-fingerprint")])] } };
        exclusions.TransformState = (player, value) => value with
        {
            Status = player == 3 ? "no_usable_history" : value.Status,
            Coverage = new("exclude_pending_reviews_v1", 2, 1, 1, value.SeasonToDate.GamesObserved,
                player == 3 ? 1 : 0, player == 3 ? [20] : [], player == 3 ? "all_observed_games_excluded" : "review_games_excluded"),
            Issues = player == 3 ? value.Issues.Append(new CardIssue("pending_review_game_excluded", GameId: 20)).ToArray() : value.Issues
        };
        var result = await new DailyStateGenerationService(exclusions).GenerateAsync(new(1, "excluded-quality", Store.ReferenceId));
        Check(result.Quality.NoUsableHistoryPlayers == 1 && result.Quality.PlayersWithExcludedGames == 1
            && result.Quality.ExcludedSeasonGameCount == 1 && result.Quality.IssueCounts["pending_review_game_excluded"] == 1,
            "Daily batch quality hid excluded games or confused no usable history with an unobserved player.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }

    private static async Task ThrowsAsync<T>(Func<Task> operation, string message) where T : Exception
    {
        try { await operation(); }
        catch (T) { _checks++; return; }
        throw new InvalidOperationException(message);
    }

    private static async Task ThrowsValidationAsync(Func<Task> operation, string message)
    {
        try { await operation(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { _checks++; return; }
        throw new InvalidOperationException(message);
    }

    private sealed class Store : ICardPersistenceStore
    {
        internal static readonly long[] Players = [1, 2, 3, 4, 5];
        internal static readonly DateOnly Cutoff = new(2026, 10, 25);
        internal const long ReferenceId = 50;
        internal static long CardId(long player) => 100 + player;
        internal sealed record RunState(CardRunRequest Request, CardRunInfo Info);
        public Dictionary<long, StoredCardSnapshot> Snapshots { get; } = [];
        public Dictionary<long, StoredSeasonCard> AnnualCards { get; } = [];
        public Dictionary<long, StoredDailyState> States { get; } = [];
        public Dictionary<long, CardPublicationInfo> Publications { get; } = [];
        public Dictionary<long, RunState> Runs { get; } = [];
        public Dictionary<long, Exception> CalculationErrors { get; } = [];
        public List<(long PlayerId, long? AnnualCardId)> CalculationCalls { get; } = [];
        public List<string> ProfileKinds { get; } = [];
        public List<CardPublicationRequest> PublishedRequests { get; } = [];
        public int CaptureCalls { get; private set; }
        public int PublishCalls { get; private set; }
        public int HeadReads { get; private set; }
        public long? HeadPublicationId { get; set; }
        public Exception? NextPublicationError { get; set; }
        public Action<long>? AfterSuccessfulItem { get; set; }
        public Func<long, DailyStateResult, DailyStateResult>? TransformState { get; set; }
        private readonly Dictionary<string, long> _dailyPublications = [];

        public Store()
        {
            foreach (var player in Players.Where(player => player != 4))
            {
                var prior = Observation(player, 2026, 1, new(2026, 1, 1), prior: true);
                var value = new SeasonCardCalculator().Calculate(player, 2026, [prior.Game], true);
                AnnualCards[CardId(player)] = new(CardId(player), 99, 100, new string('a', 64), Hash(value),
                    new(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), value);
            }
            var rows = new long[] { 1, 2, 4, 5 }.Select(player => Observation(player, 2027, 10, new(2026, 10, 23))).ToArray();
            var capture = new CardInputCapture("daily", 2027, Cutoff, Players, [10], [10],
                new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero), "complete", "accepted", false, "{}", rows,
                Players, "fixture-prefix-player-universe-v1");
            Snapshots[1] = new(1, new string('b', 64), capture);
            Snapshots[2] = new(2, new string('c', 64), capture);
            Publications[ReferenceId] = new(ReferenceId, "annual", 2026, null, 100, 99, "full",
                new string('d', 64), null, Players.Where(player => player != 4).Select(player => new CardPublicationEntry(player, CardId(player))).ToArray());
        }

        private static CardCapturedObservation Observation(long player, int year, long game, DateOnly date, bool prior = false)
        {
            var dnp = player == 2 && !prior;
            var periods = Enumerable.Range(1, 4).Select(scope =>
            {
                var stats = dnp ? new CardStats() : Stats(60, prior);
                if (!prior && player == 5 && scope == 1) stats = stats with { Fga = null };
                CardIssue[] issues = !prior && player == 5 && scope == 1 ? [new("source_field_warning", "fga", game, 1)] : [];
                return new CardPeriodInput((short)scope, true, !dnp, stats, Stats(3600, prior), issues);
            }).ToArray();
            return new(new(game, player, year, date, 7, 70, dnp ? CardParticipation.DidNotPlay : CardParticipation.Played,
                dnp ? null : true, periods), "{}");
        }

        private static CardStats Stats(int seconds, bool prior) => new()
        {
            SecondsPlayed = seconds, Fgm = prior ? 2 : 4, Fga = prior ? 4 : 6,
            Fg3m = 1, Fg3a = 2, Ftm = 1, Fta = 2, Orb = 0, Drb = 1, Trb = 1,
            Ast = 0, Stl = 0, Blk = 0, Tov = 0, Pf = 0, Pts = prior ? 6 : 10
        };

        private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)))).ToLowerInvariant();

        public Task<CardProfileInfo> EnsureProfileAsync(string kind, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); ProfileKinds.Add(kind); return Task.FromResult(new CardProfileInfo(200, kind, CardCalculationProfile.DailyVersion, new string('e', 64))); }
        public Task<StoredCardSnapshot> CaptureAsync(CardInputReadRequest request, CancellationToken cancellationToken = default)
        { CaptureCalls++; throw new InvalidOperationException("Frozen daily generation must not recapture live inputs."); }
        public Task<StoredCardSnapshot> LoadSnapshotAsync(long snapshotId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Snapshots[snapshotId]); }
        public Task<StoredSeasonCard> GetSeasonAsync(long cardId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(AnnualCards[cardId]); }
        public Task<StoredDailyState> CalculateDailyAsync(long snapshotId, long playerId, long? annualCardId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); CalculationCalls.Add((playerId, annualCardId));
            if (CalculationErrors.TryGetValue(playerId, out var error)) throw error;
            var snapshot = Snapshots[snapshotId];
            var old = States.Values.SingleOrDefault(state => state.SnapshotId == snapshotId && state.Value.PlayerId == playerId && state.AnnualCardId == annualCardId);
            if (old is not null) return Task.FromResult(old);
            var prior = annualCardId.HasValue ? AnnualCards[annualCardId.Value] : null;
            var value = new DailyStateCalculator().Calculate(playerId, snapshot.Capture.SeasonEndYear,
                snapshot.Capture.AsOfDateExclusive!.Value, snapshot.Capture.Rows.Select(row => row.Game), prior?.Value);
            if (TransformState is not null) value = TransformState(playerId, value);
            var dependency = prior is null ? "annual_reference_missing" : Hash(new { prior.CardId, prior.ResultHash });
            var state = new StoredDailyState(States.Count + 1, snapshotId, 200, annualCardId, dependency,
                snapshot.InputHash, Hash(value), snapshot.Capture.SourceCapturedAt, value);
            States.Add(state.StateId, state);
            return Task.FromResult(state);
        }
        public Task<StoredDailyState> GetDailyAsync(long stateId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(States[stateId]); }
        public Task<StoredSeasonCard> CalculateSeasonAsync(long snapshotId, long playerId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Daily generation called the annual calculator.");
        public Task<CardRunInfo> CreateRunAsync(CardRunRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var existing = Runs.Values.SingleOrDefault(run => run.Request.IdempotencyKey == request.IdempotencyKey);
            if (existing is not null)
            {
                if (existing.Request.SnapshotId != request.SnapshotId || existing.Request.ReferencePublicationId != request.ReferencePublicationId
                    || existing.Request.ParentRunId != request.ParentRunId || !existing.Request.PlayerIds.SequenceEqual(request.PlayerIds))
                    throw new InvalidOperationException("An existing daily idempotency key belongs to different frozen dependencies.");
                return Task.FromResult(existing.Info);
            }
            var parent = request.ParentRunId.HasValue ? Runs[request.ParentRunId.Value] : null;
            if (parent is not null && (parent.Request.SnapshotId != request.SnapshotId
                || parent.Request.ReferencePublicationId != request.ReferencePublicationId
                || !parent.Info.ExpectedPlayerIds.SequenceEqual(request.PlayerIds.Order())
                || parent.Info.Status is not ("partial" or "failed" or "interrupted" or "cancelled")))
                throw new ArgumentException("Retry must preserve frozen scope and exact annual dependencies.");
            var items = request.PlayerIds.Order().Select(player =>
            {
                var previous = parent?.Info.Items.Single(item => item.PlayerId == player);
                return previous?.Status == "succeeded" ? previous : new CardRunItemInfo(player, "queued", null, null, null);
            }).ToArray();
            var quality = Snapshots[request.SnapshotId].Capture.QualityStatus;
            var info = new CardRunInfo(Runs.Count + 1, "queued", quality == "blocked" ? "blocked_quality" : quality == "accepted" ? "ready" : "unknown",
                request.SnapshotId, request.PlayerIds.Order().ToArray(), items);
            Runs.Add(info.RunId, new(request, info)); return Task.FromResult(info);
        }
        public Task<CardRunInfo> GetRunAsync(long runId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Runs[runId].Info); }
        public Task SaveRunItemAsync(long runId, long playerId, string status, long? annualCardId = null, long? dailyStateId = null,
            string? errorCode = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = Runs[runId];
            var items = run.Info.Items.Select(item => item.PlayerId == playerId ? new CardRunItemInfo(playerId, status, annualCardId, dailyStateId, errorCode) : item).ToArray();
            Runs[runId] = run with { Info = run.Info with { Status = "running", Items = items } };
            if (status == "succeeded") AfterSuccessfulItem?.Invoke(playerId);
            return Task.CompletedTask;
        }
        public Task<CardRunInfo> CompleteRunAsync(long runId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = Runs[runId];
            if (run.Info.Items.Any(item => item.Status is "queued" or "running")) throw new InvalidOperationException("Incomplete daily target set.");
            var status = run.Info.Items.All(item => item.Status == "succeeded") ? "succeeded" : run.Info.Items.Any(item => item.Status == "succeeded") ? "partial" : "failed";
            var info = run.Info with { Status = status }; Runs[runId] = run with { Info = info }; return Task.FromResult(info);
        }
        public Task<CardPublicationInfo> PublishAsync(CardPublicationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); PublishCalls++;
            var key = request.SnapshotId + ":" + request.ReferencePublicationId + ":" + string.Join(",", request.Items.OrderBy(item => item.PlayerId).Select(item => item.DailyStateId));
            if (_dailyPublications.TryGetValue(key, out var old)) return Task.FromResult(Publications[old]);
            if (NextPublicationError is { } error) { NextPublicationError = null; throw error; }
            if (HeadPublicationId.HasValue && HeadPublicationId != request.ExpectedHeadPublicationId)
                throw new CardPublicationConflictException("Fixture daily exact head conflict.");
            var snapshot = Snapshots[request.SnapshotId];
            if (request.PublicationScope != "full" || !request.Items.Select(item => item.PlayerId).Order().SequenceEqual(snapshot.Capture.ExpectedPlayerIds!.Order()))
                throw new ArgumentException("Daily full publication lost its complete expected player universe.");
            var reference = Publications[request.ReferencePublicationId!.Value];
            foreach (var item in request.Items)
            {
                var state = States[item.DailyStateId!.Value];
                var expectedAnnual = reference.Items.SingleOrDefault(candidate => candidate.PlayerId == item.PlayerId)?.AnnualCardId;
                if (state.Value.PlayerId != item.PlayerId || state.SnapshotId != snapshot.SnapshotId || state.AnnualCardId != expectedAnnual)
                    throw new ArgumentException("Daily publication lost an exact player, snapshot or annual dependency.");
            }
            var publication = new CardPublicationInfo(1000 + _dailyPublications.Count, "daily", snapshot.Capture.SeasonEndYear,
                snapshot.Capture.AsOfDateExclusive, 200, snapshot.SnapshotId, "full", Hash(key), request.ReferencePublicationId, request.Items.ToArray());
            Publications.Add(publication.PublicationId, publication); _dailyPublications.Add(key, publication.PublicationId);
            PublishedRequests.Add(request); HeadPublicationId = publication.PublicationId; return Task.FromResult(publication);
        }
        public Task<CardPublicationInfo> GetPublicationAsync(long publicationId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Publications[publicationId]); }
        public Task<CardPublicationInfo?> GetHeadAsync(string kind, int seasonEndYear, DateOnly? asOfDateExclusive = null, bool current = false,
            string publicationScope = "full", CancellationToken cancellationToken = default)
        { HeadReads++; throw new InvalidOperationException("Daily generation must use its explicit annual publication, never latest."); }
    }
}
