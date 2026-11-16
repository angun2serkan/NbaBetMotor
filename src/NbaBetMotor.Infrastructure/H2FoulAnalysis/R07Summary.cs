using NbaBetMotor.Infrastructure.Models;
using System.Globalization;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public static partial class R07Engine
{
    private sealed record Audit(R07Forecast Forecast, int? Actual);
    private static readonly string[] GroupIds = ["all", "starter", "bench_played", "bench_zero", "unknown"];
    private static readonly string[] Methods = ["r05", "raw", "linear", "category", "quarters"];
    private static readonly (string A,string B)[] Comparisons = [("raw", "linear"), ("raw", "category"),
        ("linear", "category"), ("category", "quarters"), ("raw", "quarters"), ("r05", "raw"),
        ("r05", "linear"), ("r05", "category"), ("r05", "quarters")];
    private static readonly string[] MarginBands = ["0", "1-5", "6-10", "11-15", "16-20", "21+", "unknown"];

    public static R07Summary Summarize(IReadOnlyList<R07Forecast> forecasts,
        IReadOnlyDictionary<(long GameId, long PlayerId), int?> actuals, int h1BandMinutes = 2)
    {
        if (h1BandMinutes is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(h1BandMinutes));
        var all = forecasts.Select(f => new Audit(f, actuals[(f.GameId, f.PlayerId)])).ToArray();
        var groups = new List<R07Cell>();
        var pairs = new List<R07Pair>();
        var margins = new List<R07Margin>();
        var fouls = new List<R07FoulCell>();
        var matched = new List<R07Matched>();
        var personal = new List<R07Matched>();

        foreach (var group in GroupIds)
        {
            var rows = group == "all" ? all : all.Where(r => r.Forecast.Group == group).ToArray();
            foreach (var method in Methods)
                groups.Add(new(group, method, Metrics(rows, method)));
            foreach (var (a, b) in Comparisons)
                pairs.Add(Pair(group, rows, a, b));

            var byMargin = rows.ToLookup(r => Magnitude(r.Forecast.Margin));
            foreach (var band in MarginBands)
            {
                var bandRows = byMargin[band].ToArray();
                string[] sides = band switch { "0" => ["all", "tied"], "unknown" => ["all", "unknown"],
                    _ => ["all", "leading", "trailing"] };
                foreach (var side in sides)
                {
                    var selected = side == "all" ? bandRows : bandRows.Where(r => Side(r.Forecast.Margin) == side).ToArray();
                    margins.Add(new(side, band, group, Pair(group, selected, "raw", "category"), Pair(group, selected, "r05", "category")));
                }
            }

            foreach (var pf in rows.GroupBy(r => FoulBand(r.Forecast.H1Pf)))
            {
                fouls.Add(FoulCell(group, "all", pf.Key, pf.ToArray()));
                foreach (var h in pf.GroupBy(r => H1Band(r.Forecast.H1Seconds, h1BandMinutes)))
                    fouls.Add(FoulCell(group, h.Key, pf.Key, h.ToArray()));
            }
            matched.Add(Match(group, rows, h1BandMinutes, false));
            personal.Add(Match(group, rows, h1BandMinutes, true));
        }
        return new(all.Length, all.Select(r => r.Forecast.GameId).Distinct().Count(),
            all.Count(r => r.Actual.HasValue && r.Forecast.R05Seconds.HasValue),
            groups.ToArray(), pairs.ToArray(), margins.ToArray(), fouls.ToArray(), matched.ToArray(), personal.ToArray());
    }

    private static double? Estimate(R07Forecast f, string method) => method switch
    {
        "r05" => f.R05Seconds, "raw" => f.RawSeconds, "linear" => f.LinearSeconds,
        "category" => f.CategorySeconds, "quarters" => f.QuartersSeconds,
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    private static R06Metrics Metrics(Audit[] rows, string method) =>
        H2PairedMetrics.Metrics(rows, method, r => r.Actual, (r,m) => Estimate(r.Forecast,m), r => r.Forecast.GameId);
    private static R07Pair Pair(string group, Audit[] rows, string baseline, string candidate) =>
        H2PairedMetrics.Pair(group, rows, baseline, candidate, r => r.Actual, (r,m) => Estimate(r.Forecast,m), r => r.Forecast.GameId);

    private static R07FoulCell FoulCell(string group, string h1, string pf, Audit[] subset)
    {
        var rows = subset.Where(r => r.Actual.HasValue).ToArray();
        double? mean = rows.Average(r => (double?)r.Actual);
        var scores = new Dictionary<long, double>();
        foreach (var r in rows) Accumulate(scores, r.Forecast.GameId, r.Actual!.Value - mean!.Value);
        var (low, high) = Interval(mean, scores, rows.Length);
        return new(group, h1, pf, subset.Length, rows.Length, scores.Count, rows.Average(r => (double?)r.Forecast.H1Seconds),
            mean, rows.Average(r => (double?)r.Forecast.Q1Pf), rows.Average(r => (double?)r.Forecast.Q2Pf), low, high);
    }

    private static string FoulBand(int? pf) => pf switch { null => "unknown", >= 4 => "4+", _ => pf.Value.ToString(CultureInfo.InvariantCulture) };
    private static string H1Band(int? seconds, int width) => seconds switch
    {
        null => "unknown", 0 => "zero", _ => ((seconds.Value - 1) / (60 * width) + 1).ToString(CultureInfo.InvariantCulture)
    };
    private static string Magnitude(int? margin) => (margin.HasValue ? Math.Abs(margin.Value) : (int?)null) switch
        { null => "unknown", 0 => "0", <= 5 => "1-5", <= 10 => "6-10", <= 15 => "11-15", <= 20 => "16-20", _ => "21+" };
    private static string Side(int? margin) => margin switch
        { null => "unknown", 0 => "tied", > 0 => "leading", _ => "trailing" };

    private static void Accumulate(Dictionary<long, double> scores, long gameId, double value) =>
        scores[gameId] = scores.GetValueOrDefault(gameId) + value;

    private static (double? Low, double? High) Interval(double? center, Dictionary<long, double> scores, int denominator) =>
        H2PairedMetrics.Interval(center, scores, denominator);
}
