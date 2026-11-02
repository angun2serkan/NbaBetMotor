using System.Text.Json;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;

internal static class HistoricalTimelineVerification
{
    private static int _checks;

    public static void Run()
    {
        _checks = 0;
        VerifyChronologicalParity();
        VerifyDirectMidSeasonAndSkippedDates();
        VerifyFutureAmbiguityAndRejectedAdvance();
        VerifyInactiveTradeDayRecoveryAndWindows();
        VerifyFractionalMinuteOrder();
        VerifyFullReviewExclusion();
        Console.WriteLine($"Historical timeline verification passed: {_checks} offline checks for exact daily parity, separate roster/played windows, nullable statistics, priors, stints, strict cutoffs and cumulative processing.");
    }

    private static void VerifyChronologicalParity()
    {
        var input = Input();
        var timeline = new HistoricalPlayerDayTimeline(input);
        var baseline = new HistoricalPlayerDayCalculator();
        foreach (var day in input.Source.Games.Select(game => game.GameDate).Distinct().Order())
        {
            var actual = timeline.AdvanceTo(day);
            Equal(actual, baseline.Calculate(input, day), $"Incremental state differs on {day:yyyy-MM-dd}.");
            Check(timeline.ProcessedObservationCount == input.Observations.Count(game => game.GameDate < day),
                "An observation was processed twice or the target/future day entered the history.");
            Check(ReferenceEquals(actual, timeline.AdvanceTo(day)), "The same day must reuse its immutable calculation.");
        }
        var final = timeline.AdvanceTo(input.Source.Games.Max(game => game.GameDate));
        var primary = final.Players.Single(player => player.PlayerId == 1).Value;
        Check(primary.SeasonToDate.GamesObserved > 20 && primary.SeasonToDate.GamesPlayed > 20,
            "Parity fixture must exceed both rolling buffers.");
        Check(!primary.Windows[20].PlayedGameIds.SequenceEqual(primary.Windows[20].RosterGameIds),
            "Played windows incorrectly reused the roster window.");
        Check(primary.TeamStints.Count >= 3 && primary.Issues.Any(issue => issue.Code == "nonappearance_conflict")
            && primary.Issues.Any(issue => issue.Code == "player_count_exceeds_team_count"),
            "Parity fixture did not cover cumulative stints and issues beyond the bounded windows.");
        Check(final.Players.Single(player => player.PlayerId == 3).Value.Status == "empty_current_season",
            "A dormant annual-reference player must retain empty target-season counts.");
        Check(final.Players.Single(player => player.PlayerId == 4).Value.Status == "no_usable_history",
            "An excluded-only newcomer must join the universe without entering numeric buffers.");
        Check(final.Players.Single(player => player.PlayerId == 2).Value.ReferenceStatus == "annual_reference_missing",
            "A current-season newcomer must retain a missing annual reference.");
        Reject(() => timeline.AdvanceTo(input.Source.Games.Min(game => game.GameDate)),
            "A timeline must reject moving backward.");
        Reject(() => new HistoricalPlayerDayTimeline(input).AdvanceTo(new DateOnly(2024, 9, 30)),
            "A timeline must reject a day outside its frozen match calendar.");
    }

    private static void VerifyDirectMidSeasonAndSkippedDates()
    {
        var input = Input();
        var baseline = new HistoricalPlayerDayCalculator();
        var dates = input.Source.Games.Select(game => game.GameDate).Distinct().Order().ToArray();
        var direct = new HistoricalPlayerDayTimeline(input);
        Equal(direct.AdvanceTo(dates[90]), baseline.Calculate(input, dates[90]),
            "Starting mid-season must consume the complete earlier prefix once.");
        foreach (var index in new[] { 93, 101, 127 })
            Equal(direct.AdvanceTo(dates[index]), baseline.Calculate(input, dates[index]),
                "Skipping requested days must not skip earlier game observations.");
        var early = new HistoricalPlayerDayTimeline(input).AdvanceTo(dates[9]);
        Check(!early.Players.Any(player => player.PlayerId is 2 or 4),
            "A future roster or the current day's excluded roster leaked into an early universe.");
        var afterExcluded = new HistoricalPlayerDayTimeline(input).AdvanceTo(dates[10]);
        Check(afterExcluded.Players.Any(player => player.PlayerId == 4),
            "An earlier excluded roster must introduce a known player identity.");
        Check(afterExcluded.Players.Single(player => player.PlayerId == 1).Value.Coverage is
            { SeasonGameCount: 10, ExcludedSeasonGameCount: 1 }, "Coverage must use only past source games.");
    }

