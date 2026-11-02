using System.Collections.ObjectModel;

namespace NbaBetMotor.Application.PlayerCards;

internal static class CardCalculationEngine
{
    internal static readonly (string Key, Func<CardStats, decimal?> Read)[] Metrics =
    [
        ("secondsPlayed", s => s.SecondsPlayed), ("minutesPlayed", s => s.SecondsPlayed / 60m),
        ("fgm", s => s.Fgm), ("fga", s => s.Fga), ("fg2m", s => s.Fg2m), ("fg2a", s => s.Fg2a),
        ("fg3m", s => s.Fg3m), ("fg3a", s => s.Fg3a), ("ftm", s => s.Ftm), ("fta", s => s.Fta),
        ("orb", s => s.Orb), ("drb", s => s.Drb), ("trb", s => s.Trb), ("ast", s => s.Ast),
        ("stl", s => s.Stl), ("blk", s => s.Blk), ("tov", s => s.Tov), ("pf", s => s.Pf), ("pts", s => s.Pts)
    ];

    internal static ProjectedCardGame[] Select(long playerId, int seasonEndYear,
        IEnumerable<CardGameInput> games, DateOnly? cutoff = null, bool allowSameDateRoster = false)
    {
        if (playerId <= 0) throw new ArgumentOutOfRangeException(nameof(playerId));
        if (seasonEndYear is < 2 or > 9998) throw new ArgumentOutOfRangeException(nameof(seasonEndYear));
        ArgumentNullException.ThrowIfNull(games);
        var inputs = games.ToArray();
        if (inputs.Any(g => g is null))
            throw new ArgumentException("Card game inputs cannot contain null entries.", nameof(games));
        var selected = inputs.Where(g => g.PlayerId == playerId && g.SeasonEndYear == seasonEndYear
            && g.IsFinal && g.CountsTowardRegularSeason && g.GameType == "regular_season"
            && (!cutoff.HasValue || g.GameDate < cutoff.Value)).ToArray();
        if (selected.GroupBy(g => g.GameId).Any(group => group.Count() > 1))
            throw new ArgumentException("Duplicate player/game inputs must be resolved before calculation.", nameof(games));
        // A source date is not a finish timestamp: never invent an intra-day ranking from GameId.
        if (!allowSameDateRoster && selected.GroupBy(g => g.GameDate).Any(group => group.Count() > 1))
            throw new ArgumentException("Multiple games on one player/source date have no unambiguous recency order.", nameof(games));
        foreach (var game in selected)
        {
            if (game.GameId <= 0 || game.FranchiseId <= 0 || game.TeamSeasonId <= 0)
                throw new ArgumentException("Canonical game, franchise and team-season IDs must be positive.", nameof(games));
            if (!Enum.IsDefined(game.Participation))
                throw new ArgumentException("Unknown participation enum value.", nameof(games));
            if (game.GameDate < new DateOnly(seasonEndYear - 1, 10, 1)
                || game.GameDate >= new DateOnly(seasonEndYear, 10, 1))
                throw new ArgumentException("Game date does not belong to its October-to-September season.", nameof(games));
        }
        return selected.OrderByDescending(g => g.GameDate).ThenBy(g => g.GameId).Select(ScopeProjector.Project).ToArray();
    }

