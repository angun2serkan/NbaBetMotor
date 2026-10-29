using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;

internal static class SeasonCardGenerationVerification
{
    private static int _checks;

    public static async Task RunAsync()
    {
        _checks = 0;
        await VerifySuccessAndReplayAsync();
        await VerifyPreconditionsAsync();
        await VerifyPartialAndRetryAsync();
        await VerifyPublicationOutcomesAsync();
        await VerifyCancellationAndLeaseAsync();
        Console.WriteLine($"Season-card generation verification passed: {_checks} offline checks for frozen annual generation, quality outcomes, result reuse, partial retry, publication isolation, cancellation and lease ownership.");
    }

    private static async Task VerifySuccessAndReplayAsync()
    {
        var store = new Store();
        var lease = new Lease();
        var service = Service(store, lease);
        var request = new SeasonCardGenerationRequest(1, "success", Publish: true, OwningAnnualJobId: 700);
        var result = await service.GenerateAsync(request);
        Check(result.Run.Status == "succeeded" && result.SeasonEndYear == 2026
            && result.Run.ExpectedPlayerIds.SequenceEqual(Store.Players), "Generation lost its fixed annual season or expected player universe.");
        Check(result.CalculatedPlayers == 4 && result.ReusedPlayers == 0 && result.PublicationStatus == "published"
            && result.PublicationId == store.HeadPublicationId, "Successful complete generation did not publish one complete annual manifest.");
        Check(result.Run.Items.All(item => item.Status == "succeeded" && item.AnnualCardId.HasValue && item.DailyStateId is null)
            && store.PublishedRequests.Single().Items.Select(item => item.PlayerId).SequenceEqual(Store.Players),
            "Full publication omitted a target or mixed daily and annual result owners.");
        Check(store.Runs.Values.Single().Request.OwningAnnualJobId == 700
            && store.PublishedRequests.Single().OwningAnnualJobId == 700
            && store.PublishedRequests.Single().OwningAnnualRunId == result.Run.RunId,
            "Annual generation did not forward its owning UI job and exact successful run into atomic publication.");
        Check(store.Cards.Values.Single(card => card.Value.PlayerId == 2).Value.Status == "no_played_games"
            && store.Cards.Values.Single(card => card.Value.PlayerId == 3).Value.Status == "no_history",
            "Known nonappearance or absent history was treated as a technical calculation failure.");
        var nullable = store.Cards.Values.Single(card => card.Value.PlayerId == 4).Value;
        Check(nullable.Summary.Halves[CardScope.H1].Metrics["fga"].Total is null
            && nullable.Summary.Halves[CardScope.H1].Metrics["secondsPlayed"].Total == 120m
            && nullable.Issues.Any(issue => issue.Code == "source_field_warning"),
            "Generation hid nullable source evidence or erased independent valid fields.");
        Check(result.Quality.ReadyPlayers == 2 && result.Quality.NoHistoryPlayers == 1
            && result.Quality.NoPlayedGamesPlayers == 1 && result.Quality.PlayersWithIssues == 1
            && result.Quality.IssueCounts["source_field_warning"] == 1,
            "Annual quality summary mixed result status, missing history and source-issue counts.");
        var firstCards = store.Cards.Values.Select(card => (card.CardId, card.ResultHash)).OrderBy(card => card.CardId).ToArray();
        var replay = await service.GenerateAsync(request);
        Check(replay.Run.RunId == result.Run.RunId && replay.PublicationId == result.PublicationId
            && replay.CalculatedPlayers == 0 && replay.ReusedPlayers == 4 && store.CalculationCalls.Count == 4,
            "Terminal generation replay recalculated players or duplicated run/publication identity.");
        Check(firstCards.SequenceEqual(store.Cards.Values.Select(card => (card.CardId, card.ResultHash)).OrderBy(card => card.CardId))
            && store.CaptureCalls == 0 && lease.AcquiredYears.All(year => year == 2026) && lease.Disposals == 2,
            "Generation recaptured live canonical facts, changed frozen results or leaked its annual lease.");

        var stagedStore = new Store();
        var stagedService = Service(stagedStore, new Lease());
        var staged = await stagedService.GenerateAsync(new(1, "staged"));
        Check(staged.Run.Status == "succeeded" && staged.PublicationStatus == "not_requested"
            && staged.PublicationId is null && stagedStore.PublishCalls == 0,
            "A calculation-only request implicitly published its staged results.");
        await ThrowsAsync<InvalidOperationException>(() => stagedService.GenerateAsync(new(2, "staged")),
            "A generation idempotency key was reused for another frozen input snapshot.");
    }

