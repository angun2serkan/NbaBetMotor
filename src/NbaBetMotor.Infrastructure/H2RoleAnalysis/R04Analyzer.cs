namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

/// <summary>Chronological analysis of the frozen R03 season. The only H2 values used to estimate a
/// player's expectation come from strictly earlier game dates in the same season.</summary>
public sealed partial class R04Analyzer
{
    private const int TeamBudgetSeconds = 5 * 24 * 60;
    private static readonly string[] Roles = ["first", "second", "other", "unranked"];
    private static readonly string[] Contexts = ["present", "absent", "unknown"];
    private static readonly string[] Positions = ["PG", "SG", "SF", "PF", "C"];
    private readonly int toleranceSeconds;
    private readonly int minGames;
    private readonly Dictionary<long, R04Game> games;
    private readonly Dictionary<long, Observation[]> byGame = [];
    private readonly Dictionary<(int Year, long Player), List<Observation>> byPlayer = [];
    private readonly Dictionary<long, R04Team[]> teamsByGame = [];

    private sealed record Observation(long GameId, DateOnly Date, int Year, R04SourcePlayer Player, string? Team,
        string Role, R04SourcePlacement? Primary, string Context, long? LeaderId, bool? LeaderH1Zero);

    public R04Analyzer(IEnumerable<R04Game> games, int toleranceSeconds, int minGames)
    {
        if (toleranceSeconds is < 0 or > 1440) throw new ArgumentOutOfRangeException(nameof(toleranceSeconds));
        if (minGames < 1) throw new ArgumentOutOfRangeException(nameof(minGames));
        this.toleranceSeconds = toleranceSeconds;
        this.minGames = minGames;
        this.games = games.Where(g => g.ExclusionReason == null).ToDictionary(g => g.GameId);
        foreach (var game in this.games.Values.OrderBy(g => g.GameDate).ThenBy(g => g.GameId))
        {
            var roster = game.Players.ToDictionary(p => (p.TeamSeasonId, p.PlayerId));
            var observations = game.Players.Select(p => Describe(game, p, roster))
                .OrderBy(o => Array.IndexOf(Roles, o.Role)).ThenBy(o => o.Player.TeamSeasonId)
                .ThenBy(o => PositionOrder(o.Primary?.PositionCode)).ThenBy(o => o.Player.PlayerId).ToArray();
            byGame.Add(game.GameId, observations);
            foreach (var row in observations)
            {
                var key = (row.Year, row.Player.PlayerId);
                if (!byPlayer.TryGetValue(key, out var list)) byPlayer.Add(key, list = []);
                list.Add(row);
            }
            var teamIds = new[] { game.HomeTeamSeasonId, game.AwayTeamSeasonId }.OfType<long>()
                .Concat(observations.Select(o => o.Player.TeamSeasonId)).Distinct().ToArray();
            teamsByGame.Add(game.GameId, teamIds.Select(id => DescribeTeam(game, id, observations)).ToArray());
        }
    }

    private static int PositionOrder(string? code)
    {
        var index = Array.IndexOf(Positions, code);
        return index >= 0 ? index : Positions.Length;
    }

    private static string? TeamName(R04Game g, long id) => id == g.HomeTeamSeasonId ? g.HomeTeam
        : id == g.AwayTeamSeasonId ? g.AwayTeam : null;

    internal static R04SourcePlacement? PrimaryPosition(R04SourcePlayer player) =>
        player.Positions.OrderBy(p => p.Rank).ThenBy(p => PositionOrder(p.PositionCode))
            .ThenBy(p => p.PositionCode, StringComparer.Ordinal).FirstOrDefault();

    private static Observation Describe(R04Game game, R04SourcePlayer player,
        Dictionary<(long TeamId, long PlayerId), R04SourcePlayer> roster)
    {
        // A multi-position player is counted once. Best rank wins, ties use PG, SG, SF, PF, C.
        var primary = PrimaryPosition(player);
        string role = primary?.Rank switch { 1 => "first", 2 => "second", null => "unranked", _ => "other" };
        var context = "not_applicable";
        long? leaderId = null;
        bool? leaderH1Zero = null;
        if (role == "second")
        {
            var chart = game.DepthCharts.SingleOrDefault(c => c.TeamSeasonId == player.TeamSeasonId);
            var leads = chart?.Placements.Where(p => p.PositionCode == primary!.PositionCode && p.Rank == 1)
                .Select(p => p.PlayerId).Distinct().ToArray() ?? [];
            if (leads.Length != 1 || leads[0] == player.PlayerId) context = "unknown";
            else
            {
                leaderId = leads[0];
                if (roster.TryGetValue((player.TeamSeasonId, leads[0]), out var lead))
                {
                    context = "present";
                    if (lead.H1Seconds.HasValue) leaderH1Zero = lead.H1Seconds == 0;
                }
                else context = "absent";
            }
        }
        return new(game.GameId, game.GameDate, game.SeasonEndYear, player, TeamName(game, player.TeamSeasonId),
            role, primary, context, leaderId, leaderH1Zero);
    }

