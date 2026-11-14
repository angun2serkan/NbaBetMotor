namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Projects complete quarter pairs into H1/H2 without using full-game totals or overtime.</summary>
public static class ScopeProjector
{
    public const string Version = "half-scope-projector-v1";

    private static readonly string[] MetricKeys =
    [
        "secondsPlayed", "fgm", "fga", "fg3m", "fg3a", "ftm", "fta", "fg2m", "fg2a",
        "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts"
    ];

    public static ProjectedCardGame Project(CardGameInput game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var periods = new Dictionary<short, CardPeriodInput>();
        foreach (var period in game.Periods)
        {
            if (period.ScopeNo < 0)
                throw new ArgumentException("Card period scopes cannot be negative.", nameof(game));
            if (!periods.TryAdd(period.ScopeNo, period))
                throw new ArgumentException($"Game {game.GameId} has duplicate scope {period.ScopeNo}.", nameof(game));
        }

        return new(game, ProjectHalf(game.GameId, CardScope.H1, 1, periods),
            ProjectHalf(game.GameId, CardScope.H2, 3, periods));
    }

    private static ProjectedCardHalf ProjectHalf(long gameId, CardScope scope, short firstScope,
        IReadOnlyDictionary<short, CardPeriodInput> inputs)
    {
        inputs.TryGetValue(firstScope, out var first);
        inputs.TryGetValue((short)(firstScope + 1), out var second);
        return ProjectHalf(gameId, scope, first, second, out _, out _);
    }

    /// <summary>Projects exactly the two quarters available to the caller, preserving missing observations.</summary>
    public static ProjectedCardHalf ProjectHalf(long gameId, CardScope scope, CardPeriodInput? firstInput,
        CardPeriodInput? secondInput, out CardStats? firstStats, out CardStats? secondStats)
    {
        short firstScope = scope switch { CardScope.H1 => 1, CardScope.H2 => 3, _ => throw new ArgumentOutOfRangeException(nameof(scope)) };
        var secondScope = (short)(firstScope + 1);
        if ((firstInput != null && firstInput.ScopeNo != firstScope) || (secondInput != null && secondInput.ScopeNo != secondScope))
            throw new ArgumentException("Quarter number does not match the requested half.");
        var issues = new List<CardIssue>();
        var first = ProjectPeriod(gameId, firstScope, firstInput, issues);
        var second = ProjectPeriod(gameId, secondScope, secondInput, issues);
        firstStats = firstInput == null ? null : first.Stats;
        secondStats = secondInput == null ? null : second.Stats;
        var stats = Sum(first.Stats, second.Stats, gameId, issues, team: false);
        var team = first.TeamStats is null && second.TeamStats is null ? null
            : Sum(first.TeamStats ?? new(), second.TeamStats ?? new(), gameId, issues, team: true);
        bool? participated = first.Participated == true || second.Participated == true ? true
            : first.Participated == false && second.Participated == false ? false : null;
        return new(scope, stats, team, participated, issues,
            (first.Covered ? 1 : 0) + (second.Covered ? 1 : 0),
            (first.DerivedZero ? 1 : 0) + (second.DerivedZero ? 1 : 0));
    }

    private static PeriodProjection ProjectPeriod(long gameId, short scope, CardPeriodInput? input, List<CardIssue> issues)
    {
        if (input == null)
        {
            issues.Add(new("missing_period", GameId: gameId, ScopeNo: scope));
            return new(new(), null, null, false, false);
        }

        foreach (var issue in input.Issues)
            issues.Add(issue with { GameId = issue.GameId ?? gameId, ScopeNo = issue.ScopeNo ?? scope });

        if (!input.HasCompleteCoverage)
        {
            issues.Add(new("incomplete_period_coverage", GameId: gameId, ScopeNo: scope));
            return new(new(), input.TeamStats is null ? null : new(), null, false, false);
        }

        ArgumentNullException.ThrowIfNull(input.Stats);
        var stats = Sanitize(input.Stats, gameId, scope, issues, team: false);
        var team = input.TeamStats is null ? null : Sanitize(input.TeamStats, gameId, scope, issues, team: true);
        if (input.Participated == false)
        {
            if (Values(input.Stats).Any(pair => pair.Key is not "fg2m" and not "fg2a" && pair.Value is > 0))
            {
                issues.Add(new("nonappearance_conflict", GameId: gameId, ScopeNo: scope));
                return new(new(), team, null, true, false);
            }

            // A verified nonappearance establishes zero counts; unknown source nulls remain untouched in the input.
            return new(FromValues(MetricKeys.ToDictionary(key => key, _ => (int?)0)), team, false, true, true);
        }

        return new(stats, team, input.Participated, true, false);
    }

