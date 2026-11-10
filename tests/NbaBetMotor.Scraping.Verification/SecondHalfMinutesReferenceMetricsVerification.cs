using System.Text.Json;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;

internal static class SecondHalfMinutesReferenceMetricsVerification
{
    private static readonly DateOnly Start = new(2025, 1, 13);
    private static int _checks;

    public static void Run()
    {
        _checks = 0;
        var first = Game(1, 0,
            Player(1, true, 200, 7, 600, 720, 540, 650, Sweep(640, 650, 610)),
            Player(2, false, 0, 0, 0, 0, 30, 0, Sweep(0, 0, 0))) with
            { OutsidePlayers = 2, OutsideSeconds = 300, ActualSeconds = 14390 };
        var second = Game(2, 1, Player(3, null, null, 5, 400, 200, 300, 490, Sweep(430, 490, 480))) with
            { OutsidePlayers = 0, OutsideSeconds = 0, ActualSeconds = 14410 };
        var partial = Game(3, 1, Player(4, false, 200, 5, 100, 100, 100, null, Sweep(100, null, 0))) with
            { OutsidePlayers = 1, OutsideSeconds = 90, ActualSeconds = 14400 };
        var skipped = Game(4, 2) with
            { Status = "skipped", ReasonCode = "historical_game_excluded", OutsidePlayers = 8, OutsideSeconds = 800, ActualSeconds = 14400 };
        var missing = Game(5, 7) with { LabelStatus = "missing", ReasonCode = "player_coverage_missing" };
        var later = Game(6, 14, Player(5, true, 1300, 9, 1400, 1400, 1400, 1400, Sweep(0, 800, 1400)));
        SecondHalfMinutesReferenceGame[] games = [first, second, partial, skipped, missing, later];

        var report = SecondHalfMinutesReferenceMetrics.Summarize(games, Start, Start.AddDays(7));
        var b0 = report.Methods.Single(m => m.Id == "B0");
        var b1 = report.Methods.Single(m => m.Id == "B1");
        var b2 = report.Methods.Single(m => m.Id == "B2");
        Check(report.TotalGames == 5 && report.CommonGames == 2 && report.Methods.All(m => m.ScoredGames == 2 && m.Players == 3),
            "Incomplete predictions, skipped games, or dates beyond the evaluation range entered the paired denominator.");
        Check(b0.MaeSeconds == 320m / 3m && b0.GameMaeSeconds == 130m && b0.Within120Rate == 2m / 3m
            && b0.BiasSeconds == -80m / 3m && b0.P90Seconds == 200,
            "Micro MAE, equal-game MAE, inclusive ±120 seconds, bias, or P90 differed from hand calculations.");
        Check(b1.MaeSeconds == 190m / 3m && b1.GameMaeSeconds == 72.5m && b1.Within120Rate == 1m
            && b2.MaeSeconds == 140m / 3m && b2.GameMaeSeconds == 57.5m,
            "The reference methods did not use the same truth and eligible player rows.");
        Check(report.Exclusions["prediction_missing"] == 1 && report.Exclusions["historical_game_excluded"] == 1
            && report.Exclusions["player_coverage_missing"] == 1,
            "A missing prediction, skipped game, and missing label were not kept as separate reasons.");
        Check(report.OutsideMeasuredGames == 3 && report.OutsidePlayerAppearances == 3 && report.OutsideSeconds == 390
            && report.MeasuredActualSeconds == 43200,
            "Known outsider seconds depended on paired accuracy or counted excluded review data.");
        Check(report.Weeks.Select(w => (w.Id, w.CommonGames)).SequenceEqual(new[] { ("2025-01-13", 2), ("2025-01-20", 0) })
            && report.Weeks[1].Methods.All(m => m.MaeSeconds is null && m.GameMaeSeconds is null && m.Within120Rate is null),
            "Week boundaries or the distinction between empty and zero-error windows was lost.");
        var groups = report.Groups.ToDictionary(g => g.Id);
        Check(groups["starter"].Methods.Single(m => m.Id == "B0").MaeSeconds == 120m
            && groups["bench"].Methods.Single(m => m.Id == "B0").MaeSeconds == 0m
            && groups["starter_unknown"].Methods.Single(m => m.Id == "B0").MaeSeconds == 200m
            && groups["h1_zero"].Methods.All(m => m.Players == 1) && groups["low_history"].Methods.All(m => m.Players == 1),
            "Starter status, H1 unknown versus zero, or sparse history cohorts were merged.");

        var fixedQuarter = SecondHalfMinutesReferenceMetrics.Summarize(games, Start, Start.AddDays(7), .25m);
        Check(fixedQuarter.CommonGames == 3 && fixedQuarter.Methods.Single(m => m.Id == "B2").MaeSeconds == 17.5m,
            "The validation window read stored B2 instead of the exact selected sweep weight.");
        var weights = new[] { .75m, .25m, .5m };
        var early = SecondHalfMinutesReferenceMetrics.SelectWeight(games, Start, Start.AddDays(2), weights);
        Check(early.CommonGames == 2 && early.SelectedWeight == .25m && early.Grid.Select(g => g.Weight).SequenceEqual(new[] { .25m, .5m, .75m })
            && early.Grid.All(row => row.Metric.ScoredGames == 2 && row.Metric.Players == 3)
            && early.Grid[0].Metric.MaeSeconds == 70m / 3m,
            "The weight grid admitted a per-weight subset or used a later game to select the earlier weight.");
        Check(SecondHalfMinutesReferenceMetrics.SelectWeight(games, Start, Start.AddDays(14), weights).SelectedWeight == .75m,
            "A new later block failed to change a new selection when it was explicitly included.");
        Check(JsonSerializer.Serialize(early) == JsonSerializer.Serialize(SecondHalfMinutesReferenceMetrics.SelectWeight(
                games.Reverse().ToArray(), Start, Start.AddDays(2), weights.Reverse().ToArray())),
            "Reordering games or weights changed deterministic selection and reporting.");

        var tie = Game(7, 0, Player(6, true, 100, 5, 100, 100, 100, 100, Sweep(100, 100, 100)));
        Check(SecondHalfMinutesReferenceMetrics.SelectWeight([tie], Start, Start, weights).SelectedWeight == .5m
            && SecondHalfMinutesReferenceMetrics.SelectWeight([tie], Start, Start, [.75m, .25m]).SelectedWeight == .25m,
            "A tied weight grid did not prefer 0.5 and then the lower equally close value.");
        var percentile = Game(8, 0, Enumerable.Range(0, 10).Select(i =>
            Player(i + 10, true, 100, 5, 100, 100 + i, 100, 100, Sweep(100, 100, 100))).ToArray());
        Check(SecondHalfMinutesReferenceMetrics.Summarize([percentile], Start, Start).Methods[0].P90Seconds == 8,
            "P90 used a non-nearest-rank index.");

        var invalid = SecondHalfMinutesReferenceMetrics.Summarize([
            tie with { GameId = 10, ScoreRevision = null },
            tie with { GameId = 11, Players = [tie.Players[0], tie.Players[0]] },
            tie with { GameId = 12, Players = [tie.Players[0] with { ActualSeconds = null }] },
            tie with { GameId = 13, Players = [tie.Players[0] with { B0 = 1441 }] }
        ], Start, Start);
        Check(invalid.CommonGames == 0 && invalid.Methods.All(m => m.Players == 0 && m.MaeSeconds is null && m.P90Seconds is null)
            && invalid.Exclusions.Keys.ToHashSet().SetEquals(["score_provenance_missing", "candidate_roster_conflict", "candidate_actual_missing", "prediction_missing"]),
            "Missing provenance, duplicate rows, null truth or impossible durations became scoreable data.");
        Reject<HistoricalReadConflictException>(() => SecondHalfMinutesReferenceMetrics.SelectWeight([partial], Start, Start.AddDays(1), weights),
            "No common game silently selected a weight.");
        Reject<ArgumentException>(() => SecondHalfMinutesReferenceMetrics.SelectWeight([tie], Start, Start, []),
            "An empty weight grid was accepted.");
        Reject<ArgumentException>(() => SecondHalfMinutesReferenceMetrics.SelectWeight([tie], Start, Start, [.5m, .5m]),
            "A duplicate weight grid was accepted.");
        Reject<ArgumentOutOfRangeException>(() => SecondHalfMinutesReferenceMetrics.SelectWeight([tie], Start, Start, [1.1m]),
            "An out-of-range weight was accepted.");
        Reject<ArgumentException>(() => SecondHalfMinutesReferenceMetrics.Summarize([tie, tie], Start, Start),
            "Duplicate match IDs inflated the comparison.");
        Console.WriteLine($"Second-half reference metrics verification passed: {_checks} focused checks for pairing, coverage, week and group metrics, and chronological weight selection.");
    }

    private static SecondHalfMinutesReferenceGame Game(long id, int offset, params SecondHalfMinutesReferencePlayer[] players) =>
        new(id, Start.AddDays(offset), "completed", null, "valid", 1, new string('a', 64), new string('b', 64), null, null, null, players);

    private static SecondHalfMinutesReferencePlayer Player(long id, bool? starter, int? h1, int history, int? actual,
        int? b0, int? b1, int? b2, IReadOnlyDictionary<decimal, int?> sweep) =>
        new(100 + id % 2, id, starter, h1, history, actual, b0, b1, b2, sweep);

    private static IReadOnlyDictionary<decimal, int?> Sweep(int? quarter, int? half, int? threeQuarters) =>
        new Dictionary<decimal, int?> { [.25m] = quarter, [.5m] = half, [.75m] = threeQuarters };

    private static void Reject<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { _checks++; return; }
        throw new InvalidOperationException(message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