    private static async Task VerifyPreconditionsAsync()
    {
        foreach (var mutate in new Func<CardInputCapture, CardInputCapture>[]
        {
            capture => capture with { Kind = "daily", AsOfDateExclusive = new(2026, 1, 2) },
            capture => capture with { AsOfDateExclusive = new(2026, 1, 2) },
            capture => capture with { IsSeasonClosed = false },
            capture => capture with { SourceCoverage = "partial" },
            capture => capture with { ExpectedGameIds = [2] },
            capture => capture with { GameIds = [], ExpectedGameIds = [] },
            capture => capture with { SeasonEndYear = 2027 },
            capture => capture with { SeasonEndYear = 2028 },
            capture => capture with { ExpectedPlayerIds = null, PlayerUniverseVersion = null },
            capture => capture with { PlayerUniverseVersion = " " },
            capture => capture with { ExpectedPlayerIds = [1, 2, 3] }
        })
        {
            var store = new Store();
            store.Snapshots[1] = store.Snapshots[1] with { Capture = mutate(store.Snapshots[1].Capture) };
            await ThrowsValidationAsync(() => Service(store, new Lease()).GenerateAsync(new(1, "invalid")),
                "Annual generation accepted an incompatible kind, incomplete source, unclosed season or unproven full player universe.");
            Check(store.CalculationCalls.Count == 0 && store.PublishCalls == 0,
                "Invalid generation scope performed calculation or publication work.");
        }
        foreach (var request in new SeasonCardGenerationRequest[]
        {
            new(0, "invalid"), new(1, " "), new(1, "invalid", ParentRunId: 0),
            new(1, "invalid", Publish: true, ExpectedHeadPublicationId: 0),
            new(1, "invalid", ExpectedHeadPublicationId: 900)
        })
        {
            var store = new Store();
            await ThrowsValidationAsync(() => Service(store, new Lease()).GenerateAsync(request),
                "Invalid generation scalar keys or publication-only options were accepted.");
            Check(store.Runs.Count == 0 && store.CalculationCalls.Count == 0,
                "Malformed generation request created a run or calculated results.");
        }
    }

    private static async Task VerifyPartialAndRetryAsync()
    {
        foreach (var error in new Exception[] { new ArgumentException("fixture"), new InvalidOperationException("fixture"), new ArithmeticException("fixture") })
        {
            var store = new Store { HeadPublicationId = 900 };
            store.CalculationErrors[2] = error;
            var lease = new Lease();
            var service = Service(store, lease);
            var partial = await service.GenerateAsync(new(1, "partial", Publish: true));
            Check(partial.Run.Status == "partial" && partial.Run.Items.Single(item => item.PlayerId == 2).Status == "failed"
                && partial.Run.Items.Single(item => item.PlayerId == 2).ErrorCode == "annual_calculation_failed",
                "An expected per-player calculation exception was not recorded as an explicit failed item.");
            Check(partial.Run.Items.Count(item => item.Status == "succeeded") == 3 && store.PublishCalls == 0
                && store.HeadPublicationId == 900 && lease.Disposals == 1,
                "Partial generation stopped later players, published a partial full manifest or lost the prior head.");
            var terminalReplay = await service.GenerateAsync(new(1, "partial", Publish: true));
            Check(terminalReplay.Run.RunId == partial.Run.RunId && terminalReplay.CalculatedPlayers == 0
                && terminalReplay.ReusedPlayers == 3 && terminalReplay.PublicationStatus == "incomplete"
                && store.CalculationCalls.Count == 4,
                "Replaying a terminal partial run silently retried failed items or attempted full publication.");
            store.CalculationErrors.Clear();
            var retry = await service.GenerateAsync(new(1, "retry", ParentRunId: partial.Run.RunId,
                Publish: true, ExpectedHeadPublicationId: 900));
            Check(retry.Run.Status == "succeeded" && retry.CalculatedPlayers == 1 && retry.ReusedPlayers == 3
                && retry.Run.ExpectedPlayerIds.SequenceEqual(Store.Players)
                && store.CalculationCalls.Count(player => player == 1) == 1
                && store.CalculationCalls.Count(player => player == 2) == 2,
                "Retry recalculated successful parent items or shrank the full frozen player universe.");
            Check(retry.PublicationStatus == "published" && store.HeadPublicationId == retry.PublicationId
                && (await store.GetRunAsync(partial.Run.RunId)).Status == "partial",
                "Successful retry failed to publish or rewrote the parent's terminal outcome.");
        }

        var failing = new Store();
        foreach (var player in Store.Players) failing.CalculationErrors[player] = new ArithmeticException("fixture");
        var failed = await Service(failing, new Lease()).GenerateAsync(new(1, "all-fail", Publish: true));
        Check(failed.Run.Status == "failed" && failed.Run.Items.All(item => item.ErrorCode == "annual_calculation_failed")
            && failing.PublishCalls == 0, "An entirely failed calculation run was reported successful or published.");
    }

