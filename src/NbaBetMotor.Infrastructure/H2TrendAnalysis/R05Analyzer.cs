using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

/// <summary>Evaluates one frozen season. Every row from a day is forecast before any outcome from that day enters history.</summary>
public sealed partial class R05Analyzer
{
    private sealed record Observation(R04Game Game, R04PlayerRow Role, long[] Ahead,
        string Context, int MissingAhead, int Stint, bool IsTransfer)
    {
        public DateOnly Date => Game.GameDate;
        public long Team => Role.TeamSeasonId;
        public long Player => Role.PlayerId;
        public int? H1 => Role.H1Seconds;
        public int? H2 => Role.H2Seconds;
    }

    private readonly Dictionary<long, List<Observation>> playerHistory = [];
    private readonly Dictionary<(long Team, string Role, bool? Starter, string Context), List<Observation>> peerHistory = [];
    private readonly Dictionary<(long Game, long Player), (Observation Today, R05PlayerRow Row)> forecasts = [];
    private readonly int tolerance, minimum, priorWeight;
    public IReadOnlyList<R05PlayerRow> Rows { get; }

    public R05Analyzer(IEnumerable<R04Game> seasonGames, int toleranceSeconds, int minGames, int peerWeight = 5,
        IReadOnlyDictionary<long, string?>? previousTeams = null)
    {
        if (toleranceSeconds is < 0 or > 1440) throw new ArgumentOutOfRangeException(nameof(toleranceSeconds));
        if (minGames is < 1 or > 82) throw new ArgumentOutOfRangeException(nameof(minGames));
        if (peerWeight <= 0) throw new ArgumentOutOfRangeException(nameof(peerWeight));
        tolerance = toleranceSeconds;
        minimum = minGames;
        priorWeight = peerWeight;
        var games = seasonGames.Where(g => g.ExclusionReason == null).OrderBy(g => g.GameDate).ThenBy(g => g.GameId).ToArray();
        if (games.Select(g => g.SeasonEndYear).Distinct().Count() > 1) throw new ArgumentException("One season per analysis.", nameof(seasonGames));
        var sourceRoles = new R04Analyzer(games, tolerance, minimum);
        var output = new List<R05PlayerRow>();
        foreach (var day in games.GroupBy(g => g.GameDate))
        {
            var pending = new List<Observation>();
            foreach (var game in day)
            {
                var roster = sourceRoles.Game(game.GameId);
                foreach (var role in roster.Players)
                {
                    if (!playerHistory.TryGetValue(role.PlayerId, out var prior))
                        playerHistory.Add(role.PlayerId, prior = []);
                    var last = prior.LastOrDefault();
                    var previous = previousTeams?.GetValueOrDefault(role.PlayerId);
                    var transfer = last == null ? previous != null && role.TeamName != null && previous != role.TeamName
                        : last.Team != role.TeamSeasonId || last.IsTransfer;
                    var stint = last == null ? 1 : last.Team == role.TeamSeasonId ? last.Stint : last.Stint + 1;
                    var (ahead, context, missing) = RosterContext(game, role.TeamSeasonId, role.PrimaryPosition, role.Rank);
                    var today = new Observation(game, role, ahead, context, missing, stint, transfer);
                    pending.Add(today);
                    if (!game.IsScored) continue;
                    var row = Forecast(today, prior.Where(o => o.Stint == stint).ToArray());
                    output.Add(row);
                    forecasts.Add((game.GameId, role.PlayerId), (today, row));
                }
            }

            foreach (var o in pending)
            {
                playerHistory[o.Player].Add(o);
                var key = (o.Team, o.Role.Role, o.Role.IsStarter, o.Context);
                if (!peerHistory.TryGetValue(key, out var peers)) peerHistory.Add(key, peers = []);
                peers.Add(o);
            }
        }
        Rows = output;
    }

    internal static (long[] Ahead, string Context, int Missing) RosterContext(R04Game game, long teamSeasonId, string? position, int? rank)
    {
        if (rank == null) return ([], "unknown", 0);
        if (rank <= 1) return ([], "not_applicable", 0);
        var chart = game.DepthCharts.SingleOrDefault(c => c.TeamSeasonId == teamSeasonId);
        var ahead = chart?.Placements.Where(p => p.PositionCode == position && p.Rank >= 1 && p.Rank < rank)
            .Distinct().OrderBy(p => p.Rank).ToArray() ?? [];
        var ids = ahead.Select(p => p.PlayerId).Distinct().ToArray();
        if (ids.Length != rank - 1 || ahead.Length != ids.Length || ahead.Select(p => p.Rank).Distinct().Count() != ids.Length)
            return (ids, "unknown", 0);
        var absent = ids.Count(id => !game.Players.Any(p => p.PlayerId == id && p.TeamSeasonId == teamSeasonId));
        return (ids, absent == 0 ? "present" : "absent", absent);
    }

