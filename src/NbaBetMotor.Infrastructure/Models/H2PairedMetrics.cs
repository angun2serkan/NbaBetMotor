using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;

namespace NbaBetMotor.Infrastructure.Models;

internal static class H2PairedMetrics
{
    public static R06Metrics Metrics<T>(T[] rows, string method, Func<T,int?> outcome,
        Func<T,string,double?> estimate, Func<T,long> gameId)
    {
        var errors = new List<double>(rows.Length);
        var games = new HashSet<long>();
        var actual = 0d;
        var under = 0;
        var over = 0;
        foreach (var r in rows)
        {
            if (outcome(r) is not int y || estimate(r, method) is not double seconds) continue;
            var error = seconds - y;
            if (error < -1e-8) under++;
            if (error > 1e-8) over++;
            errors.Add(error);
            actual += y;
            games.Add(gameId(r));
        }
        var n = errors.Count;
        if (n == 0) return new(rows.Length, 0, 0, null, null, null, null, null, 0, 0, 0);
        errors.Sort();
        var median = (errors[(n - 1) / 2] + errors[n / 2]) / 2;
        var bias = errors.Average();
        return new(rows.Length, n, games.Count, actual / n + bias, actual / n, bias, median,
            errors.Average(Math.Abs), under, over, n - under - over);
    }

    public static R07Pair Pair<T>(string group, T[] subset, string baseline, string candidate, Func<T,int?> outcome,
        Func<T,string,double?> estimate, Func<T,long> gameId)
    {
        var rows = subset.Where(r => outcome(r).HasValue && estimate(r, baseline).HasValue
            && estimate(r, candidate).HasValue).ToArray();
        var a = Metrics(rows, baseline, outcome, estimate, gameId);
        var b = Metrics(rows, candidate, outcome, estimate, gameId);
        var gain = a.MaeSeconds - b.MaeSeconds;
        var scores = new Dictionary<long, double>();
        foreach (var r in rows)
        {
            var y = outcome(r)!.Value;
            var delta = Math.Abs(estimate(r, baseline)!.Value - y) - Math.Abs(estimate(r, candidate)!.Value - y);
            var id = gameId(r);
            scores[id] = scores.GetValueOrDefault(id) + delta - gain!.Value;
        }
        var (low, high) = Interval(gain, scores, rows.Length);
        // Eligible counts retain the original scope even when one forecast is absent.
        return new(group, baseline, candidate, a with { Eligible = subset.Length }, b with { Eligible = subset.Length }, gain, low, high);
    }

    // Cluster sandwich for a mean/influence-function contrast. Each game contributes one score
    // across all players/teams. Small game counts are displayed with the interval in the report.
    internal static (double? Low, double? High) Interval(double? center, Dictionary<long, double> scores, int denominator)
    {
        if (center == null || scores.Count < 2 || denominator <= 0) return (null, null);
        var variance = scores.Count / (scores.Count - 1d) * scores.Values.Sum(s => s * s);
        var radius = 1.959963984540054 * Math.Sqrt(variance) / denominator;
        return (center - radius, center + radius);
    }
}