    private static async Task VerifyPublicationOutcomesAsync()
    {
        var blockedStore = new Store();
        blockedStore.Snapshots[1] = blockedStore.Snapshots[1] with
        { Capture = blockedStore.Snapshots[1].Capture with { QualityStatus = "blocked" } };
        var blocked = await Service(blockedStore, new Lease()).GenerateAsync(new(1, "blocked", Publish: true));
        Check(blocked.Run.Status == "succeeded" && blocked.Run.ReadinessStatus == "blocked_quality"
            && blocked.PublicationStatus == "blocked_quality" && blocked.PublicationId is null && blockedStore.PublishCalls == 0,
            "Blocked source quality was silently accepted for publication or prevented auditable staged calculation.");

        var unknownStore = new Store();
        unknownStore.Snapshots[1] = unknownStore.Snapshots[1] with
        { Capture = unknownStore.Snapshots[1].Capture with { QualityStatus = "unknown" } };
        var unknown = await Service(unknownStore, new Lease()).GenerateAsync(new(1, "unknown", Publish: true));
        Check(unknown.Run.Status == "succeeded" && unknown.PublicationStatus == "unknown"
            && unknownStore.PublishCalls == 0, "Unknown source-quality acceptance was treated as publishable readiness.");

        var conflictStore = new Store { HeadPublicationId = 900 };
        var conflictService = Service(conflictStore, new Lease());
        var conflict = await conflictService.GenerateAsync(new(1, "conflict", Publish: true));
        Check(conflict.Run.Status == "succeeded" && conflict.PublicationStatus == "conflict"
            && conflict.PublicationId is null && conflictStore.HeadPublicationId == 900,
            "Publication compare-and-set conflict changed calculation success or overwrote the current annual head.");
        var corrected = await conflictService.GenerateAsync(new(1, "conflict", Publish: true, ExpectedHeadPublicationId: 900));
        Check(corrected.Run.RunId == conflict.Run.RunId && corrected.CalculatedPlayers == 0
            && corrected.ReusedPlayers == 4 && corrected.PublicationStatus == "published",
            "A completed run could not retry only its failed publication with explicit head confirmation.");

        var failingStore = new Store { NextPublicationError = new TimeoutException("sensitive storage fixture") };
        var failingService = Service(failingStore, new Lease());
        var failure = await failingService.GenerateAsync(new(1, "publish-fail", Publish: true));
        Check(failure.Run.Status == "succeeded" && failure.PublicationStatus == "failed"
            && failure.PublicationId is null && failure.PublicationErrorCode is not null
            && !failure.PublicationErrorCode.Contains("sensitive", StringComparison.Ordinal),
            "Publication failure rewrote the technical result or exposed exception details.");
        var recovered = await failingService.GenerateAsync(new(1, "publish-fail", Publish: true));
        Check(recovered.Run.RunId == failure.Run.RunId && recovered.CalculatedPlayers == 0
            && recovered.ReusedPlayers == 4 && recovered.PublicationStatus == "published",
            "Publication retry did not reuse the completed frozen results.");

        var cancelledStore = new Store { NextPublicationError = new OperationCanceledException("fixture publication cancellation") };
        var cancelledLease = new Lease();
        await ThrowsAsync<OperationCanceledException>(() => Service(cancelledStore, cancelledLease)
            .GenerateAsync(new(1, "publish-cancel", Publish: true)),
            "Publication cancellation was converted into an ordinary failed-publication response.");
        Check(cancelledStore.Runs.Values.Single().Info.Status == "succeeded"
            && cancelledStore.HeadPublicationId is null && cancelledLease.Disposals == 1,
            "Publication cancellation rewrote completed calculation or leaked annual producer ownership.");
    }

