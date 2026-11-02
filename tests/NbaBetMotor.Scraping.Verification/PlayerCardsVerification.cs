using System.Text.Json;
using NbaBetMotor.Application.PlayerCards;

internal static class PlayerCardsVerification
{
    private const long PlayerId = 42;
    private static int _checks;

    public static void Run()
    {
        _checks = 0;
        VerifyHalfProjection();
        VerifyMissingAndNonappearance();
        VerifyParticipationBases();
        VerifyRosterWindowMissingSlots();
        VerifyWindowsAndWeights();
        VerifyWindowDifferencesAndEvolution();
        VerifyDifferenceCoverage();
        VerifyShootingReference();
        VerifyPairedDenominators();
        VerifyImpossibleTeamSharesAndJointShotMasks();
        VerifySeasonAndDateBoundaries();
        VerifyTeamStintsAndDeterminism();
        VerifyAnnualSameDateRoster();
        VerifyDailyEquivalentInactiveRoster();
        VerifyDailyInactiveRosterWindowBoundaries();
        VerifyDailyInactiveRosterRejections();
        VerifyInvalidInputBoundaries();
        Console.WriteLine($"Player cards verification passed: {_checks} offline checks for half scopes, nullable/zero participation, paired denominators, 5/10/20 windows and weights, annual shooting references, season/date isolation, team stints and deterministic immutable results.");
    }

    private static void VerifyHalfProjection()
    {
        var game = Game(1, new(2026, 10, 21),
            Stats(120, fgm: 2, fga: 4, fg3m: 1, fg3a: 1, ftm: 1, fta: 2),
            Stats(180, fgm: 3, fga: 6, fg3m: 1, fg3a: 2, ftm: 2, fta: 2),
            Stats(240, fgm: 2, fga: 5, fg3m: 1, fg3a: 2, ftm: 2, fta: 3),
            Stats(300, fgm: 3, fga: 7, fg3m: 0, fg3a: 1, ftm: 2, fta: 2));
        game = game with
        {
            Periods = [.. game.Periods, new(0, true, true, Stats(600, fgm: 100, fga: 200)),
                new(5, true, true, Stats(300, fgm: 50, fga: 100))]
        };
        var projected = ScopeProjector.Project(game);
        Check(projected.H1.Stats.SecondsPlayed == 300 && projected.H2.Stats.SecondsPlayed == 540,
            "Half duration included full-game/overtime counts or mixed quarter pairs.");
        Check(projected.H1.Stats.Pts == 15 && projected.H2.Stats.Pts == 15,
            "H1/H2 points must be independently derived from the correct quarter pair.");
        Check(projected.H1.Stats.Fg2m == 3 && projected.H1.Stats.Fg2a == 7
            && projected.H2.Stats.Fg2m == 4 && projected.H2.Stats.Fg2a == 9,
            "Two-point made/attempted counts must be derived within their own half.");
        Check(projected.H1.CoveredPeriods == 2 && projected.H2.CoveredPeriods == 2
            && projected.H1.Participated == true && projected.H1.DerivedZeroPeriods == 0,
            "Half projection lost explicit coverage or participation provenance.");

        var missing = game with
        {
            Periods = game.Periods.Select(period => period.ScopeNo == 4
                ? period with { Stats = period.Stats with { Fga = null } } : period).ToArray()
        };
        var incomplete = ScopeProjector.Project(missing);
        Check(incomplete.H2.Stats.Fga is null && incomplete.H2.Stats.Fg2a is null,
            "Unknown Q4 FGA must leave H2 FGA and derived 2PA unknown.");
        Check(incomplete.H2.Stats.SecondsPlayed == 540 && incomplete.H2.Stats.Pts == 15
            && incomplete.H2.Stats.Fg3a == 3 && incomplete.H1.Stats.Fga == 10,
            "One missing field erased unrelated valid fields or the other half.");

        var noQuarter = game with { Periods = game.Periods.Where(period => period.ScopeNo != 4).ToArray() };
        var noQuarterResult = ScopeProjector.Project(noQuarter);
        Check(noQuarterResult.H2.Stats.SecondsPlayed is null && noQuarterResult.H2.Stats.Pts is null
            && noQuarterResult.H2.Issues.Any(issue => issue.Code == "missing_period" && issue.ScopeNo == 4),
            "An absent quarter must not be backfilled from scope 0 or overtime.");
    }

    private static void VerifyMissingAndNonappearance()
    {
        var rawNull = new CardStats();
        var game = Game(2, new(2026, 10, 22), Zero(), Zero(), Zero(), Zero()) with
        {
            Periods = [new(1, true, false, rawNull), new(2, true, false, rawNull),
                new(3, true, null, rawNull), new(4, true, null, rawNull)]
        };
        var result = ScopeProjector.Project(game);
        Check(result.H1.Participated == false && result.H1.Stats.SecondsPlayed == 0
            && result.H1.Stats.Fga == 0 && result.H1.DerivedZeroPeriods == 2,
            "Verified covered nonappearance must produce explained half zeros.");
        Check(rawNull.SecondsPlayed is null && rawNull.Fga is null,
            "Derived zero projection must not mutate the nullable source values.");
        Check(result.H2.Participated is null && result.H2.Stats.SecondsPlayed is null
            && result.H2.Stats.Fga is null && result.H2.DerivedZeroPeriods == 0,
            "Unknown participation/null counts must not turn into zero nonappearance.");

        var uncovered = game with
        {
            Periods = game.Periods.Select(period => period.ScopeNo == 2
                ? period with { HasCompleteCoverage = false } : period).ToArray()
        };
        var uncoveredResult = ScopeProjector.Project(uncovered);
        Check(uncoveredResult.H1.Stats.SecondsPlayed is null && uncoveredResult.H1.Participated is null
            && uncoveredResult.H1.CoveredPeriods == 1,
            "Incomplete source coverage cannot establish a whole-half zero.");

        var conflict = game with
        {
            Periods = game.Periods.Select(period => period.ScopeNo == 1
                ? period with { Stats = Stats(60, fgm: 1, fga: 1) } : period).ToArray()
        };
        var conflictResult = ScopeProjector.Project(conflict);
        Check(conflictResult.H1.Stats.SecondsPlayed is null
            && conflictResult.H1.Issues.Any(issue => issue.Code == "nonappearance_conflict"),
            "A positive count conflicting with nonappearance must not silently become zero.");
    }