    private static CardStats Sanitize(CardStats source, long gameId, short scope, List<CardIssue> issues, bool team)
    {
        var values = Values(source);
        foreach (var key in MetricKeys)
        {
            if (values[key] is not < 0) continue;
            values[key] = null;
            issues.Add(new(team ? "negative_team_count" : "negative_count", key, gameId, scope));
        }

        if (values["secondsPlayed"] > (team ? 3600 : 720))
        {
            values["secondsPlayed"] = null;
            issues.Add(new(team ? "team_duration_exceeds_period" : "duration_exceeds_period", "secondsPlayed", gameId, scope));
        }

        var invalid = new HashSet<string>(StringComparer.Ordinal);
        ValidatePair("fgm", "fga");
        ValidatePair("fg3m", "fg3a");
        ValidatePair("ftm", "fta");
        ValidatePair("fg3m", "fgm");
        ValidatePair("fg3a", "fga");
        foreach (var key in invalid) values[key] = null;

        var twoMade = Difference(values["fgm"], values["fg3m"]);
        var twoAttempts = Difference(values["fga"], values["fg3a"]);
        if (twoMade.HasValue && twoAttempts.HasValue && twoMade > twoAttempts)
        {
            issues.Add(new(team ? "invalid_team_two_point_counts" : "invalid_two_point_counts", "fg2m", gameId, scope));
            twoMade = null;
            twoAttempts = null;
        }
        if (source.Fg2m.HasValue && source.Fg2m != twoMade)
            issues.Add(new(team ? "derived_team_field_ignored" : "derived_field_ignored", "fg2m", gameId, scope));
        if (source.Fg2a.HasValue && source.Fg2a != twoAttempts)
            issues.Add(new(team ? "derived_team_field_ignored" : "derived_field_ignored", "fg2a", gameId, scope));
        values["fg2m"] = twoMade;
        values["fg2a"] = twoAttempts;
        return FromValues(values);

        void ValidatePair(string lowerKey, string upperKey)
        {
            if (!values[lowerKey].HasValue || !values[upperKey].HasValue || values[lowerKey] <= values[upperKey]) return;
            invalid.Add(lowerKey);
            invalid.Add(upperKey);
            issues.Add(new(team ? "inconsistent_team_counts" : "inconsistent_counts", lowerKey, gameId, scope));
            issues.Add(new(team ? "inconsistent_team_counts" : "inconsistent_counts", upperKey, gameId, scope));
        }
    }

    private static int? Difference(int? total, int? subset) => total.HasValue && subset.HasValue ? total.Value - subset.Value : null;

    private static CardStats Sum(CardStats first, CardStats second, long gameId, List<CardIssue> issues, bool team)
    {
        var left = Values(first);
        var right = Values(second);
        var totals = new Dictionary<string, int?>(StringComparer.Ordinal);
        foreach (var key in MetricKeys)
        {
            if (!left[key].HasValue || !right[key].HasValue)
            {
                totals[key] = null;
                continue;
            }
            var total = (long)left[key]!.Value + right[key]!.Value;
            if (total > int.MaxValue)
            {
                totals[key] = null;
                issues.Add(new(team ? "team_count_sum_overflow" : "count_sum_overflow", key, gameId));
            }
            else totals[key] = (int)total;
        }
        return FromValues(totals);
    }

    private static Dictionary<string, int?> Values(CardStats stats) => new(StringComparer.Ordinal)
    {
        ["secondsPlayed"] = stats.SecondsPlayed,
        ["fgm"] = stats.Fgm, ["fga"] = stats.Fga, ["fg3m"] = stats.Fg3m, ["fg3a"] = stats.Fg3a,
        ["ftm"] = stats.Ftm, ["fta"] = stats.Fta, ["fg2m"] = stats.Fg2m, ["fg2a"] = stats.Fg2a,
        ["orb"] = stats.Orb, ["drb"] = stats.Drb, ["trb"] = stats.Trb,
        ["ast"] = stats.Ast, ["stl"] = stats.Stl, ["blk"] = stats.Blk,
        ["tov"] = stats.Tov, ["pf"] = stats.Pf, ["pts"] = stats.Pts
    };

    private static CardStats FromValues(IReadOnlyDictionary<string, int?> values) => new()
    {
        SecondsPlayed = values["secondsPlayed"], Fgm = values["fgm"], Fga = values["fga"],
        Fg3m = values["fg3m"], Fg3a = values["fg3a"], Ftm = values["ftm"], Fta = values["fta"],
        Fg2m = values["fg2m"], Fg2a = values["fg2a"], Orb = values["orb"], Drb = values["drb"],
        Trb = values["trb"], Ast = values["ast"], Stl = values["stl"], Blk = values["blk"],
        Tov = values["tov"], Pf = values["pf"], Pts = values["pts"]
    };

    private sealed record PeriodProjection(CardStats Stats, CardStats? TeamStats, bool? Participated, bool Covered, bool DerivedZero);
}