    private static async Task VerifyCancellationAndLeaseAsync()
    {
        using var alreadyCancelled = new CancellationTokenSource();
        alreadyCancelled.Cancel();
        var beforeStore = new Store();
        await ThrowsAsync<OperationCanceledException>(() => Service(beforeStore, new Lease())
            .GenerateAsync(new(1, "cancel-before", Publish: true), alreadyCancelled.Token), "Pre-cancelled generation was swallowed.");
        Check(beforeStore.CalculationCalls.Count == 0 && beforeStore.PublishCalls == 0,
            "Pre-cancelled generation performed calculation or publication work.");

        using var midCancel = new CancellationTokenSource();
        var midStore = new Store { AfterSuccessfulItem = player => { if (player == 1) midCancel.Cancel(); } };
        var midLease = new Lease();
        await ThrowsAsync<OperationCanceledException>(() => Service(midStore, midLease)
            .GenerateAsync(new(1, "cancel-mid", Publish: true), midCancel.Token), "Cancellation between target players was converted to a technical item failure.");
        var interrupted = midStore.Runs.Values.Single().Info;
        Check(interrupted.Items.Single(item => item.PlayerId == 1).Status == "succeeded"
            && interrupted.Items.Where(item => item.PlayerId != 1).All(item => item.Status != "succeeded" && item.ErrorCode is null)
            && midStore.PublishCalls == 0 && midLease.Disposals == 1,
            "Mid-run cancellation invented remaining outcomes, published an incomplete set or leaked the lease.");
        midStore.AfterSuccessfulItem = null;
        var resumed = await Service(midStore, midLease).GenerateAsync(new(1, "cancel-mid", Publish: true));
        Check(resumed.Run.RunId == interrupted.RunId && resumed.Run.Status == "succeeded"
            && resumed.CalculatedPlayers == 3 && resumed.ReusedPlayers == 1
            && midStore.CalculationCalls.Count(player => player == 1) == 1
            && resumed.Run.Items.All(item => item.Status == "succeeded" && item.AnnualCardId.HasValue),
            "Same-key cancellation resume duplicated the run, recalculated committed success or lost remaining targets.");
        Check(resumed.PublicationStatus == "published" && midStore.PublishedRequests.Count == 1
            && midStore.HeadPublicationId == resumed.PublicationId && midLease.Disposals == 2,
            "Same-key cancellation resume failed its one complete publication or leaked reacquired ownership.");

        var busyStore = new Store();
        var busy = new Lease { Busy = true };
        await ThrowsAsync<InvalidOperationException>(() => Service(busyStore, busy)
            .GenerateAsync(new(1, "busy")), "Generation proceeded without acquiring the annual lease.");
        Check(busyStore.CalculationCalls.Count == 0 && busyStore.Runs.Count == 0 && busy.Disposals == 0,
            "Failed lease acquisition created work or disposed another owner's lease.");

        var fatalStore = new Store();
        fatalStore.CalculationErrors[1] = new IOException("fixture unexpected storage failure");
        var fatalLease = new Lease();
        await ThrowsAsync<IOException>(() => Service(fatalStore, fatalLease).GenerateAsync(new(1, "fatal")),
            "An unexpected storage failure was mislabeled as an ordinary player calculation error.");
        Check(fatalStore.PublishCalls == 0 && fatalLease.Disposals == 1,
            "Fatal generation failure published results or leaked its lease.");
    }