    internal static CardWindowSummary Summarize(ProjectedCardGame[] all, int? window,
        SeasonCardResult? reference, bool daily)
    {
        var roster = all.Take(window ?? all.Length).ToArray();
        var played = all.Where(IsPlayed).Take(window ?? all.Length).ToArray();
        var weightedPlayed = Weight(played, window);
        var weightedRoster = Weight(roster, window);
        var halves = new Dictionary<CardScope, CardScopeSummary>();
        foreach (var scope in new[] { CardScope.H1, CardScope.H2 })
        {
            var ratioIssues = new List<CardIssue>();
            var metrics = new Dictionary<string, CardMetricSummary>(StringComparer.Ordinal);
            foreach (var metric in Metrics)
                metrics.Add(metric.Key, Aggregate(weightedPlayed, g => metric.Read(Half(g, scope).Stats)));
            metrics.Add("rosterMinutesPlayed", Aggregate(weightedRoster,
                g => IsParticipationKnown(g) ? Half(g, scope).Stats.SecondsPlayed / 60m : null));

            var shooting = new Dictionary<string, CardShootingSummary>(StringComparer.Ordinal);
            AddShot("ft", s => s.Ftm, s => s.Fta);
            AddShot("fg2", s => s.Fg2m, s => s.Fg2a);
            AddShot("fg3", s => s.Fg3m, s => s.Fg3a);

            var ratios = new Dictionary<string, CardRatioSummary>(StringComparer.Ordinal)
            {
                ["fg2AttemptShare"] = AttemptShare(s => s.Fg2a),
                ["fg3AttemptShare"] = AttemptShare(s => s.Fg3a),
                ["ftAttemptRatio"] = StatRatio(s => s.Fta, s => s.Fga),
                ["efg"] = StatRatio(s => s.Fgm.HasValue && s.Fg3m.HasValue ? s.Fgm + .5m * s.Fg3m : null, s => s.Fga),
                ["astTov"] = StatRatio(s => s.Ast, s => s.Tov),
                ["courtTimeShare"] = Ratio(weightedPlayed, g => (Half(g, scope).Stats.SecondsPlayed, 1440m)),
                ["teamFgaShare"] = TeamRatio("teamFgaShare", s => s.Fga),
                ["teamFtaShare"] = TeamRatio("teamFtaShare", s => s.Fta),
                ["teamFg3aShare"] = TeamRatio("teamFg3aShare", s => s.Fg3a)
            };
            halves.Add(scope, new(scope, Freeze(metrics), Freeze(shooting), Freeze(ratios),
                Issues(roster.Concat(played).SelectMany(g => Half(g, scope).Issues).Concat(ratioIssues))));

            void AddShot(string key, Func<CardStats, decimal?> made, Func<CardStats, decimal?> attempted)
            {
                var raw = StatRatio(made, attempted);
                decimal? prior = reference?.Summary.Halves[scope].Shooting[key].Raw.Value;
                decimal? smoothed = null;
                string? reason = null;
                var annualOnly = false;
                if (daily)
                {
                    if (!prior.HasValue) reason = "annual_reference_unavailable";
                    else if (raw.ValidGames == 0 && (played.Length > 0 || roster.Any(g => !IsParticipationKnown(g))))
                        reason = "current_shooting_unavailable";
                    else
                    {
                        var attempts = raw.WeightedDenominator ?? 0m;
                        smoothed = ((raw.WeightedNumerator ?? 0m) + CardCalculationProfile.ShotPriorAttempts * prior.Value)
                            / (attempts + CardCalculationProfile.ShotPriorAttempts);
                        annualOnly = attempts == 0;
                    }
                }
                shooting.Add(key, new(raw, smoothed, prior, annualOnly, reason,
                    daily ? CardCalculationProfile.ShotPriorAttempts : 0m));
            }

            CardRatioSummary StatRatio(Func<CardStats, decimal?> n, Func<CardStats, decimal?> d) =>
                Ratio(weightedPlayed, g => (n(Half(g, scope).Stats), d(Half(g, scope).Stats)));

            CardRatioSummary AttemptShare(Func<CardStats, decimal?> read) => Ratio(weightedPlayed, g =>
            {
                var stats = Half(g, scope).Stats;
                return stats.Fg2a.HasValue && stats.Fg3a.HasValue && stats.Fga.HasValue
                    ? (read(stats), (decimal?)stats.Fga) : (null, null);
            });

            CardRatioSummary TeamRatio(string key, Func<CardStats, decimal?> read) => Ratio(weightedPlayed, g =>
            {
                var half = Half(g, scope);
                var player = read(half.Stats);
                var team = half.TeamStats is null ? null : read(half.TeamStats);
                if (player.HasValue && team.HasValue && player > team)
                {
                    ratioIssues.Add(new("player_count_exceeds_team_count", key, g.Source.GameId));
                    return (null, null);
                }
                return (player, team);
            });
        }

        var participation = Ratio(weightedRoster, g => IsParticipationKnown(g)
            ? (IsPlayed(g) ? 1m : 0m, 1m) : (null, null));
        var starters = Ratio(weightedPlayed, g => g.Source.IsStarter.HasValue
            ? (g.Source.IsStarter.Value ? 1m : 0m, 1m) : (null, null));
        var h2Share = Ratio(weightedPlayed, g => (g.H2.Stats.SecondsPlayed,
            g.H1.Stats.SecondsPlayed.HasValue && g.H2.Stats.SecondsPlayed.HasValue
                ? (decimal)g.H1.Stats.SecondsPlayed.Value + g.H2.Stats.SecondsPlayed.Value : null));
        return new(window, window, roster.Length, played.Length, roster.Count(IsParticipationKnown),
            Freeze(played.Select(g => g.Source.GameId)), Freeze(roster.Select(g => g.Source.GameId)),
            roster.Length == 0 ? null : roster[^1].Source.GameDate,
            roster.FirstOrDefault()?.Source.GameDate, played.FirstOrDefault()?.Source.GameDate,
            participation, starters, Freeze(halves), h2Share);
    }