    private static R04Team DescribeTeam(R04Game game, long id, Observation[] all)
    {
        var rows = all.Where(o => o.Player.TeamSeasonId == id).ToArray();
        var missing = rows.Count(o => !o.Player.H2Seconds.HasValue);
        int? Sum(string role)
        {
            var group = rows.Where(o => o.Role == role).ToArray();
            return rows.Length == 0 || group.Any(o => o.Player.H2Seconds == null) ? null : group.Sum(o => o.Player.H2Seconds!.Value);
        }
        var first = Sum("first");
        var second = Sum("second");
        var other = Sum("other");
        var unranked = Sum("unranked");
        var total = first + second + other + unranked;
        var status = total is null ? "missing_target" : total == TeamBudgetSeconds ? "complete" : "off_budget";
        return new(id, TeamName(game, id), first, second, other, unranked, total, total - TeamBudgetSeconds, missing, status);
    }

    private IEnumerable<Observation> Prior(Observation row) => byPlayer[(row.Year, row.Player.PlayerId)]
        .TakeWhile(h => h.Date < row.Date);

    private bool MatchesH1(int? query, int? prior)
    {
        if (!query.HasValue || !prior.HasValue) return false;
        if (query == 0 || prior == 0) return query == prior;
        return Math.Abs(query.Value - prior.Value) <= toleranceSeconds;
    }

    private static bool BackupPool(Observation current, Observation prior) =>
        prior.Role == "second" && prior.Player.TeamSeasonId == current.Player.TeamSeasonId
        && prior.Primary?.PositionCode == current.Primary?.PositionCode;

    private bool ConditionMatches(Observation row, Observation prior)
    {
        if (!MatchesH1(row.Player.H1Seconds, prior.Player.H1Seconds)) return false;
        if (row.Role != "second") return true;
        return row.Context != "unknown" && BackupPool(row, prior) && prior.Context == row.Context;
    }

    private string Status(Observation row, int valid, bool conditional)
    {
        if (row.Player.H1Seconds is null) return "missing_h1";
        if (conditional && row.Role == "second" && row.Context == "unknown") return "unknown_context";
        if (valid == 0) return "no_matches";
        return valid >= minGames ? "supported" : "low_support";
    }

    private R04PlayerRow SummaryRow(Observation row)
    {
        var valid = 0;
        var total = 0;
        foreach (var prior in Prior(row))
        {
            if (!ConditionMatches(row, prior) || prior.Player.H2Seconds is not int h2) continue;
            valid++;
            total += h2;
        }
        var status = Status(row, valid, true);
        var p = row.Player;
        return new(p.PlayerId, p.PlayerName, p.TeamSeasonId, row.Team, row.Role, row.Primary?.PositionCode,
            row.Primary?.Rank, p.IsStarter, p.H1Seconds, p.H2Seconds, row.Context, row.LeaderId, row.LeaderH1Zero,
            valid, status == "supported" ? (double)total / valid : null, status);
    }

    public R04GameAnalysis Game(long gameId)
    {
        var g = games.TryGetValue(gameId, out var game) ? game : throw new KeyNotFoundException();
        var teams = teamsByGame[g.GameId];
        return new(g.GameId, g.SeasonEndYear, g.GameDate, g.HomeTeam, g.AwayTeam, g.IsScored,
            teams, byGame[g.GameId].Select(SummaryRow).ToArray(), teams.SelectMany(t => FirstChoices(g, t)).ToArray());
    }