    private static void VerifyFutureAmbiguityAndRejectedAdvance()
    {
        var input = Input();
        var duplicateDate = input.Source.Games[50].GameDate;
        var duplicate = Game(9_999, 1, duplicateDate, 5);
        var games = input.Source.Games.Append(new(duplicate.GameId, duplicateDate, false,
            Array.AsReadOnly(new long[] { 1 }), new string('d', 64))).ToArray();
        var observations = input.Observations.Append(duplicate).ToArray();
        input = input with { Source = input.Source with { ObservationCount = observations.Length, Games = games },
            Observations = observations };
        var timeline = new HistoricalPlayerDayTimeline(input);
        var early = timeline.AdvanceTo(duplicateDate);
        Equal(early, new HistoricalPlayerDayCalculator().Calculate(input, duplicateDate),
            "A future same-date ambiguity must not invalidate the earlier cutoff.");
        var processed = timeline.ProcessedObservationCount;
        Reject(() => timeline.AdvanceTo(duplicateDate.AddDays(1)),
            "A same-date roster ambiguity must be rejected before assigning recency ranks.");
        Check(timeline.ProcessedObservationCount == processed && ReferenceEquals(early, timeline.AdvanceTo(duplicateDate)),
            "A rejected ambiguous advance must leave the last completed calculation intact.");
        Reject(() => new HistoricalPlayerDayCalculator().Calculate(input, duplicateDate.AddDays(1)),
            "The independent daily path must reject the same ambiguous prefix.");
    }