    internal static IReadOnlyList<CardTeamStint> Stints(ProjectedCardGame[] all)
    {
        var result = new List<CardTeamStint>();
        var current = new List<ProjectedCardGame>();
        foreach (var game in all.Reverse())
        {
            if (current.Count > 0 && current[^1].Source.FranchiseId != game.Source.FranchiseId) Flush();
            current.Add(game);
        }
        Flush();
        return Freeze(result);

        void Flush()
        {
            if (current.Count == 0) return;
            result.Add(new(result.Count + 1, current[0].Source.FranchiseId,
                Freeze(current.Select(g => g.Source.TeamSeasonId).Distinct().Order()),
                current[0].Source.GameDate, current[^1].Source.GameDate, current.Count, current.Count(IsPlayed)));
            current.Clear();
        }
    }

    internal static IReadOnlyList<CardIssue> GameIssues(ProjectedCardGame[] games) => Issues(games.SelectMany(g =>
        g.H1.Issues.Concat(g.H2.Issues).Concat(ParticipationIssues(g))));

    private static IEnumerable<CardIssue> ParticipationIssues(ProjectedCardGame game)
    {
        if (game.Source.Participation == CardParticipation.Unknown)
            yield return new("unknown_game_participation", GameId: game.Source.GameId);
        else if (!IsParticipationKnown(game))
            yield return new("game_participation_conflict", GameId: game.Source.GameId);
        if (game.Source.Participation == CardParticipation.Played && !game.Source.IsStarter.HasValue)
            yield return new("unknown_starter_status", GameId: game.Source.GameId);
    }

    internal static IReadOnlyList<CardIssue> Issues(IEnumerable<CardIssue> issues) => Freeze(issues.Distinct()
        .OrderBy(i => i.GameId).ThenBy(i => i.ScopeNo).ThenBy(i => i.MetricKey, StringComparer.Ordinal)
        .ThenBy(i => i.Code, StringComparer.Ordinal));

    internal static bool IsParticipationKnown(ProjectedCardGame game)
    {
        if (game.Source.Participation == CardParticipation.Unknown) return false;
        if (game.Source.Participation == CardParticipation.Played) return true;
        if (game.H1.Issues.Concat(game.H2.Issues).Any(i => i.Code == "nonappearance_conflict")) return false;
        return game.H1.Participated != true && game.H2.Participated != true
            && !Metrics.Any(m => m.Read(game.H1.Stats) is > 0 || m.Read(game.H2.Stats) is > 0);
    }

    private static bool IsPlayed(ProjectedCardGame game) => game.Source.Participation == CardParticipation.Played;

    private static ProjectedCardHalf Half(ProjectedCardGame game, CardScope scope) => scope == CardScope.H1 ? game.H1 : game.H2;

    private static WeightedGame[] Weight(ProjectedCardGame[] games, int? halfLife) => games
        .Select((game, rank) => new WeightedGame(game, halfLife.HasValue
            ? (decimal)Math.Pow(2d, -(double)rank / halfLife.Value) : 1m)).ToArray();

    private static CardMetricSummary Aggregate(WeightedGame[] rows, Func<ProjectedCardGame, decimal?> read)
    {
        var valid = rows.Select(r => (r.Weight, Value: read(r.Game))).Where(r => r.Value.HasValue).ToArray();
        if (valid.Length == 0) return new(null, null, 0, rows.Length, null, null, 0m, null);
        var total = valid.Sum(r => r.Value!.Value);
        var weight = valid.Sum(r => r.Weight);
        var weighted = valid.Sum(r => r.Value!.Value * r.Weight);
        return new(total, total / valid.Length, valid.Length, rows.Length - valid.Length, weighted, weighted / weight,
            weight, weight * weight / valid.Sum(r => r.Weight * r.Weight));
    }

    private static CardRatioSummary Ratio(WeightedGame[] rows,
        Func<ProjectedCardGame, (decimal? Numerator, decimal? Denominator)> read)
    {
        var valid = rows.Select(r => (r.Weight, Pair: read(r.Game)))
            .Where(r => r.Pair.Numerator.HasValue && r.Pair.Denominator.HasValue).ToArray();
        if (valid.Length == 0) return new(null, null, null, null, null, null, 0, rows.Length);
        var n = valid.Sum(r => r.Pair.Numerator!.Value);
        var d = valid.Sum(r => r.Pair.Denominator!.Value);
        var wn = valid.Sum(r => r.Weight * r.Pair.Numerator!.Value);
        var wd = valid.Sum(r => r.Weight * r.Pair.Denominator!.Value);
        return new(d == 0 ? null : n / d, wd == 0 ? null : wn / wd, n, d, wn, wd,
            valid.Length, rows.Length - valid.Length);
    }