    private IEnumerable<R04FirstChoice> FirstChoices(R04Game game, R04Team team)
    {
        var chart = game.DepthCharts.SingleOrDefault(c => c.TeamSeasonId == team.TeamSeasonId);
        foreach (var position in Positions)
        {
            var leads = chart?.Placements.Where(p => p.PositionCode == position && p.Rank == 1)
                .Select(p => p.PlayerId).Distinct().Order().ToArray() ?? [];
            if (leads.Length == 0)
                yield return new(team.TeamSeasonId, team.TeamName, position, null, null, "unknown", null, null, null);
            foreach (var id in leads)
            {
                var player = game.Players.FirstOrDefault(p => p.TeamSeasonId == team.TeamSeasonId && p.PlayerId == id);
                var name = player?.PlayerName ?? game.UnlistedRoster.FirstOrDefault(p => p.TeamSeasonId == team.TeamSeasonId && p.PlayerId == id)?.PlayerName;
                if (name is null && byPlayer.TryGetValue((game.SeasonEndYear, id), out var history))
                    name = history.TakeWhile(p => p.Date < game.GameDate).LastOrDefault()?.Player.PlayerName;
                string status = leads.Length > 1 ? "ambiguous" : player is null ? "absent" : "present";
                yield return new(team.TeamSeasonId, team.TeamName, position, id, name, status, player?.H1Seconds, player?.H2Seconds, player?.IsStarter);
            }
        }
    }

    public R04PlayerAnalysis Detail(long gameId, long playerId)
    {
        if (!byGame.TryGetValue(gameId, out var rows)) throw new KeyNotFoundException();
        var row = rows.SingleOrDefault(o => o.Player.PlayerId == playerId) ?? throw new KeyNotFoundException();
        var prior = Prior(row).ToArray();
        var similar = prior.Where(o => MatchesH1(row.Player.H1Seconds, o.Player.H1Seconds)).ToArray();
        var rolePool = similar.Where(o => BackupPool(row, o)).ToArray();
        var windows = new[] { 0, 5, 10, 20 }.Select(size =>
        {
            var observations = size == 0 ? prior : prior.TakeLast(size);
            return new R04Window(size, Distribution(observations.Select(o => o.Player.H1Seconds)),
                Distribution(observations.Select(o => o.Player.H2Seconds)));
        }).ToArray();
        var points = prior.Select(o => new R04Point(o.GameId, o.Date, o.Player.TeamSeasonId, o.Team, o.Role,
            o.Primary?.PositionCode, o.Player.IsStarter, o.Context, o.LeaderH1Zero, o.Player.H1Seconds, o.Player.H2Seconds,
            MatchesH1(row.Player.H1Seconds, o.Player.H1Seconds), ConditionMatches(row, o))).ToArray();
        return new(gameId, row.Year, row.Date, SummaryRow(row), row.Player.Positions, row.Player.Card, windows,
            Cohort(row, similar), row.Role == "second" ? Cohort(row, rolePool.Where(o => o.Context == "present")) : null,
            row.Role == "second" ? Cohort(row, rolePool.Where(o => o.Context == "absent")) : null,
            points, toleranceSeconds, minGames);
    }

    private R04Cohort Cohort(Observation row, IEnumerable<Observation> prior)
    {
        var stats = Distribution(prior.Select(o => o.Player.H2Seconds));
        var status = Status(row, stats.Valid, false);
        return new(status, stats.Observations, stats.Valid, stats.Missing, status == "supported" ? stats.MeanSeconds : null,
            status == "supported" ? stats : null);
    }

    private static R04Distribution Distribution(IEnumerable<int?> values)
    {
        var all = values.ToArray();
        var sorted = all.OfType<int>().Order().ToArray();
        if (sorted.Length == 0) return new(all.Length, 0, all.Length, null, null, null, null, null, null, null, 0, null, null);
        double Quantile(double probability)
        {
            var index = (sorted.Length - 1) * probability;
            var i = (int)index;
            return sorted[i] + (sorted[(int)Math.Ceiling(index)] - sorted[i]) * (index - i);
        }
        var mean = sorted.Average();
        var positive = sorted.Where(n => n > 0).ToArray();
        return new(all.Length, sorted.Length, all.Length - sorted.Length, mean, Quantile(0.5), Quantile(0.25), Quantile(0.75),
            sorted[0], sorted[^1], sorted.Length > 1 ? Math.Sqrt(sorted.Sum(x => (x - mean) * (x - mean)) / (sorted.Length - 1)) : null,
            positive.Length, (double)positive.Length / sorted.Length, positive.Length == 0 ? null : positive.Average());
    }
}