    private bool SimilarH1(int? h1, int? previous) => h1.HasValue && previous.HasValue &&
        (h1 == 0 || previous == 0 ? h1 == previous : Math.Abs(h1.Value - previous.Value) <= tolerance);

    private static bool SameRole(Observation a, Observation b) => a.Role.PrimaryPosition == b.Role.PrimaryPosition
        && a.Role.Rank == b.Role.Rank;

    private R05PlayerRow Forecast(Observation o, Observation[] stint)
    {
        var recent = Window(stint.TakeLast(5), 5);
        var trendWindow = Window(stint.TakeLast(10), 10);
        var recentSeconds = recent.MeanH2Seconds;
        // A five-game mean is centred three eligible appearances before the upcoming appearance.
        var trend = trendWindow.ValidH2 == 10
            ? Clamp(recentSeconds + 3 * trendWindow.H2SlopeSeconds)
            : recentSeconds;
        var byRole = stint.Where(h => SameRole(o, h) && SimilarH1(o.H1, h.H1)).ToArray();
        var groups = Contrast(byRole);
        var matched = byRole.Where(h => o.Context != "unknown" && h.Context == o.Context
            && o.Role.IsStarter.HasValue && h.Role.IsStarter == o.Role.IsStarter && h.H2.HasValue).ToArray();
        var personal = matched.Length > 0 ? matched.Average(h => (double)h.H2!.Value) : (double?)null;
        double? context = trend;
        if (groups.DifferenceSeconds.HasValue && o.Context is "present" or "absent")
        {
            var poolMean = (groups.Present.Games * groups.Present.MeanH2Seconds + groups.Absent.Games * groups.Absent.MeanH2Seconds)
                / (groups.Present.Games + groups.Absent.Games);
            var conditional = o.Context == "present" ? groups.Present.MeanH2Seconds : groups.Absent.MeanH2Seconds;
            context = Clamp(trend + conditional - poolMean);
        }

        var peers = FindPeers(o);
        double? standalone = matched.Length >= minimum ? personal : null;
        double? weight = peers.Mean.HasValue ? (double)matched.Length / (matched.Length + priorWeight)
            : standalone.HasValue ? 1 : null;
        var blend = peers.Mean.HasValue ? weight * (personal ?? 0) + (1 - weight) * peers.Mean : standalone;
        var r = o.Role;
        return new(o.Game.GameId, o.Date, o.Player, r.PlayerName, o.Team, r.TeamName, o.H1,
            r.Role, r.PrimaryPosition, r.IsStarter, o.Context, r.LeaderH1Zero, o.MissingAhead, o.IsTransfer,
            stint.Length + 1, matched.Length, peers.Games, peers.Rows, peers.Scope, weight, recentSeconds, trend, context,
            standalone, peers.Mean, blend, r.ExpectedH2Seconds);
    }

    private (int Games, int Rows, string Scope, double? Mean) FindPeers(Observation o)
    {
        if (o.Context == "unknown" || o.H1 == null || o.Role.IsStarter == null ||
            !peerHistory.TryGetValue((o.Team, o.Role.Role, o.Role.IsStarter, o.Context), out var pool))
            return (0, 0, "none", null);
        var eligible = pool.Where(h => h.Player != o.Player && h.H2.HasValue && SimilarH1(o.H1, h.H1)).ToArray();
        var exact = SummarizePeers(eligible.Where(h => h.Role.PrimaryPosition == o.Role.PrimaryPosition), "exact_position");
        if (exact.Mean.HasValue) return exact;
        return SummarizePeers(eligible, "team_role");
    }

    private (int Games, int Rows, string Scope, double? Mean) SummarizePeers(IEnumerable<Observation> peers, string scope)
    {
        var groups = peers.GroupBy(h => h.Game.GameId).ToArray();
        return (groups.Length, groups.Sum(g => g.Count()), groups.Length == 0 ? "none" : scope,
            groups.Length >= minimum ? groups.Average(g => g.Average(h => (double)h.H2!.Value)) : null);
    }

    private static double? Clamp(double? value) => value.HasValue ? Math.Clamp(value.Value, 0.0, 1440.0) : null;
}