    internal static IReadOnlyDictionary<string, decimal?> Values(CardWindowSummary summary, CardScope? scope)
    {
        var values = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        if (!scope.HasValue)
        {
            values.Add("participation/ratio", summary.Participation.Value);
            values.Add("participation/weightedRatio", summary.Participation.WeightedValue);
            values.Add("starterFrequency/ratio", summary.StarterFrequency.Value);
            values.Add("starterFrequency/weightedRatio", summary.StarterFrequency.WeightedValue);
            values.Add("h2TimeShare/ratio", summary.H2TimeShare.Value);
            values.Add("h2TimeShare/weightedRatio", summary.H2TimeShare.WeightedValue);
        }
        else
        {
            var half = summary.Halves[scope.Value];
            foreach (var (key, metric) in half.Metrics)
            {
                values.Add(key + "/perGame", metric.PerGame);
                values.Add(key + "/weightedPerGame", metric.WeightedPerGame);
            }
            foreach (var (key, shot) in half.Shooting)
            {
                values.Add(key + "/ratio", shot.Raw.Value);
                values.Add(key + "/weightedRatio", shot.Raw.WeightedValue);
                values.Add(key + "/smoothedRatio", shot.SmoothedValue);
            }
            foreach (var (key, ratio) in half.Ratios)
            {
                values.Add(key + "/ratio", ratio.Value);
                values.Add(key + "/weightedRatio", ratio.WeightedValue);
            }
        }
        return Freeze(values);
    }

    internal static IReadOnlyList<CardWindowDifference> Differences(IReadOnlyDictionary<int, CardWindowSummary> windows)
    {
        var result = new List<CardWindowDifference>();
        foreach (var (shortN, longN) in new[] { (5, 10), (10, 20), (5, 20) })
        foreach (var scope in new CardScope?[] { null, CardScope.H1, CardScope.H2 })
        {
            var shortValues = Values(windows[shortN], scope);
            var longValues = Values(windows[longN], scope);
            foreach (var (key, shortValue) in shortValues)
            {
                var longValue = longValues[key];
                var parts = key.Split('/');
                var rosterBasis = parts[0] is "participation" or "rosterMinutesPlayed";
                var shortCount = rosterBasis ? windows[shortN].GamesObserved : windows[shortN].GamesPlayed;
                var longCount = rosterBasis ? windows[longN].GamesObserved : windows[longN].GamesPlayed;
                var missing = MissingSupport(windows[shortN], scope, parts[0])
                    + MissingSupport(windows[longN], scope, parts[0]);
                result.Add(new(shortN, longN, scope, parts[0], parts[1], shortValue, longValue,
                    shortValue - longValue, longValue.HasValue && longValue != 0 ? (shortValue - longValue) / longValue : null,
                    !shortValue.HasValue || !longValue.HasValue ? "insufficient_evidence"
                        : shortCount < shortN || longCount < longN ? "partial_window"
                        : missing > 0 ? "partial_coverage" : "available"));
            }
        }
        return Freeze(result);
    }

    private static int MissingSupport(CardWindowSummary summary, CardScope? scope, string key)
    {
        if (!scope.HasValue) return key switch
        {
            "participation" => summary.Participation.MissingGames,
            "starterFrequency" => summary.StarterFrequency.MissingGames,
            "h2TimeShare" => summary.H2TimeShare.MissingGames,
            _ => throw new InvalidOperationException("Unknown global comparison metric.")
        };
        var half = summary.Halves[scope.Value];
        if (half.Metrics.TryGetValue(key, out var metric)) return metric.MissingGames;
        if (half.Shooting.TryGetValue(key, out var shot)) return shot.Raw.MissingGames;
        return half.Ratios[key].MissingGames;
    }

    internal static IReadOnlyList<T> Freeze<T>(IEnumerable<T> values) => Array.AsReadOnly(values.ToArray());
    internal static IReadOnlyDictionary<TKey, TValue> Freeze<TKey, TValue>(Dictionary<TKey, TValue> values) where TKey : notnull =>
        new ReadOnlyDictionary<TKey, TValue>(new Dictionary<TKey, TValue>(values, values.Comparer));

    private sealed record WeightedGame(ProjectedCardGame Game, decimal Weight);
}
