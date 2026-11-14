namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

public sealed partial class R05Analyzer
{
    public R05PlayerDetail Detail(long gameId, long playerId)
    {
        if (!forecasts.TryGetValue((gameId, playerId), out var forecast)) throw new KeyNotFoundException();
        var (today, row) = forecast;
        var prior = playerHistory[playerId].TakeWhile(h => h.Date < today.Date).ToArray();
        var stint = prior.Where(h => h.Stint == today.Stint).ToArray();
        var windows = new[] { 5, 10, 20 }.Select(size => Window(stint.TakeLast(size), size)).ToArray();
        var previous5 = Window(stint.SkipLast(5).TakeLast(5), 5);
        var allRole = stint.Where(h => SameRole(today, h)).ToArray();
        var all = Contrast(allRole);
        var similar = Contrast(allRole.Where(h => SimilarH1(today.H1, h.H1)));
        var timeline = prior.Select(h => new R05History(h.Game.GameId, h.Date, h.Team, h.Role.TeamName, h.Stint == today.Stint,
            h.H1, h.H2, h.Role.IsStarter, h.Role.Role, h.Context, h.MissingAhead)).ToArray();
        var leaders = today.Ahead.Select(id => DescribeAhead(today, id)).ToArray();
        return new(row, today.H2, windows, previous5, all, similar, leaders, timeline,
            windows[0].ValidH1 == 5 && previous5.ValidH1 == 5 ? windows[0].MeanH1Seconds - previous5.MeanH1Seconds : null,
            windows[0].ValidH2 == 5 && previous5.ValidH2 == 5 ? windows[0].MeanH2Seconds - previous5.MeanH2Seconds : null);
    }

    private R05Ahead DescribeAhead(Observation o, long id)
    {
        var today = o.Game.Players.SingleOrDefault(p => p.PlayerId == id && p.TeamSeasonId == o.Team);
        var prior = playerHistory.TryGetValue(id, out var all) ? all.TakeWhile(h => h.Date < o.Date).ToArray() : [];
        // If the leader has moved teams, completed earlier stints at this same franchise do not feed the current stint.
        var last = prior.LastOrDefault();
        var current = prior.Where(h => h.Team == o.Team && h.Stint == last?.Stint && h.H2.HasValue).ToArray();
        var name = today?.PlayerName ?? o.Game.UnlistedRoster.FirstOrDefault(p => p.PlayerId == id && p.TeamSeasonId == o.Team)?.PlayerName
            ?? last?.Role.PlayerName;
        return new(id, name, today != null, today?.H1Seconds, current.Select(h => (double?)h.H2).Average(), current.Length);
    }

    private R05Contrast Contrast(IEnumerable<Observation> observations)
    {
        var rows = observations.ToArray();
        var present = Cohort(rows.Where(h => h.Context == "present"));
        var absent = Cohort(rows.Where(h => h.Context == "absent"));
        return new(present, absent, absent.Games >= minimum && present.Games >= minimum ? absent.MeanH2Seconds - present.MeanH2Seconds : null);
    }

    private static R05Cohort Cohort(IEnumerable<Observation> rows)
    {
        var values = rows.Select(h => h.H2).OfType<int>().Order().ToArray();
        if (values.Length == 0) return new(0, null, null);
        var median = (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2.0;
        return new(values.Length, values.Average(), median);
    }

    private static R05Window Window(IEnumerable<Observation> observations, int size)
    {
        var rows = observations.ToArray();
        var h1 = rows.Select(h => h.H1).ToArray();
        var h2 = rows.Select(h => h.H2).ToArray();
        var validH2 = h2.OfType<int>().ToArray();
        var positive = validH2.Where(v => v > 0).ToArray();
        var starters = rows.Select(h => h.Role.IsStarter).OfType<bool>().ToArray();
        return new(size, rows.Length, h1.Count(v => v.HasValue), validH2.Length, h1.Average(), h2.Average(),
            Slope(h1), Slope(h2), starters.Length > 0 ? (double)starters.Count(s => s) / starters.Length : null,
            validH2.Length > 0 ? (double)positive.Length / validH2.Length : null, positive.Length > 0 ? positive.Average() : null);
    }

    private static double? Slope(int?[] seconds)
    {
        // Keep the candidate-appearance index when a value is missing. Zero minutes is a valid observation.
        double x = 0, y = 0, xx = 0, xy = 0;
        var count = 0;
        for (var i = 0; i < seconds.Length; i++)
        {
            if (seconds[i] is not int value) continue;
            x += i;
            y += value;
            xx += i * i;
            xy += i * value;
            count++;
        }
        return count >= 2 ? (count * xy - x * y) / (count * xx - x * x) : null;
    }
}