    private static void VerifyFractionalMinuteOrder()
    {
        // A compact deterministic search covers decimal contributions where order matters. The
        // expected value deliberately uses the original newest-first engine, with no tolerance.
        var games = Enumerable.Range(0, 75).Select(index => Game(index + 10_000, 1,
            new DateOnly(2024, 1, 1).AddDays(index), 5) with
        {
            Periods = Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope, true, true,
                Stats((index * 67 + scope * 23) % 700 + 1), Stats(3_000))).ToArray()
        }).ToArray();
        var catalogue = games.Select(game => new HistoricalSourceGame(game.GameId, game.GameDate, false,
            Array.AsReadOnly(new long[] { 1 }), new string('e', 64))).ToArray();
        var input = Input() with
        {
            Source = new(71, 2024, 81, new string('a', 64), games.Length,
                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, catalogue),
            Observations = games
        };
        var timeline = new HistoricalPlayerDayTimeline(input);
        foreach (var day in catalogue.Select(game => game.GameDate))
            Equal(timeline.AdvanceTo(day), new HistoricalPlayerDayCalculator().Calculate(input, day),
                "Fractional-minute totals must exactly preserve canonical decimal addition order.");
    }

    private static void VerifyInactiveTradeDayRecoveryAndWindows()
    {
        // The first 102 cutoffs end on 2025-02-05. The two inactive rows enter
        // history on cutoff 103 (2025-02-06), exactly where the real pilot stopped.
        var start = new DateOnly(2024, 10, 27);
        var tradeDate = new DateOnly(2025, 2, 5);
        var observations = Enumerable.Range(0, 150).Select(index => Game(100 + index, 1,
            start.AddDays(index), 5) with { SeasonEndYear = 2025 }).ToList();
        var inactive = new CardGameInput(3199, 1, 2025, tradeDate, 11, 90, CardParticipation.Inactive,
            null, Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope,
                false, null, new(), Issues: new[] { new CardIssue("player_basic_unavailable",
                    GameId: 3199, ScopeNo: (short)scope) })).ToArray());
        observations[101] = inactive;
        var other = inactive with
        {
            GameId = 3206, FranchiseId = 22, TeamSeasonId = 89,
            Periods = inactive.Periods.Select(period => period with
            { Issues = period.Issues.Select(issue => issue with { GameId = 3206 }).ToArray() }).ToArray()
        };
        observations.Add(other);
        var catalogue = observations.Select(game => new HistoricalSourceGame(game.GameId, game.GameDate,
            false, new long[] { 1 }, new string('e', 64))).ToArray();
        var prior = new SeasonCardCalculator().Calculate(1, 2024,
            [Game(10, 1, new DateOnly(2024, 1, 1), 5)], true);
        var input = new HistoricalCalculationInput(new(71, 2025, 81, new string('a', 64), observations.Count,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, catalogue), 91, new string('9', 64),
            new[] { new HistoricalAnnualReference(1, 11, new string('b', 64), prior) }, observations);
        var original = JsonSerializer.Serialize(input);
        var dates = catalogue.Select(game => game.GameDate).Distinct().Order().ToArray();
        Check(dates[101] == tradeDate && dates[102] == tradeDate.AddDays(1),
            "The trade-day regression must reproduce the 102-ready/103rd-cutoff boundary.");
        var timeline = new HistoricalPlayerDayTimeline(input);
        var baseline = new HistoricalPlayerDayCalculator();
        var legacy = new HistoricalPlayerDayTimeline(input, CardCalculationProfile.LegacyDailyVersion);
        HistoricalCalculatedDay? lastLegacy = null;
        for (var index = 0; index < dates.Length; index++)
        {
            var day = dates[index];
            var result = timeline.AdvanceTo(day);
            Equal(result, baseline.Calculate(input, day),
                "Inactive trade-day processing lost exact standalone/timeline parity around a rolling-buffer boundary.");
            Check(timeline.ProcessedObservationCount == observations.Count(game => game.GameDate < day),
                "A same-date inactive row was skipped, counted twice or admitted at its own cutoff.");
            var player = result.Players.Single().Value;
            if (index <= 101)
            {
                lastLegacy = legacy.AdvanceTo(day);
                var oldValue = lastLegacy.Players.Single().Value;
                Check(JsonSerializer.Serialize(player with { ProfileVersion = oldValue.ProfileVersion })
                        == JsonSerializer.Serialize(oldValue),
                    "The corrected profile changed numeric or evidence results in the 102 previously valid cutoffs.");
            }
            else
            {
                Check(player.TeamStints.Count == 0
                    && player.Issues.Any(issue => issue.Code == "same_date_inactive_rosters_equivalent")
                    && player.Issues.Any(issue => issue.Code == "team_stints_unavailable_same_date"),
                    "Unavailable trade-day chronology must remain explicit after inactive rows leave every rolling buffer.");
                Check(player.SeasonToDate.GamesObserved == index + 1
                    && player.SeasonToDate.GamesPlayed == index - 1,
                    "Incremental season totals must preserve both inactive observations without increasing games played.");
            }
        }
        var processed = legacy.ProcessedObservationCount;
        Reject(() => legacy.AdvanceTo(dates[102]),
            "The existing frozen v2 profile must retain its original trade-day rejection.");
        Check(legacy.ProcessedObservationCount == processed
            && ReferenceEquals(lastLegacy, legacy.AdvanceTo(dates[101])),
            "A rejected legacy trade-day advance must preserve its completed checkpoint and cumulative state.");
        Reject(() => baseline.Calculate(input, dates[102], CardCalculationProfile.LegacyDailyVersion),
            "The legacy independent calculator must not silently use the corrected timeline policy.");
        var retry = new HistoricalPlayerDayTimeline(input);
        Equal(retry.AdvanceTo(dates[102]), baseline.Calculate(input, dates[102]),
            "A corrected timeline reconstructed directly at cutoff 103 must consume both trade-day observations.");
        Equal(retry.AdvanceTo(dates[^1]), baseline.Calculate(input, dates[^1]),
            "Skipping requested cutoffs must not lose the accepted trade-day warning or season counts.");
        var reversed = input with { Observations = input.Observations.Reverse().ToArray(),
            Source = input.Source with { Games = input.Source.Games.Reverse().ToArray() } };
        Equal(new HistoricalPlayerDayTimeline(reversed).AdvanceTo(dates[^1]), baseline.Calculate(input, dates[^1]),
            "Caller enumeration order altered the corrected trade-day calculation.");
        Check(original == JsonSerializer.Serialize(input),
            "Trade-day reconstruction or legacy comparison mutated frozen source/reference inputs.");

        // A group can contain more than two equivalent roster observations. Pairwise
        // accumulation must retain every identity and preserve the warning after buffers expire.
        var third = other with
        {
            GameId = 3207, FranchiseId = 23, TeamSeasonId = 91,
            Periods = other.Periods.Select(period => period with
            { Issues = period.Issues.Select(issue => issue with { GameId = 3207 }).ToArray() }).ToArray()
        };
        var triple = input with
        {
            Observations = input.Observations.Append(third).ToArray(),
            Source = input.Source with
            {
                ObservationCount = input.Source.ObservationCount + 1,
                Games = input.Source.Games.Append(new(third.GameId, tradeDate, false,
                    new long[] { 1 }, new string('e', 64))).ToArray()
            }
        };
        var tripleTimeline = new HistoricalPlayerDayTimeline(triple);
        Equal(tripleTimeline.AdvanceTo(dates[102]), baseline.Calculate(triple, dates[102]),
            "A three-member inactive group lost canonical membership or cumulative parity at the first affected cutoff.");
        var tripleFinal = tripleTimeline.AdvanceTo(dates[^1]);
        Equal(tripleFinal, baseline.Calculate(triple, dates[^1]),
            "A three-member inactive group changed results after leaving all roster buffers.");
        Check(tripleFinal.Players.Single().Value.TeamStints.Count == 0
            && tripleFinal.Players.Single().Value.Issues
                .Where(issue => issue.Code == "same_date_inactive_rosters_equivalent")
                .Select(issue => issue.GameId).Order().SequenceEqual(new long?[] { 3199, 3206, 3207 }),
            "Equivalent-group identity evidence or unavailable team chronology was lost for a third inactive record.");

        // Rejecting an unsafe group must happen before either member mutates the
        // timeline, so a completed earlier result stays reusable.
        var unsafeOther = other with { Periods = other.Periods.Select((period, index) => index == 0
            ? period with { Stats = new CardStats { SecondsPlayed = 1 } } : period).ToArray() };
        var unsafeInput = input with
        { Observations = input.Observations.Select(game => game.GameId == other.GameId ? unsafeOther : game).ToArray() };
        var unsafeTimeline = new HistoricalPlayerDayTimeline(unsafeInput);
        var early = unsafeTimeline.AdvanceTo(tradeDate);
        var beforeCount = unsafeTimeline.ProcessedObservationCount;
        Reject(() => unsafeTimeline.AdvanceTo(tradeDate.AddDays(1)),
            "A positive raw statistic hidden by incomplete coverage must not pass inactive equivalence.");
        Check(unsafeTimeline.ProcessedObservationCount == beforeCount
            && ReferenceEquals(early, unsafeTimeline.AdvanceTo(tradeDate)),
            "Rejecting a contradictory inactive group changed already-completed incremental state.");
    }

    private static HistoricalCalculationInput Input()
    {
        var observations = new List<CardGameInput>();
        var catalogue = new List<HistoricalSourceGame>();
        for (var index = 0; index < 128; index++)
        {
            var date = new DateOnly(2023, 10, 20).AddDays(index);
            var excluded = index % 17 == 9;
            var roster = new List<long> { 1 };
            if (index > 30) roster.Add(2);
            if (index == 9) roster.Add(4);
            var id = 100 + index;
            catalogue.Add(new(id, date, excluded, roster.AsReadOnly(), new string('f', 64)));
            if (!excluded)
                observations.AddRange(roster.Select(player => Game(id, player, date, index)));
        }
        var prior = new SeasonCardCalculator().Calculate(1, 2023,
            [Game(10, 1, new DateOnly(2023, 1, 1), 5) with { SeasonEndYear = 2023 }], true);
        var dormant = new SeasonCardCalculator().Calculate(3, 2023, [], true);
        var references = new[] { new HistoricalAnnualReference(1, 11, new string('b', 64), prior),
            new HistoricalAnnualReference(3, 13, new string('c', 64), dormant) };
        return new(new(71, 2024, 81, new string('a', 64), observations.Count,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, catalogue.AsReadOnly()), 91,
            new string('9', 64), Array.AsReadOnly(references), observations.AsReadOnly());
    }

    private static void VerifyFullReviewExclusion()
    {
        var legacy = Input();
        var input = legacy with
        {
            Source = legacy.Source with
            {
                ExclusionPolicy = "exclude_review_games_v2",
                Games = legacy.Source.Games.Select(game => game.IsExcluded
                    ? game with { RosterPlayerIds = Array.Empty<long>() } : game).ToArray()
            }
        };
        var timeline = new HistoricalPlayerDayTimeline(input);
        var calculator = new HistoricalPlayerDayCalculator();
        var excludedIds = input.Source.Games.Where(game => game.IsExcluded).Select(game => game.GameId).ToHashSet();
        foreach (var day in input.Source.Games.Select(game => game.GameDate).Distinct().Order())
        {
            var direct = calculator.Calculate(input, day);
            Equal(timeline.AdvanceTo(day), direct, "Full exclusion changed standalone/incremental parity.");
            var prefix = input.Source.Games.Where(game => game.GameDate < day).ToArray();
            var excludedCount = prefix.Count(game => game.IsExcluded);
            Check(direct.Players.All(player => player.PlayerId != 4),
                "An excluded-only player's identity entered the complete-exclusion universe.");
            Check(direct.Players.All(player => player.Value.Coverage is { ReviewPolicy: "exclude_review_games_v2", ExcludedPlayerGames: 0 }
                && player.Value.Coverage.ExcludedPlayerGameIds.Count == 0
                && player.Value.Coverage.SeasonGameCount == prefix.Length
                && player.Value.Coverage.ExcludedSeasonGameCount == excludedCount),
                "Full exclusion attributed an ignored roster or used a target/future exclusion in coverage.");
            Check(direct.Players.All(player => player.Value.Issues.Any(issue => issue.Code == "full_review_games_excluded") == (excludedCount > 0)),
                "The unknown excluded-roster warning must depend only on the strict past prefix.");
            foreach (var player in direct.Players)
            foreach (var window in player.Value.Windows.Values)
                Check(!window.PlayedGameIds.Any(excludedIds.Contains) && !window.RosterGameIds.Any(excludedIds.Contains),
                    "A fully excluded game entered a 5/10/20 played or roster window.");
            foreach (var player in direct.Players)
            {
                var previous = calculator.Calculate(legacy, day).Players.Single(value => value.PlayerId == player.PlayerId).Value;
                Check(JsonSerializer.Serialize(player.Value.SeasonToDate) == JsonSerializer.Serialize(previous.SeasonToDate)
                    && JsonSerializer.Serialize(player.Value.Windows) == JsonSerializer.Serialize(previous.Windows),
                    "Removing excluded identity evidence altered usable numeric statistics.");
            }
        }
        var first = calculator.Calculate(input, input.Source.Games.Min(game => game.GameDate));
        Check(first.Players.Select(player => player.PlayerId).SequenceEqual(new long[] { 1, 3 })
            && first.Players.All(player => player.Value.Status == "empty_current_season"),
            "The full-exclusion opening day must still bootstrap from the previous annual publication.");
        var excludedGame = input.Source.Games.First(game => game.IsExcluded);
        var invalidExcluded = input with { Source = input.Source with { Games = input.Source.Games.Select(game => game.GameId == excludedGame.GameId
            ? game with { RosterPlayerIds = new long[] { 4 } } : game).ToArray() } };
        Reject(() => calculator.Calculate(invalidExcluded, input.Source.Games[10].GameDate),
            "A v2 excluded catalogue row must never carry even a known player identity.");
        var includedGame = input.Source.Games.First(game => !game.IsExcluded);
        var invalidIncluded = input with { Source = input.Source with { Games = input.Source.Games.Select(game => game.GameId == includedGame.GameId
            ? game with { RosterPlayerIds = Array.Empty<long>() } : game).ToArray() } };
        Reject(() => new HistoricalPlayerDayTimeline(invalidIncluded),
            "Full exclusion must not allow an included game with a missing roster.");
    }

    private static CardGameInput Game(long id, long player, DateOnly date, int variant)
    {
        var participation = (variant % 11) switch
        {
            0 => CardParticipation.Unknown,
            1 or 4 => CardParticipation.DidNotPlay,
            2 => CardParticipation.Inactive,
            3 => CardParticipation.DidNotDress,
            _ => CardParticipation.Played
        };
        var played = participation == CardParticipation.Played;
        var periods = new List<CardPeriodInput>();
        for (short scope = 1; scope <= 4; scope++)
        {
            if (variant % 19 == 0 && scope == 2) continue;
            var seconds = (variant * 37 + scope * 19) % 721;
            var stats = !played && variant % 11 != 4 ? new CardStats() : Stats(seconds);
            if (variant % 13 == 0 && scope == 1) stats = stats with { Fga = null };
            if (variant % 23 == 0 && scope == 3) stats = stats with { Pf = -1 };
            CardStats? team = variant % 7 == 0 ? null : Stats(3_000) with
            { Fgm = 0, Fg3m = 0, Fga = variant % 13 == 2 ? 1 : 30,
                Fg3a = variant % 13 == 2 ? 0 : 6, Fta = 10 };
            periods.Add(new(scope, !(variant % 17 == 0 && scope == 4), played ? true
                : participation == CardParticipation.Unknown ? null : false, stats, team));
        }
        periods.Add(new(5, true, true, Stats(300)));
        var franchise = variant < 40 || variant >= 90 ? 1 : 2;
        return new(id, player, 2024, date, franchise, franchise * 10 + (variant % 3 == 0 ? 1 : 0), participation,
            played ? variant % 8 == 0 ? null : variant % 2 == 0 : null, periods.AsReadOnly());
    }

    private static CardStats Stats(int seconds) => new()
    {
        SecondsPlayed = seconds, Fgm = 3, Fga = 6, Fg3m = 1, Fg3a = 2, Ftm = 1, Fta = 2,
        Orb = 1, Drb = 2, Trb = 3, Ast = 2, Stl = 1, Blk = 0, Tov = 1, Pf = 1, Pts = 8
    };

    private static void Equal(HistoricalCalculatedDay actual, HistoricalCalculatedDay expected, string message) =>
        Check(JsonSerializer.Serialize(actual) == JsonSerializer.Serialize(expected), message);

    private static void Reject(Action action, string message)
    {
        var rejected = false;
        try { action(); } catch (ArgumentException) { rejected = true; }
        Check(rejected, message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