    private static SeasonCardGenerationService Service(Store store, Lease lease) => new(store, lease, new FixedClock());

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 10, 28, 0, 0, 0, TimeSpan.Zero);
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
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) { _checks++; return; }
        throw new InvalidOperationException(message);
    }

    private sealed class Lease : ISeasonCardGenerationLease
    {
        public bool Busy { get; set; }
        public int Disposals { get; private set; }
        public List<int> AcquiredYears { get; } = [];
        public Task<IAsyncDisposable?> TryAcquireAsync(int year, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Busy) return Task.FromResult<IAsyncDisposable?>(null);
            Busy = true; AcquiredYears.Add(year);
            return Task.FromResult<IAsyncDisposable?>(new Handle(this));
        }
        private sealed class Handle(Lease owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            { owner.Busy = false; owner.Disposals++; return ValueTask.CompletedTask; }
        }
    }

    private sealed class Store : ICardPersistenceStore
    {
        internal static readonly long[] Players = [1, 2, 3, 4];
        public sealed record RunState(CardRunRequest Request, CardRunInfo Info);
        public Dictionary<long, StoredCardSnapshot> Snapshots { get; } = [];
        public Dictionary<long, StoredSeasonCard> Cards { get; } = [];
        public Dictionary<long, RunState> Runs { get; } = [];
        public Dictionary<long, Exception> CalculationErrors { get; } = [];
        public List<long> CalculationCalls { get; } = [];
        public List<CardPublicationRequest> PublishedRequests { get; } = [];
        public int CaptureCalls { get; private set; }
        public int PublishCalls { get; private set; }
        public long? HeadPublicationId { get; set; }
        public Exception? NextPublicationError { get; set; }
        public Action<long>? AfterSuccessfulItem { get; set; }
        private readonly Dictionary<string, CardPublicationInfo> _publications = [];

        public Store()
        {
            var rows = new[] { Observation(1), Observation(2), Observation(4) };
            var capture = new CardInputCapture("annual", 2026, null, Array.AsReadOnly(Players.ToArray()), [1], [1],
                new(2026, 10, 28, 0, 0, 0, TimeSpan.Zero), "complete", "accepted", true, "{}", rows,
                Array.AsReadOnly(Players.ToArray()), "fixture-universe-v1");
            Snapshots[1] = new(1, new string('a', 64), capture);
            Snapshots[2] = new(2, new string('b', 64), capture);
        }

        private static CardCapturedObservation Observation(long player)
        {
            var participation = player == 2 ? CardParticipation.DidNotPlay : CardParticipation.Played;
            var periods = Enumerable.Range(1, 4).Select(scope =>
            {
                var stats = player == 2 ? new CardStats() : Stats(60);
                if (player == 4 && scope == 1) stats = stats with { Fga = null };
                var issues = player == 4 && scope == 1 ? new[] { new CardIssue("source_field_warning", "fga", 1, 1) } : [];
                return new CardPeriodInput((short)scope, true, player == 2 ? false : true, stats, Stats(3600), issues);
            }).ToArray();
            return new(new(1, player, 2026, new(2026, 1, 1), 7, 70, participation,
                player == 2 ? null : true, periods), "{}");
        }

        private static CardStats Stats(int seconds) => new()
        {
            SecondsPlayed = seconds, Fgm = 1, Fga = 2, Fg3m = 0, Fg3a = 1, Ftm = 0, Fta = 0,
            Orb = 0, Drb = 0, Trb = 0, Ast = 0, Stl = 0, Blk = 0, Tov = 0, Pf = 0, Pts = 2
        };

        public Task<CardProfileInfo> EnsureProfileAsync(string kind, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CardProfileInfo(100, kind, CardCalculationProfile.SeasonVersion, new string('c', 64)));
        public Task<StoredCardSnapshot> CaptureAsync(CardInputReadRequest request, CancellationToken cancellationToken = default)
        { CaptureCalls++; throw new InvalidOperationException("Frozen generation must not recapture sources."); }
        public Task<StoredCardSnapshot> LoadSnapshotAsync(long snapshotId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Snapshots[snapshotId]); }

        public Task<StoredSeasonCard> CalculateSeasonAsync(long snapshotId, long playerId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); CalculationCalls.Add(playerId);
            if (CalculationErrors.TryGetValue(playerId, out var error)) throw error;
            var old = Cards.Values.SingleOrDefault(card => card.SnapshotId == snapshotId && card.Value.PlayerId == playerId);
            if (old is not null) return Task.FromResult(old);
            var snapshot = Snapshots[snapshotId];
            var value = new SeasonCardCalculator().Calculate(playerId, snapshot.Capture.SeasonEndYear,
                snapshot.Capture.Rows.Select(row => row.Game), snapshot.Capture.IsSeasonClosed);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)))).ToLowerInvariant();
            var card = new StoredSeasonCard(Cards.Count + 1, snapshotId, 100, snapshot.InputHash, hash,
                snapshot.Capture.SourceCapturedAt, value);
            Cards.Add(card.CardId, card); return Task.FromResult(card);
        }
        public Task<StoredSeasonCard> GetSeasonAsync(long cardId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Cards[cardId]); }

        public Task<CardRunInfo> CreateRunAsync(CardRunRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var existing = Runs.Values.SingleOrDefault(run => run.Request.IdempotencyKey == request.IdempotencyKey);
            if (existing is not null)
            {
                if (existing.Request.SnapshotId != request.SnapshotId || existing.Request.ParentRunId != request.ParentRunId
                    || !existing.Request.PlayerIds.SequenceEqual(request.PlayerIds))
                    throw new InvalidOperationException("Changed generation request for an existing key.");
                return Task.FromResult(existing.Info);
            }
            var parent = request.ParentRunId.HasValue ? Runs[request.ParentRunId.Value] : null;
            var items = request.PlayerIds.Order().Select(player =>
            {
                var old = parent?.Info.Items.Single(item => item.PlayerId == player);
                return old?.Status == "succeeded" ? old : new(player, "queued", null, null, null);
            }).ToArray();
            var quality = Snapshots[request.SnapshotId].Capture.QualityStatus;
            var readiness = quality == "blocked" ? "blocked_quality" : quality == "accepted" ? "ready" : "unknown";
            var info = new CardRunInfo(Runs.Count + 1, "queued", readiness, request.SnapshotId,
                Array.AsReadOnly(request.PlayerIds.Order().ToArray()), Array.AsReadOnly(items));
            Runs.Add(info.RunId, new(request, info)); return Task.FromResult(info);
        }
        public Task<CardRunInfo> GetRunAsync(long runId, CancellationToken cancellationToken = default)
        { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult(Runs[runId].Info); }
        public Task SaveRunItemAsync(long runId, long playerId, string status, long? annualCardId = null,
            long? dailyStateId = null, string? errorCode = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = Runs[runId];
            var items = run.Info.Items.Select(item => item.PlayerId == playerId
                ? new CardRunItemInfo(playerId, status, annualCardId, dailyStateId, errorCode) : item).ToArray();
            Runs[runId] = run with { Info = run.Info with { Status = "running", Items = Array.AsReadOnly(items) } };
            if (status == "succeeded") AfterSuccessfulItem?.Invoke(playerId);
            return Task.CompletedTask;
        }
        public Task<CardRunInfo> CompleteRunAsync(long runId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = Runs[runId];
            if (run.Info.Items.Any(item => item.Status is "queued" or "running")) throw new InvalidOperationException("Incomplete expected item set.");
            var status = run.Info.Items.All(item => item.Status == "succeeded") ? "succeeded"
                : run.Info.Items.Any(item => item.Status == "succeeded") ? "partial" : "failed";
            var completed = run.Info with { Status = status };
            Runs[runId] = run with { Info = completed }; return Task.FromResult(completed);
        }
        public Task<CardPublicationInfo> PublishAsync(CardPublicationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); PublishCalls++;
            var key = request.SnapshotId + ":" + string.Join(",", request.Items.OrderBy(item => item.PlayerId).Select(item => item.AnnualCardId));
            if (_publications.TryGetValue(key, out var existing)) return Task.FromResult(existing);
            if (NextPublicationError is { } error) { NextPublicationError = null; throw error; }
            if (HeadPublicationId.HasValue && request.ExpectedHeadPublicationId != HeadPublicationId)
                throw new CardPublicationConflictException("Fixture exact head conflict.");
            var capture = Snapshots[request.SnapshotId].Capture;
            if (request.PublicationScope != "full" || !request.Items.Select(item => item.PlayerId).Order().SequenceEqual(capture.ExpectedPlayerIds!.Order()))
                throw new ArgumentException("Fixture full publication lost the player universe.");
            var publication = new CardPublicationInfo(1000 + _publications.Count, "annual", capture.SeasonEndYear,
                null, 100, request.SnapshotId, "full", new string('d', 64), null, Array.AsReadOnly(request.Items.ToArray()));
            _publications.Add(key, publication); PublishedRequests.Add(request); HeadPublicationId = publication.PublicationId;
            return Task.FromResult(publication);
        }
        public Task<CardPublicationInfo> GetPublicationAsync(long publicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_publications.Values.Single(publication => publication.PublicationId == publicationId));
        public Task<CardPublicationInfo?> GetHeadAsync(string kind, int seasonEndYear, DateOnly? asOfDateExclusive = null,
            bool current = false, string publicationScope = "full", CancellationToken cancellationToken = default) =>
            Task.FromResult(_publications.Values.SingleOrDefault(publication => publication.PublicationId == HeadPublicationId));
        public Task<StoredDailyState> CalculateDailyAsync(long snapshotId, long playerId, long? annualCardId = null,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("Annual generation called daily calculation.");
        public Task<StoredDailyState> GetDailyAsync(long stateId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Annual generation read a daily result.");
    }
}