    private static void VerifyParticipationBases()
    {
        var played = Game(10, new(2026, 10, 21), Stats(60, ftm: 2, fta: 4), Stats(60), Stats(60), Stats(60));
        var dnp = Nonappearance(11, new(2026, 10, 22), CardParticipation.DidNotPlay);
        var unknown = Game(12, new(2026, 10, 23), Zero(), Zero(), Zero(), Zero()) with
        {
            Participation = CardParticipation.Unknown, IsStarter = null,
            Periods = Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope,
                false, null, new())).ToArray()
        };
        var playedZero = Game(13, new(2026, 10, 24), Zero(), Zero(), Zero(), Zero()) with { IsStarter = null };
        var result = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 25),
            [played, dnp, unknown, playedZero]);
        var summary = result.SeasonToDate;
        Check(summary.GamesObserved == 4 && summary.GamesPlayed == 2 && summary.GamesParticipationKnown == 3,
            "Played 0:00, DNP and unknown roster participation have different observation bases.");
        Check(Near(summary.Participation.Value, 2m / 3m)
            && Near(summary.StarterFrequency.Value, 1m),
            "Unknown participation/first-five flags must not be counted as negative evidence.");
        var half = summary.Halves[CardScope.H1];
        Check(Near(half.Metrics["secondsPlayed"].Total, 120m)
            && Near(half.Metrics["secondsPlayed"].PerGame, 60m)
            && half.Metrics["secondsPlayed"].ValidGames == 2,
            "Played-game half means must include an actual played 0:00 and exclude DNP/unknown bases.");
        Check(Near(half.Metrics["rosterMinutesPlayed"].Total, 2m)
            && Near(half.Metrics["rosterMinutesPlayed"].PerGame, 2m / 3m)
            && half.Metrics["rosterMinutesPlayed"].ValidGames == 3,
            "Roster minute means must keep verified nonappearance and use their own known-status base.");
        Check(half.Shooting["fg3"].Raw.Value is null && Near(half.Metrics["fg3a"].Total, 0m),
            "Zero three-point attempts are a known zero count with an undefined raw percentage.");
        Check(result.Windows[5].PlayedGameIds.Count == 2,
            "Recent played windows must not be filled with DNP or unknown observations.");

        var contradictoryDnp = Nonappearance(14, new(2026, 10, 22), CardParticipation.DidNotPlay);
        contradictoryDnp = contradictoryDnp with
        {
            Periods = contradictoryDnp.Periods.Select(period => period.ScopeNo == 1
                ? period with { Stats = Stats(60, fgm: 1, fga: 1) } : period).ToArray()
        };
        var conflicting = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 25),
            [played, contradictoryDnp]);
        Check(conflicting.SeasonToDate.GamesObserved == 2
            && conflicting.SeasonToDate.GamesParticipationKnown == 1
            && Near(conflicting.SeasonToDate.Participation.Value, 1m),
            "A DNP/positive-quarter conflict must not become known nonparticipation after the projector masks its counts.");
        Check(conflicting.Issues.Any(issue => issue.GameId == 14 && issue.Code == "game_participation_conflict")
            && conflicting.SeasonToDate.Halves[CardScope.H1].Metrics["rosterMinutesPlayed"].MissingGames == 1,
            "A contradictory DNP must retain its exclusion reason and must not contribute a zero roster duration.");
    }

    private static void VerifyRosterWindowMissingSlots()
    {
        var unknown = Game(606, new(2026, 10, 6), Zero(), Zero(), Zero(), Zero()) with
        {
            Participation = CardParticipation.Unknown, IsStarter = null,
            Periods = Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope,
                false, null, new())).ToArray()
        };
        CardGameInput[] games =
        [
            Nonappearance(601, new(2026, 10, 1), CardParticipation.DidNotPlay),
            VolumeGame(602, new(2026, 10, 2), 2),
            Nonappearance(603, new(2026, 10, 3), CardParticipation.Inactive),
            VolumeGame(604, new(2026, 10, 4), 4),
            Nonappearance(605, new(2026, 10, 5), CardParticipation.DidNotDress), unknown
        ];
        var summary = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 7), games).Windows[5];
        Check(summary.GamesObserved == 5 && summary.GamesParticipationKnown == 4
            && summary.RosterGameIds.SequenceEqual([606L, 605L, 604L, 603L, 602L]),
            "Unknown roster status must keep its recent observation slot instead of backfilling an older known game.");
        Check(Near(summary.Participation.Value, .5m) && summary.Participation.ValidGames == 4
            && summary.Participation.MissingGames == 1
            && Near(summary.Participation.WeightedValue, .46539803861923645m),
            "Roster ratios must mask unknown evidence while preserving the original observation ranks.");
        Check(summary.GamesPlayed == 2 && summary.PlayedGameIds.SequenceEqual([604L, 602L]),
            "Played-game and roster windows must keep independently declared population bases.");
    }

    private static void VerifyWindowsAndWeights()
    {
        var games = Enumerable.Range(1, 25).Select(index => VolumeGame(index, new DateOnly(2026, 10, 1).AddDays(index - 1), index)).ToArray();
        var calculator = new DailyStateCalculator();
        var result = calculator.Calculate(PlayerId, 2027, new(2026, 10, 26), games);
        var expected = new[]
        {
            (N: 5, Total: 115m, Mean: 23m, WeightedMean: 23.274976041127424m, WeightedPct: .48948474229511163m),
            (N: 10, Total: 205m, Mean: 20.5m, WeightedMean: 21.067273827087032m, WeightedPct: .4884083634304296m),
            (N: 20, Total: 310m, Mean: 15.5m, WeightedMean: 16.643211126783527m, WeightedPct: .4854169677926083m)
        };
        // Independent reference values are fixed here; tests do not call production weighting helpers.
        foreach (var item in expected)
        {
            var summary = result.Windows[item.N];
            var metric = summary.Halves[CardScope.H1].Metrics["pts"];
            Check(summary.PlayedGameIds.Count == item.N && Near(metric.Total, item.Total)
                && Near(metric.PerGame, item.Mean), $"Last {item.N} selected a wrong population or raw denominator.");
            Check(Near(metric.WeightedPerGame, item.WeightedMean),
                $"Last {item.N} must use its own {item.N}-game half-life inside the selected window.");
            Check(Near(summary.Halves[CardScope.H1].Shooting["ft"].Raw.WeightedValue, item.WeightedPct),
                $"Last {item.N} shooting must weight matched made/attempted counts, not individual percentages.");
        }

        var missing = games.Select(game => game.GameId == 24
            ? game with { Periods = game.Periods.Select(period => period.ScopeNo == 2
                ? period with { Stats = period.Stats with { Pts = null } } : period).ToArray() } : game).ToArray();
        var missingResult = calculator.Calculate(PlayerId, 2027, new(2026, 10, 26), missing);
        var missingMetric = missingResult.Windows[5].Halves[CardScope.H1].Metrics["pts"];
        Check(Near(missingMetric.Total, 91m) && Near(missingMetric.PerGame, 22.75m)
            && missingMetric.ValidGames == 4 && missingMetric.MissingGames == 1,
            "Missing fields must reduce metric support without pulling an older game into the window.");
        Check(Near(missingMetric.WeightedPerGame, 23.064020775329258m),
            "A missing metric must keep its original game rank instead of compressing the remaining weights.");

        var firstThree = calculator.Calculate(PlayerId, 2027, new(2026, 10, 4), games);
        Check(firstThree.Windows.Values.All(window => window.PlayedGameIds.Count == 3),
            "Early-season windows must expose actual support instead of borrowing previous-season games.");
    }

    private static void VerifyWindowDifferencesAndEvolution()
    {
        var games = Enumerable.Range(1, 25).Select(index => VolumeGame(index,
            new DateOnly(2026, 10, 1).AddDays(index - 1), index)).ToArray();
        var daily = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 26), games);
        var shortMedium = daily.Differences.Single(difference => difference.ShortWindow == 5
            && difference.LongWindow == 10 && difference.Scope == CardScope.H1
            && difference.MetricKey == "pts" && difference.ValueKind == "perGame");
        Check(Near(shortMedium.ShortValue, 23m) && Near(shortMedium.LongValue, 20.5m)
            && Near(shortMedium.Difference, 2.5m) && Near(shortMedium.RelativeDifference, 2.5m / 20.5m),
            "Role/form differences must compare declared overlapping window values and expose the correct denominator.");
        Check(daily.Differences.Where(difference => difference.Scope == CardScope.H1
                && difference.MetricKey == "pts" && difference.ValueKind == "perGame")
            .Select(difference => difference.Difference).SequenceEqual([2.5m, 5m, 7.5m]),
            "Window comparisons must cover 5-10, 10-20 and 5-20 without substituting an unapproved comparison rule.");

        var calculator = new SeasonCardCalculator();
        var earlier = calculator.Calculate(PlayerId, 2025,
            [VolumeGame(91, new(2025, 1, 1), 4) with { SeasonEndYear = 2025 }], true);
        var later = calculator.Calculate(PlayerId, 2026,
            [VolumeGame(92, new(2026, 1, 1), 6) with { SeasonEndYear = 2026 }], true);
        var evolution = PlayerCardEvolution.Compare([later, earlier]);
        var points = evolution.Single(difference => difference.Scope == CardScope.H1
            && difference.MetricKey == "pts" && difference.ValueKind == "perGame");
        Check(points.FromSeasonEndYear == 2025 && points.ToSeasonEndYear == 2026
            && Near(points.FromValue, 4m) && Near(points.ToValue, 6m)
            && Near(points.Difference, 2m) && Near(points.RelativeDifference, .5m),
            "Annual evolution must preserve individual season values and chronological numeric differences.");
        Check(evolution.All(difference => difference.ValueKind is not "weightedPerGame" and not "weightedRatio" and not "smoothedRatio"),
            "Annual evolution must not present daily recency or smoothed predictions as observed season changes.");
        Throws<ArgumentException>(() => PlayerCardEvolution.Compare([earlier, earlier]),
            "Repeated annual seasons must not silently create duplicate evolution points.");
    }

    private static void VerifyShootingReference()
    {
        var previous = Game(100, new(2026, 1, 1),
            Stats(600, fgm: 4, fga: 17, fg3m: 1, fg3a: 5, ftm: 4, fta: 10), Zero(),
            Stats(600, fgm: 12, fga: 17, fg3m: 3, fg3a: 5, ftm: 8, fta: 10), Zero()) with { SeasonEndYear = 2026 };
        var annual = new SeasonCardCalculator().Calculate(PlayerId, 2026, [previous], true);
        var annualBefore = JsonSerializer.Serialize(annual);
        var current = Game(101, new(2026, 10, 21),
            Stats(600, fgm: 3, fga: 6, fg3m: 1, fg3a: 2, ftm: 2, fta: 4), Zero(),
            Stats(600, fgm: 3, fga: 6, fg3m: 1, fg3a: 2, ftm: 1, fta: 2), Zero());
        var calculator = new DailyStateCalculator();
        var daily = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [previous, current], annual);
        foreach (var window in daily.Windows.Values)
        {
            var h1 = window.Halves[CardScope.H1];
            var h2 = window.Halves[CardScope.H2];
            Check(Near(h1.Shooting["ft"].Raw.Value, .5m) && Near(h1.Shooting["ft"].SmoothedValue, 5m / 12m),
                "H1 FT smoothing must retain raw 2/4 and use twenty attempts of the H1 FT annual reference.");
            Check(Near(h1.Shooting["fg2"].SmoothedValue, 7m / 24m)
                && Near(h1.Shooting["fg3"].SmoothedValue, 5m / 22m),
                "H1 two/three-point smoothing mixed shot types or reference denominators.");
            Check(Near(h2.Shooting["ft"].SmoothedValue, 17m / 22m)
                && Near(h2.Shooting["fg2"].SmoothedValue, 17m / 24m)
                && Near(h2.Shooting["fg3"].SmoothedValue, 13m / 22m),
                "H2 smoothing borrowed H1 history or the wrong shot-type annual reference.");
            Check(h1.Shooting.Values.All(shooting => Near(shooting.PriorAttempts, 20m))
                && Near(h1.Metrics["fta"].Total, 4m),
                "Twenty reference attempts must not be inserted into raw current-season totals.");
        }
        Check(JsonSerializer.Serialize(annual) == annualBefore,
            "Calculating a daily state must not mutate its fixed annual reference.");

        var zero = Game(102, new(2026, 10, 22), Zero(), Zero(), Zero(), Zero());
        var annualOnly = calculator.Calculate(PlayerId, 2027, new(2026, 10, 23), [zero], annual)
            .Windows[5].Halves[CardScope.H1].Shooting["ft"];
        Check(annualOnly.Raw.Value is null && Near(annualOnly.Raw.Denominator, 0m)
            && Near(annualOnly.SmoothedValue, .4m) && annualOnly.AnnualOnly,
            "Zero current attempts must preserve a null raw percentage and explicitly identify annual-only smoothing.");
        var withoutReference = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [current])
            .Windows[5].Halves[CardScope.H1].Shooting["ft"];
        Check(Near(withoutReference.Raw.Value, .5m) && withoutReference.SmoothedValue is null,
            "A missing annual reference must preserve raw evidence and leave smoothing unknown.");

        var unavailable = current with
        {
            Periods = current.Periods.Select(period => period.ScopeNo == 1
                ? period with { Stats = period.Stats with { Ftm = null, Fta = null } } : period).ToArray()
        };
        var unknownCurrent = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [unavailable], annual)
            .Windows[5].Halves[CardScope.H1].Shooting["ft"];
        Check(unknownCurrent.Raw.ValidGames == 0 && unknownCurrent.SmoothedValue is null
            && !unknownCurrent.AnnualOnly && unknownCurrent.MissingReason == "current_shooting_unavailable",
            "Unavailable current shooting must not masquerade as an observed zero-attempt annual-only profile.");

        var emptyCurrent = calculator.Calculate(PlayerId, 2027, new(2026, 10, 1), [current], annual);
        var emptyHalf = emptyCurrent.Windows[5].Halves[CardScope.H1];
        Check(emptyCurrent.Status == "empty_current_season"
            && emptyHalf.Metrics["minutesPlayed"].Total is null
            && emptyHalf.Metrics["minutesPlayed"].PerGame is null
            && emptyHalf.Shooting["ft"].AnnualOnly && Near(emptyHalf.Shooting["ft"].SmoothedValue, .4m),
            "An empty current season must keep absent metric evidence distinct from its explicit annual-only reference.");

        var older = Game(103, new(2026, 10, 20), Stats(600, ftm: 0, fta: 9), Zero(), Zero(), Zero());
        var newer = Game(104, new(2026, 10, 21), Stats(600, ftm: 1, fta: 1), Zero(), Zero(), Zero());
        var weighted = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [older, newer], annual)
            .Windows[5].Halves[CardScope.H1].Shooting["ft"];
        Check(Near(weighted.Raw.Value, .1m) && Near(weighted.Raw.WeightedValue, .11318676689522818m)
            && Near(weighted.SmoothedValue, .31212117300880277m),
            "Smoothing must consume weighted count channels, not a raw percentage or unweighted counts.");
    }

    private static void VerifyDifferenceCoverage()
    {
        var games = Enumerable.Range(1, 25).Select(index =>
        {
            var game = VolumeGame(index, new DateOnly(2026, 10, 1).AddDays(index - 1), index);
            if (index == 25) return game;
            return game with
            {
                IsStarter = null,
                Periods = game.Periods.Select(period => period.ScopeNo == 2
                    ? period with { Stats = period.Stats with { Pts = null } } : period).ToArray()
            };
        }).ToArray();
        var daily = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 26), games);
        var points = daily.Differences.Single(difference => difference.ShortWindow == 5
            && difference.LongWindow == 10 && difference.Scope == CardScope.H1
            && difference.MetricKey == "pts" && difference.ValueKind == "perGame");
        Check(daily.Windows[5].GamesPlayed == 5
            && daily.Windows[5].Halves[CardScope.H1].Metrics["pts"].ValidGames == 1
            && daily.Windows[5].Halves[CardScope.H1].Metrics["pts"].MissingGames == 4
            && Near(points.Difference, 0m) && points.Status == "partial_coverage",
            "A complete game window with only one valid metric observation must not label its numerical difference fully supported.");
        var starters = daily.Differences.Single(difference => difference.ShortWindow == 5
            && difference.LongWindow == 10 && difference.Scope is null
            && difference.MetricKey == "starterFrequency" && difference.ValueKind == "ratio");
        Check(daily.Windows[5].StarterFrequency.ValidGames == 1
            && daily.Windows[5].StarterFrequency.MissingGames == 4
            && starters.Status == "partial_coverage",
            "Global starter differences must report missing first-five evidence even when both game windows are full.");
    }

    private static void VerifyImpossibleTeamSharesAndJointShotMasks()
    {
        var impossible = Game(210, new(2026, 10, 21), Stats(300, fga: 10), Zero(), Zero(), Zero());
        impossible = WithTeam(impossible, Stats(1500, fga: 5), Zero());
        var invalidShare = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 22), [impossible]);
        var half = invalidShare.SeasonToDate.Halves[CardScope.H1];
        Check(half.Ratios["teamFgaShare"].Value is null
            && half.Ratios["teamFgaShare"].ValidGames == 0
            && half.Ratios["teamFgaShare"].MissingGames == 1
            && Near(half.Metrics["fga"].Total, 10m),
            "A player's attempts exceeding matched team attempts must be excluded from team share without erasing player counts.");
        Check(half.Issues.Any(issue => issue.Code == "player_count_exceeds_team_count"),
            "An impossible player/team share must retain an explicit half-level quality reason.");

        // All original FG/3P pair bounds hold, but the derived 2PM=3 exceeds 2PA=1.
        var inconsistentTwo = Game(211, new(2026, 10, 21),
            Stats(300, fgm: 3, fga: 3, fg3m: 0, fg3a: 2), Zero(), Zero(), Zero());
        var valid = Game(212, new(2026, 10, 22),
            Stats(300, fgm: 1, fga: 4, fg3m: 0, fg3a: 1), Zero(), Zero(), Zero());
        var mixed = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 23), [inconsistentTwo, valid]);
        var shots = mixed.SeasonToDate.Halves[CardScope.H1];
        var twoShare = shots.Ratios["fg2AttemptShare"];
        var threeShare = shots.Ratios["fg3AttemptShare"];
        Check(twoShare.ValidGames == 1 && twoShare.MissingGames == 1
            && threeShare.ValidGames == 1 && threeShare.MissingGames == 1
            && Near(twoShare.Value, .75m) && Near(threeShare.Value, .25m)
            && Near(twoShare.Value + threeShare.Value, 1m),
            "Complementary two/three-point attempt shares must use one joint valid mask and sum to one.");
        Check(Near(shots.Metrics["fga"].Total, 7m) && Near(shots.Metrics["fg3a"].Total, 3m),
            "A shared shot-preference exclusion must preserve independently valid raw FGA and 3PA evidence.");
    }

    private static void VerifyPairedDenominators()
    {
        var first = Game(201, new(2026, 10, 21), Stats(300, fga: 4), Zero(), Zero(), Zero());
        first = WithTeam(first, Stats(1500, fga: 20), Zero());
        var second = Game(202, new(2026, 10, 22), Stats(300, fga: 9), Zero(), Zero(), Zero());
        second = WithTeam(second, Stats(1500, fga: 20) with { Fga = null }, Zero());
        var result = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 23), [first, second]);
        var half = result.SeasonToDate.Halves[CardScope.H1];
        var teamShare = half.Ratios["teamFgaShare"];
        Check(Near(half.Metrics["fga"].Total, 13m) && Near(teamShare.Numerator, 4m)
            && Near(teamShare.Denominator, 20m) && Near(teamShare.Value, .2m),
            "Team shares must use the same valid player/team games instead of dividing unrelated totals.");
        Check(teamShare.ValidGames == 1 && teamShare.MissingGames == 1,
            "A missing team denominator must be visible without discarding valid player shot totals.");

        var partial = second with
        {
            Periods = second.Periods.Select(period => period.ScopeNo == 1
                ? period with { Stats = period.Stats with { Ftm = null, Fta = 50 } } : period).ToArray()
        };
        var paired = new DailyStateCalculator().Calculate(PlayerId, 2027, new(2026, 10, 23), [first, partial]);
        var ft = paired.SeasonToDate.Halves[CardScope.H1].Shooting["ft"].Raw;
        Check(Near(paired.SeasonToDate.Halves[CardScope.H1].Metrics["fta"].Total, 50m)
            && Near(ft.Numerator, 0m) && Near(ft.Denominator, 0m) && ft.Value is null,
            "A known attempts count with unknown makes cannot contribute only its denominator to shooting percentage.");
    }

    private static void VerifySeasonAndDateBoundaries()
    {
        var eligible = VolumeGame(301, new(2026, 10, 21), 3);
        var previous = VolumeGame(302, new(2026, 1, 1), 100) with { SeasonEndYear = 2026 };
        var sameDay = VolumeGame(303, new(2026, 10, 22), 100);
        var future = VolumeGame(304, new(2026, 10, 23), 100);
        var notFinal = VolumeGame(305, new(2026, 10, 20), 100) with { IsFinal = false };
        var preseason = VolumeGame(306, new(2026, 10, 19), 100) with { GameType = "preseason" };
        var doesNotCount = VolumeGame(307, new(2026, 10, 18), 100) with { CountsTowardRegularSeason = false };
        var otherPlayer = VolumeGame(308, new(2026, 10, 17), 100) with { PlayerId = 99 };
        CardGameInput[] all = [previous, eligible, sameDay, future, notFinal, preseason, doesNotCount, otherPlayer];
        var calculator = new DailyStateCalculator();
        var daily = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), all);
        Check(daily.SeasonToDate.GamesObserved == 1 && daily.SeasonToDate.PlayedGameIds.SequenceEqual([301L])
            && Near(daily.SeasonToDate.Halves[CardScope.H1].Metrics["pts"].Total, 3m),
            "Daily state admitted another season/player, same-day/future game or ineligible fixture.");
        Check(daily.Windows.Values.All(window => window.GamesPlayed == 1),
            "Current-season windows must not fill their prefix with annual reference observations.");
        var before = JsonSerializer.Serialize(daily);
        var futureAdded = calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [.. all, VolumeGame(309, new(2026, 11, 1), 500)]);
        Check(JsonSerializer.Serialize(futureAdded) == before,
            "Adding a future game changed a previously cut daily result.");
        var empty = calculator.Calculate(PlayerId, 2027, new(2026, 10, 1), all);
        Check(empty.SeasonToDate.GamesObserved == 0 && empty.Windows.Values.All(window => window.GamesPlayed == 0),
            "Season-start state must expose an empty current prefix, without future or prior-season substitution.");

        var annualCalculator = new SeasonCardCalculator();
        var annual = annualCalculator.Calculate(PlayerId, 2026, all, true);
        var referenceOnly = annualCalculator.Calculate(PlayerId, 2026, [previous], true);
        Check(JsonSerializer.Serialize(annual) == JsonSerializer.Serialize(referenceOnly)
            && annual.Summary.PlayedGameIds.SequenceEqual([302L]),
            "New target-season games changed a completed season's fixed annual card.");
        var annualBefore = JsonSerializer.Serialize(annual);
        _ = calculator.Calculate(PlayerId, 2027, new(2026, 10, 24), all, annual);
        Check(JsonSerializer.Serialize(annual) == annualBefore,
            "Using a fixed annual card while advancing daily history mutated the annual result.");
    }

    private static void VerifyTeamStintsAndDeterminism()
    {
        var a1 = VolumeGame(401, new(2026, 10, 21), 1) with { FranchiseId = 10, TeamSeasonId = 100 };
        var a2 = VolumeGame(402, new(2026, 10, 22), 2) with { FranchiseId = 10, TeamSeasonId = 101 };
        var b = VolumeGame(403, new(2026, 10, 23), 3) with { FranchiseId = 20, TeamSeasonId = 200 };
        var a3 = VolumeGame(404, new(2026, 10, 24), 4) with { FranchiseId = 10, TeamSeasonId = 100 };
        CardGameInput[] games = [a1, a2, b, a3];
        var calculator = new DailyStateCalculator();
        var ordered = calculator.Calculate(PlayerId, 2027, new(2026, 10, 25), games);
        Check(ordered.TeamStints.Count == 3
            && ordered.TeamStints.Select(stint => stint.FranchiseId).SequenceEqual([10L, 20L, 10L]),
            "Observed A to B to A must produce three stints, while a changed team-season identity alone must not split a franchise stint.");
        var shuffled = calculator.Calculate(PlayerId, 2027, new(2026, 10, 25), [b, a3, a1, a2]);
        Check(JsonSerializer.Serialize(ordered) == JsonSerializer.Serialize(shuffled),
            "Changing input enumeration order changed the semantic card output.");

        var original = new List<CardPeriodInput>(a1.Periods);
        var frozen = a1 with { Periods = original };
        original.Clear();
        Check(frozen.Periods.Count == 4 && ScopeProjector.Project(frozen).H1.Stats.Pts == 1,
            "Input observations retain a mutable caller-owned period collection.");
        Check(ordered.SeasonToDate.Halves.Count == 2 && ordered.SeasonToDate.Halves.Keys.All(scope => scope is CardScope.H1 or CardScope.H2),
            "Public card scopes must remain H1/H2 instead of silently adding full-game or overtime profiles.");
        Throws<NotSupportedException>(() => ((IDictionary<int, CardWindowSummary>)ordered.Windows).Clear(),
            "A caller must not be able to mutate a published window dictionary.");
        Throws<NotSupportedException>(() => ((IList<long>)ordered.SeasonToDate.PlayedGameIds).Clear(),
            "A caller must not be able to mutate a published game-evidence list.");
    }

    private static void VerifyAnnualSameDateRoster()
    {
        var date = new DateOnly(2023, 2, 9);
        var oldTeamInactive = Nonappearance(831, date, CardParticipation.Inactive) with
        { SeasonEndYear = 2023, FranchiseId = 10, TeamSeasonId = 100 };
        var newTeamInactive = Nonappearance(832, date, CardParticipation.Inactive) with
        { SeasonEndYear = 2023, FranchiseId = 20, TeamSeasonId = 200 };
        var annual = new SeasonCardCalculator();
        var inactive = annual.Calculate(PlayerId, 2023, [oldTeamInactive, newTeamInactive], true);
        var reversedInactive = annual.Calculate(PlayerId, 2023, [newTeamInactive, oldTeamInactive], true);
        Check(inactive.Status == "no_played_games" && inactive.Summary.GamesObserved == 2
            && inactive.Summary.GamesPlayed == 0 && inactive.Summary.GamesParticipationKnown == 2
            && inactive.Summary.Participation.Value == 0m && inactive.Summary.Participation.Denominator == 2m
            && inactive.Summary.RosterGameIds.ToHashSet().SetEquals([831L, 832L]),
            "Same-date inactive trade observations must both remain in the annual roster/participation base.");
        Check(inactive.Summary.Halves[CardScope.H1].Metrics["rosterMinutesPlayed"]
                is { Total: 0m, PerGame: 0m, ValidGames: 2, MissingGames: 0 }
            && inactive.Summary.Halves[CardScope.H1].Metrics["secondsPlayed"] is { Total: null, ValidGames: 0 },
            "Two verified inactive records must retain roster zeros without inventing played-game statistics.");
        Check(inactive.TeamStints.Count == 0
            && inactive.Issues.Any(issue => issue.Code == "same_date_roster_order_ambiguous")
            && inactive.Issues.Any(issue => issue.Code == "team_stints_unavailable_same_date"),
            "Annual same-date trade rows must expose unavailable team chronology instead of inventing an ordered stint.");
        Check(JsonSerializer.Serialize(inactive) == JsonSerializer.Serialize(reversedInactive),
            "Annual same-date inactive serialization depends on caller enumeration order.");

        var newTeamPlayed = VolumeGame(832, date, 4) with
        { SeasonEndYear = 2023, FranchiseId = 20, TeamSeasonId = 200 };
        var mixed = annual.Calculate(PlayerId, 2023, [oldTeamInactive, newTeamPlayed], true);
        var mixedReversed = annual.Calculate(PlayerId, 2023, [newTeamPlayed, oldTeamInactive], true);
        Check(mixed.Status == "ready" && mixed.ProfileVersion == "season-card-v3"
            && mixed.Summary.GamesObserved == 2 && mixed.Summary.GamesPlayed == 1
            && mixed.Summary.GamesParticipationKnown == 2 && mixed.Summary.Participation.Value == .5m
            && mixed.Summary.StarterFrequency.Value == 1m && mixed.Summary.PlayedGameIds.SequenceEqual([832L]),
            "Mixed same-date played/inactive observations must keep independent annual played and roster denominators.");
        foreach (var scope in new[] { CardScope.H1, CardScope.H2 })
        {
            var half = mixed.Summary.Halves[scope];
            Check(half.Metrics["pts"] is { Total: 4m, PerGame: 4m, ValidGames: 1, MissingGames: 0,
                    WeightedTotal: 4m, WeightedPerGame: 4m, WeightSum: 1m }
                && half.Metrics["rosterMinutesPlayed"] is { Total: 10m, PerGame: 5m, ValidGames: 2,
                    WeightedTotal: 10m, WeightedPerGame: 5m, WeightSum: 2m }
                && mixed.Summary.WindowSize is null && mixed.Summary.HalfLife is null,
                "Annual same-date aggregation dropped observations or introduced a recency weighting/pseudo-order.");
        }
        Check(mixed.TeamStints.Count == 0
            && mixed.Issues.Any(issue => issue.Code == "same_date_roster_order_ambiguous")
            && mixed.Issues.Any(issue => issue.Code == "team_stints_unavailable_same_date")
            && JsonSerializer.Serialize(mixed) == JsonSerializer.Serialize(mixedReversed),
            "Mixed same-date annual output invented team chronology or changed under input reversal.");

        var oldTeamPlayed = VolumeGame(831, date, 6) with { SeasonEndYear = 2023 };
        var bothPlayed = annual.Calculate(PlayerId, 2023, [oldTeamPlayed, newTeamPlayed], true);
        Check(bothPlayed.Summary.GamesPlayed == 2
            && bothPlayed.Summary.Halves[CardScope.H1].Metrics["pts"] is { Total: 10m, PerGame: 5m, ValidGames: 2 }
            && bothPlayed.TeamStints.Count == 0
            && JsonSerializer.Serialize(bothPlayed) == JsonSerializer.Serialize(annual.Calculate(PlayerId, 2023,
                [newTeamPlayed, oldTeamPlayed], true)),
            "Annual same-date played games must sum commutatively and preserve both played-game observations.");

        var daily = new DailyStateCalculator();
        Throws<ArgumentException>(() => daily.Calculate(PlayerId, 2023, new(2023, 2, 10),
            [oldTeamInactive, newTeamInactive], profileVersion: CardCalculationProfile.LegacyDailyVersion),
            "The legacy daily profile must retain its strict same-date rejection.");
        Throws<ArgumentException>(() => daily.Calculate(PlayerId, 2023, new(2023, 2, 10),
            [oldTeamInactive, newTeamPlayed]),
            "Daily recency must still reject mixed same-date observations instead of ranking them by GameId.");
        Throws<ArgumentException>(() => annual.Calculate(PlayerId, 2023, [oldTeamInactive, oldTeamInactive], true),
            "Annual same-date permission must not allow duplicate player/game identity double counting.");
    }

    private static void VerifyDailyEquivalentInactiveRoster()
    {
        var date = new DateOnly(2025, 2, 5);
        // Match the actual frozen trade-day source: both teams list Inactive, but
        // quarter participation and player statistics are unavailable, not zeros.
        var washington = IncompleteInactive(3199, date) with
        { PlayerId = 170, SeasonEndYear = 2025, FranchiseId = 11, TeamSeasonId = 90 };
        var sacramento = IncompleteInactive(3206, date) with
        { PlayerId = 170, SeasonEndYear = 2025, FranchiseId = 22, TeamSeasonId = 89 };
        var calculator = new DailyStateCalculator();
        var original = JsonSerializer.Serialize(new[] { washington, sacramento });
        var before = calculator.Calculate(170, 2025, date, [washington, sacramento]);
        Check(before.SeasonToDate.GamesObserved == 0 && before.TeamStints.Count == 0,
            "Trade-day observations must not enter their own cutoff or create early warnings.");
        var result = calculator.Calculate(170, 2025, date.AddDays(1), [washington, sacramento]);
        Check(result.ProfileVersion == CardCalculationProfile.DailyVersion
            && result.Status == "no_played_games" && result.SeasonToDate.GamesObserved == 2
            && result.SeasonToDate.GamesPlayed == 0 && result.SeasonToDate.GamesParticipationKnown == 2
            && result.SeasonToDate.Participation is { Value: 0m, Numerator: 0m, Denominator: 2m },
            "Equivalent inactive rows must both count as observed nonappearances under the new profile.");
        Check(result.SeasonToDate.RosterGameIds.SequenceEqual([3199L, 3206L])
            && result.SeasonToDate.PlayedGameIds.Count == 0
            && result.DaysSinceLastObservation == 1 && result.DaysSinceLastParticipation is null,
            "Accepting the inactive pair changed identity evidence, played windows or recency dates.");
        foreach (var scope in new[] { CardScope.H1, CardScope.H2 })
            Check(result.SeasonToDate.Halves[scope].Metrics["rosterMinutesPlayed"]
                is { Total: null, PerGame: null, ValidGames: 0, MissingGames: 2 }
                && result.SeasonToDate.Halves[scope].Metrics["pts"].Total is null,
                "Incomplete inactive periods must stay unknown instead of becoming invented zero minutes/statistics.");
        Check(result.TeamStints.Count == 0
            && result.Issues.Where(issue => issue.Code == "same_date_roster_order_ambiguous")
                .Select(issue => issue.GameId).Order().SequenceEqual(new long?[] { 3199, 3206 })
            && result.Issues.Any(issue => issue.Code == "same_date_inactive_rosters_equivalent")
            && result.Issues.Any(issue => issue.Code == "team_stints_unavailable_same_date"),
            "Accepted trade-day groups must expose equivalence and unavailable chronology without fabricating stints.");
        Check(JsonSerializer.Serialize(result) == JsonSerializer.Serialize(calculator.Calculate(170, 2025,
                date.AddDays(1), [sacramento, washington]))
            && original == JsonSerializer.Serialize(new[] { washington, sacramento }),
            "Inactive acceptance must be deterministic and leave its frozen nullable source unchanged.");
        Throws<SameDateRosterAmbiguousException>(() => calculator.Calculate(170, 2025, date.AddDays(1),
            [washington, sacramento], profileVersion: CardCalculationProfile.LegacyDailyVersion),
            "Existing v2 frozen calculations must not acquire v3 same-date semantics.");
    }

    private static void VerifyDailyInactiveRosterWindowBoundaries()
    {
        var date = new DateOnly(2026, 10, 26);
        var older = Enumerable.Range(1, 25).Select(index => VolumeGame(10_000 + index,
            date.AddDays(-index), index % 4 + 1)).ToArray();
        var calculator = new DailyStateCalculator();
        foreach (var incomplete in new[] { false, true })
        foreach (var newerCount in new[] { 0, 3, 4, 5, 8, 9, 10, 18, 19, 20, 21 })
        {
            var first = incomplete ? IncompleteInactive(50_001, date)
                : Nonappearance(50_001, date, CardParticipation.Inactive);
            var second = first with { GameId = 50_002, FranchiseId = 20, TeamSeasonId = 200 };
            var newer = Enumerable.Range(1, newerCount).Select(index => VolumeGame(20_000 + index,
                date.AddDays(index), index % 3 + 1)).ToArray();
            CardGameInput[] games = [.. older, first, second, .. newer];
            var cutoff = date.AddDays(newerCount + 1);
            var result = calculator.Calculate(PlayerId, 2027, cutoff, games);
            var reversed = calculator.Calculate(PlayerId, 2027, cutoff, games.Reverse());
            Check(JsonSerializer.Serialize(result) == JsonSerializer.Serialize(reversed),
                "Input order changed an accepted tie at a roster window boundary.");
            // Swap the old/new franchise identities assigned to the stable tie IDs.
            // The numeric contract must not depend on which equivalent identity wins
            // the final slot of the 5/10/20 roster window.
            CardGameInput[] swapped = [.. older, first with { GameId = second.GameId },
                second with { GameId = first.GameId }, .. newer];
            var alternate = calculator.Calculate(PlayerId, 2027, cutoff, swapped);
            Check(NumericWindow(result.SeasonToDate) == NumericWindow(alternate.SeasonToDate)
                && JsonSerializer.Serialize(result.Differences) == JsonSerializer.Serialize(alternate.Differences),
                "Changing equivalent same-date identity order altered season totals or window differences.");
            var played = games.Where(game => game.Participation == CardParticipation.Played)
                .OrderByDescending(game => game.GameDate).ToArray();
            foreach (var size in CardCalculationProfile.WindowLengths)
            {
                var window = result.Windows[size];
                var roster = games.OrderByDescending(game => game.GameDate).ThenBy(game => game.GameId)
                    .Take(size).ToArray();
                var inactiveCount = roster.Count(game => game.Participation == CardParticipation.Inactive);
                var weight = roster.Select((game, rank) => new
                { game.Participation, Value = (decimal)Math.Pow(2d, -(double)rank / size) }).ToArray();
                var weightedParticipation = weight.Where(row => row.Participation == CardParticipation.Played)
                    .Sum(row => row.Value) / weight.Sum(row => row.Value);
                Check(window.GamesObserved == size && window.GamesPlayed == size
                    && window.RosterGameIds.SequenceEqual(roster.Select(game => game.GameId))
                    && window.PlayedGameIds.SequenceEqual(played.Take(size).Select(game => game.GameId))
                    && window.GamesParticipationKnown == size
                    && Near(window.Participation.Value, (decimal)(size - inactiveCount) / size)
                    && Near(window.Participation.WeightedValue, weightedParticipation),
                    "Inactive tie handling changed fixed window size, played membership or rank-decay participation.");
                Check(NumericWindow(window) == NumericWindow(alternate.Windows[size]),
                    "Equivalent inactive rows changed numeric results when the roster window cuts through their tie.");
                foreach (var scope in new[] { CardScope.H1, CardScope.H2 })
                    Check(window.Halves[scope].Metrics["rosterMinutesPlayed"].MissingGames
                            == (incomplete ? inactiveCount : 0),
                        "Equivalent inactive ties erased the distinction between missing roster minutes and covered zeros.");
            }
        }
    }

    private static void VerifyDailyInactiveRosterRejections()
    {
        var date = new DateOnly(2026, 11, 1);
        var first = IncompleteInactive(60_001, date);
        var second = first with { GameId = 60_002, FranchiseId = 20, TeamSeasonId = 200 };
        var calculator = new DailyStateCalculator();
        var variants = new[]
        {
            Nonappearance(second.GameId, date, CardParticipation.Inactive), // covered zero vs unknown minute
            second with { Participation = CardParticipation.Played },
            second with { Participation = CardParticipation.Unknown },
            second with { Participation = CardParticipation.DidNotPlay },
            second with { IsStarter = true },
            second with { Periods = second.Periods.Select((period, index) => index == 0
                ? period with { Stats = null! } : period).ToArray() },
            second with { Periods = second.Periods.Select((period, index) => index == 0
                ? period with { Participated = true } : period).ToArray() },
            second with { Periods = second.Periods.Select((period, index) => index == 0
                ? period with { Stats = new CardStats { SecondsPlayed = 1 } } : period).ToArray() },
            second with { Periods = second.Periods.Select((period, index) => index == 0
                ? period with { Stats = new CardStats { Pts = 1 } } : period).ToArray() }
        };
        foreach (var invalid in variants)
        {
            try
            {
                _ = calculator.Calculate(PlayerId, 2027, date.AddDays(1), [first, invalid]);
                throw new InvalidOperationException("A mixed, contradictory or numerically inequivalent inactive tie was accepted.");
            }
            catch (SameDateRosterAmbiguousException exception)
            {
                Check(exception.PlayerId == PlayerId && exception.GameDate == date
                    && exception.GameIds.SequenceEqual([60_001L, 60_002L])
                    && exception.Code == "daily_same_date_roster_ambiguous",
                    "Rejected same-date groups must preserve actionable player/date/game identity evidence.");
            }
        }
        Throws<ArgumentException>(() => calculator.Calculate(PlayerId, 2027, date.AddDays(1), [first, first]),
            "Inactive equivalence must not allow the same player/game identity twice.");
        var ordinary = Enumerable.Range(1, 28).Select(index => VolumeGame(61_000 + index,
            date.AddDays(-index), index % 4 + 1)).ToArray();
        var current = calculator.Calculate(PlayerId, 2027, date, ordinary);
        var legacy = calculator.Calculate(PlayerId, 2027, date, ordinary,
            profileVersion: CardCalculationProfile.LegacyDailyVersion);
        Check(JsonSerializer.Serialize(current with { ProfileVersion = legacy.ProfileVersion })
                == JsonSerializer.Serialize(legacy),
            "The v3 profile changed ordinary no-tie daily results rather than only version metadata.");
    }

    private static string NumericWindow(CardWindowSummary window) => JsonSerializer.Serialize(window with
    {
        RosterGameIds = Array.Empty<long>(), PlayedGameIds = Array.Empty<long>(),
        Halves = window.Halves.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Issues = Array.Empty<CardIssue>() })
    });

    private static CardGameInput IncompleteInactive(long id, DateOnly date) =>
        Nonappearance(id, date, CardParticipation.Inactive) with
        {
            IsStarter = null,
            Periods = Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope,
                false, null, new(), Issues: new[] { new CardIssue("player_basic_unavailable", GameId: id, ScopeNo: (short)scope) })).ToArray()
        };

    private static void VerifyInvalidInputBoundaries()
    {
        var game = VolumeGame(501, new(2026, 10, 21), 1);
        var calculator = new DailyStateCalculator();
        Throws<ArgumentException>(() => calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [game, game]),
            "Duplicate eligible game identity must be rejected instead of double counting.");
        Throws<ArgumentException>(() => calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [game, game with { GameId = 502 }]),
            "Multiple same-player source-day games must not acquire invented chronology from GameId.");
        Throws<ArgumentException>(() => new SeasonCardCalculator().Calculate(PlayerId, 2027, [game], false),
            "An unclosed season cannot be declared a fixed annual reference.");
        var wrongPlayer = new SeasonCardCalculator().Calculate(99, 2026,
            [game with { PlayerId = 99, SeasonEndYear = 2026, GameDate = new(2026, 1, 1) }], true);
        Throws<ArgumentException>(() => calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [game], wrongPlayer),
            "Annual reference must belong to the same canonical player.");
        var wrongYear = new SeasonCardCalculator().Calculate(PlayerId, 2027, [game], true);
        Throws<ArgumentException>(() => calculator.Calculate(PlayerId, 2027, new(2026, 10, 22), [game], wrongYear),
            "Target season's future year-end card cannot be used as its own prior-season reference.");
        Throws<ArgumentException>(() => ScopeProjector.Project(game with { Periods = [.. game.Periods, game.Periods[0]] }),
            "Duplicate quarter inputs must be rejected instead of picked or summed silently.");
    }

    private static CardGameInput VolumeGame(long id, DateOnly date, int volume) => Game(id, date,
        Zero(), Stats(600, ftm: volume, fta: 2 * volume + 1), Zero(), Stats(600, ftm: volume, fta: 2 * volume + 1));

    private static CardGameInput Game(long id, DateOnly date, CardStats q1, CardStats q2, CardStats q3, CardStats q4) =>
        new(id, PlayerId, 2027, date, 10, 100, CardParticipation.Played, true,
            [new(1, true, true, q1), new(2, true, true, q2), new(3, true, true, q3), new(4, true, true, q4)]);

    private static CardGameInput Nonappearance(long id, DateOnly date, CardParticipation participation) =>
        new(id, PlayerId, 2027, date, 10, 100, participation, false,
            Enumerable.Range(1, 4).Select(scope => new CardPeriodInput((short)scope, true, false, new())).ToArray());

    private static CardGameInput WithTeam(CardGameInput game, CardStats first, CardStats second) => game with
    {
        Periods = game.Periods.Select(period => period.ScopeNo switch
        {
            1 => period with { TeamStats = first },
            2 => period with { TeamStats = second },
            _ => period
        }).ToArray()
    };

    private static CardStats Zero() => Stats(0);

    private static CardStats Stats(int seconds, int fgm = 0, int fga = 0, int fg3m = 0, int fg3a = 0,
        int ftm = 0, int fta = 0) => new()
    {
        SecondsPlayed = seconds, Fgm = fgm, Fga = fga, Fg3m = fg3m, Fg3a = fg3a,
        Ftm = ftm, Fta = fta, Pts = 2 * fgm + fg3m + ftm,
        Orb = 0, Drb = 0, Trb = 0, Ast = 0, Stl = 0, Blk = 0, Tov = 0, Pf = 0
    };

    private static bool Near(decimal? actual, decimal expected) => actual.HasValue && Math.Abs(actual.Value - expected) < .00000001m;

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, message); return; }
        throw new InvalidOperationException(message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
