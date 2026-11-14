using NbaBetMotor.Infrastructure.H2RoleAnalysis;

public static class R04AnalysisVerification
{
    private static int checks;
    private const long Backup = 21, Starter = 11;

    public static void Run()
    {
        checks = 0;
        var days = new List<R04Game>();
        var day = new DateOnly(2023, 1, 8);
        // Same-season warmup plus subsequent days; all have matching H1 except the zero.
        int?[] h1 = [600, 540, 660, 610, 600, 600, 604, 610, 610, 0, 600];
        int?[] h2 = [0, 120, 240, 360, 480, null, 600, 720, 840, 900, 960];
        for (int i = 0; i < h1.Length; i++)
            days.Add(Sample(i + 1, day.AddDays(i - 9), h1[i], h2[i], leaderPresent: i < 6, isScored: i >= 3));
        // Three other contexts that must not inflate the current reserve sample.
        days.Add(Sample(50, day.AddDays(-14), 600, 1000, leaderPresent: true, backupTeam: 30));
        days.Add(Sample(51, day.AddDays(-13), 600, 1000, leaderPresent: true, backupPosition: "SF"));
        days.Add(Sample(52, day.AddDays(-12), 600, 1000, leaderPresent: true, exclude: true));
        days.Add(Sample(53, day.AddDays(-11), 600, 1000, leaderPresent: true, season: 2022));
        var today = day.AddDays(3);
        days.Add(Sample(90, today, 600, 11, true));
        days.Add(Sample(91, today, 599, 44, true));
        days.Add(Sample(92, today.AddDays(1), 600, 220, true));
        var analyzer = new R04Analyzer(days.AsEnumerable().Reverse(), 60, 5);
        var detail = analyzer.Detail(90, Backup);
        Check(detail.Points.Length == 13 && detail.Points.All(p => p.GameDate < today && p.GameId is not (52 or 53 or 91 or 92)),
            "Same-day, future, excluded and different-season rows never enter prior pairs.");
        Check(detail.Points.Any(p => p.GameId == 1), "Warmup games are eligible history.");
        Check(detail.Similar.Valid == 11 && detail.Similar.MissingH2 == 1, "General cohort uses player history, independent of rank/team.");
        Check(detail.Present is { Valid: 5, Matched: 6, MissingH2: 1, ExpectedH2Seconds: 240 }, "Matched present cohort includes both inclusive band edges, true H2 zero and excludes null.");
        Check(detail.Present?.Distribution is { Played: 4, PlayRate: 0.8, MeanWhenPlayedSeconds: 300, MedianSeconds: 240, P25Seconds: 120, P75Seconds: 360 },
            "Unconditional mean, positive-only mean, play rate and interpolated quantiles have distinct denominators.");
        Check(detail.Absent is { Valid: 4, ExpectedH2Seconds: null, Distribution: null, Status: "low_support" }, "Threshold suppresses the four-game estimate.");
        Check(detail.Player is { Role: "second", PrimaryPosition: "PG", Rank: 2, IsStarter: true, LeaderH1Zero: true, Matches: 5, ExpectedH2Seconds: 240 },
            "Depth rank, actual starter flag, zero-minute leader and primary conditional expectation are independent.");
        Check(detail.Points.Count(p => p.ConditionMatch) == 6 && detail.Points.Where(p => p.ConditionMatch).All(p => p.PrimaryPosition == "PG" && p.TeamSeasonId == 20),
            "Highlighted rows use the identical current backup condition.");
        Check(detail.Windows.Select(w => w.Size).SequenceEqual(new[] { 0, 5, 10, 20 }) && detail.Windows[0].H2 is { Valid: 12, Missing: 1 } && detail.Windows[1].H2.Observations == 5,
            "Season and candidate-observation windows expose missingness and sample support.");
        Check(analyzer.Detail(1, Backup).Windows[0].H2.Observations == 2, "Earlier same-season observations transferred across teams feed the general profile only.");
        var narrow = new R04Analyzer(days, 59, 5).Detail(90, Backup);
        Check(narrow.Present is { Valid: 3, ExpectedH2Seconds: null }, "Changing tolerance excludes former boundary rows.");
        var newThreshold = new R04Analyzer(days, 60, 4).Detail(90, Backup);
        Check(newThreshold.Absent is { Status: "supported", Valid: 4 }, "Changing the sample threshold affects eligibility.");
        var zeroQuery = Sample(100, today.AddDays(3), 0, 600, false);
        var oneSecond = Sample(99, today.AddDays(2), 1, 600, false);
        var zero = new R04Analyzer(days.Concat([zeroQuery, oneSecond]), 60, 1).Detail(100, Backup);
        Check(zero.Similar is { Valid: 1, ExpectedH2Seconds: 900 } && zero.Points.Single(p => p.H1Match).H1Seconds == 0,
            "H1 0:00 is exact and isolated from players with one second.");
        var tiny = new R04Analyzer(days.Concat([oneSecond]), 60, 1).Detail(99, Backup);
        Check(tiny.Similar is { Valid: 0 } && !tiny.Points.Any(p => p.H1Match), "Nonzero H1 never borrows a bench-only first half.");
        var missing = new R04Analyzer(days.Append(Sample(101, today.AddDays(3), null, 180, true)), 60, 5).Detail(101, Backup);
        Check(missing.Player is { Status: "missing_h1", ExpectedH2Seconds: null }, "Missing current H1 is not a zero-minute condition.");
        var unknownGame = Sample(102, today.AddDays(3), 600, 200, false);
        var broken = unknownGame with { DepthCharts = [] };
        Check(new R04Analyzer(days.Append(broken),60,5).Detail(102,Backup).Player is { Status: "unknown_context", Context: "unknown" },
            "Unidentified first-choice player cannot imply absence.");
        var team = analyzer.Game(90).Teams.Single(t => t.TeamSeasonId == 20);
        Check(team is { Status: "off_budget", FirstSeconds: 1440, SecondSeconds: 11, TotalSeconds: 1451, DeltaSeconds: -5749 },
            "Multi-position players counted once; observed off-budget team retains actual seconds.");
        var unknownTarget = analyzer.Game(6).Teams.Single(t => t.TeamSeasonId == 20);
        Check(unknownTarget is { Status: "missing_target", MissingTargets: 1, TotalSeconds: null, FirstSeconds: 1440, SecondSeconds: null },
            "Source missingness is not turned into zero minutes.");
        var firstChoices = analyzer.Game(90).FirstChoices;
        Check(firstChoices.Length == 5 && firstChoices.Single(p => p.PositionCode == "PG") is
            { PlayerId: Starter, Status: "present", H1Seconds: 0, H2Seconds: 1440, IsStarter: false },
            "A rank-one player present at halftime with H1 zero retains both observed halves.");
        var withoutBoth = Sample(103, today.AddDays(3), 600, 700, false) with { Players = [],
            UnlistedRoster = [new(20, Starter, "Listed on seasonal roster")] };
        var noCandidates = new R04Analyzer([withoutBoth], 60, 5).Game(103);
        Check(noCandidates.Players.Length == 0 && noCandidates.FirstChoices.Single(p => p.PositionCode == "PG") is
            { Status: "absent", H1Seconds: null, H2Seconds: null, PlayerName: "Listed on seasonal roster" }
            && noCandidates.FirstChoices.Count(p => p.Status == "unknown") == 4,
            "A position lead missing from the game is visible by name even without a reserve in the game.");
        var chart = withoutBoth.DepthCharts[0];
        var tied = withoutBoth with { DepthCharts = [chart with { Placements = [..chart.Placements, new(31, "PG", 1)] }] };
        Check(new R04Analyzer([tied],60,5).Game(103).FirstChoices.Count(p => p.PositionCode == "PG" && p.Status == "ambiguous") == 2,
            "A conflicting first rank is marked ambiguous rather than silently resolving it.");
        var template = Sample(200, today, 600, 1440, true);
        var additions = new[] { 30, 31, 32 }.Select((id,i) => template.Players[0] with { PlayerId = id, H2Seconds = 1440,
            Positions = i == 2 ? [] : [new(id,"SF", i+3)] }).ToArray();
        var balanced = template with { Players = template.Players.Concat(additions).ToArray() };
        var teamSummary = new R04Analyzer([balanced],60,5).Summary().Single();
        Check(teamSummary.TeamTotals is { TotalSeconds: 7200, CompleteTeams: 1, FirstSeconds: 1440, SecondSeconds: 1440, OtherSeconds: 2880, UnrankedSeconds: 1440 },
            "Per-role sums precisely reconcile a complete 120-minute team.");
        var summary = analyzer.Summary().Single(s => s.SeasonEndYear == 2023);
        Check(summary.PlayerGames == summary.Roles.Sum(r=>r.PlayerGames) && summary.Covered == summary.Roles.Sum(r=>r.Covered)
            && summary.Roles.Single(r=>r.Role=="second").Covered==summary.SecondContexts.Sum(r=>r.Covered),
            "Team-role and leader-status coverage use primary cohort denominators.");
        Check(summary.TeamTotals.Observed.Teams == summary.TeamTotals.CompleteTeams + summary.TeamTotals.OffBudgetTeams
            && summary.TeamTotals.Observed.TotalSeconds == summary.TeamTotals.Observed.Teams * 7200L + summary.TeamTotals.Observed.DeltaSeconds,
            "Raw observed totals retain clock deviations without rescaling.");
        var empty = analyzer.Summary(2026);
        Check(empty.PlayerGames == 0 && empty.Covered == 0 && empty.TeamTotals.Observed.Teams == 0 && empty.Roles.Length == 4,
            "An empty season retains a well-formed report.");
        var revised = days.Select(g => g.GameId == 90 ? Sample(90,today,600,null,true) : g);
        var withoutLabel = new R04Analyzer(revised,60,5).Detail(90, Backup);
        Check(withoutLabel.Player.ExpectedH2Seconds == detail.Player.ExpectedH2Seconds && withoutLabel.Similar == detail.Similar &&
            withoutLabel.Present == detail.Present && withoutLabel.Absent == detail.Absent && withoutLabel.Points.SequenceEqual(detail.Points),
            "Replacing the current H2 label does not alter the estimated profile or selected prior samples.");
        Console.WriteLine($"R04 chronological role analysis: {checks} checks passed.");
    }

    private static R04Game Sample(long id, DateOnly date, int? h1, int? h2, bool leaderPresent, long backupTeam=20,
        string backupPosition="PG", bool isScored=true, int season=2023, bool exclude=false)
    {
        var card = new R04SourceCard("no_prior_history", date, null, []);
        var firstPos = new R04SourcePlacement(Starter, backupPosition, 1);
        var reservePos = new R04SourcePlacement(Backup, backupPosition, 2);
        var extraPos = new R04SourcePlacement(Backup,"PF",2);
        var first = new R04SourcePlayer(Starter, "First", backupTeam, false, 0, 1440, card, [firstPos]);
        var reserve = new R04SourcePlayer(Backup, "Backup", backupTeam, true, h1, h2, card, [extraPos,reservePos]);
        var chart = new R04SourceChart(backupTeam, 2, 1, "manual",[firstPos,reservePos,extraPos]);
        return new(id,season,date,isScored,exclude ? "review_required" : null,backupTeam,null,"Home",null,[chart],
            leaderPresent ? [first,reserve] : [reserve], []);
    }

    private static void Check(bool value,string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
        checks++;
    }
}
