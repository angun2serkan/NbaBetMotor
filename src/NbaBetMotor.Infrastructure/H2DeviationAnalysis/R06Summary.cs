namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public static partial class R06Engine
{
    private static readonly string[] Groups = ["all", "starter", "bench_played", "bench_zero", "unknown"];
    private static readonly string[] Methods = ["r05", "raw", "deviation", "quarters"];
    private static readonly string[] Magnitudes = ["0", "1-5", "6-10", "11-15", "16-20", "21+", "unknown"];
    private static readonly string[] DeviationBands = ["below", "usual", "above", "insufficient"];
    private sealed record Audit(R06Forecast Forecast, int? Actual);

    public static R06Summary Summarize(IReadOnlyList<R06Forecast> forecasts,
        IReadOnlyDictionary<(long GameId, long PlayerId), int?> actuals, bool margin)
    {
        var rows = forecasts.Select(f => new Audit(f, actuals[(f.GameId, f.PlayerId)])).ToArray();
        var groups = new List<R06Cell>();
        var comparisons = new List<R06Pair>();
        var deviations = new List<R06DeviationCell>();
        var margins = new List<R06MarginCell>();
        var examples = new List<R06Example>();
        foreach (var group in Groups)
        {
            var subset = group == "all" ? rows : rows.Where(r => r.Forecast.Group == group).ToArray();
            if (margin)
            {
                foreach (var band in Magnitudes)
                {
                    var bandRows = subset.Where(r => Magnitude(r.Forecast.Margin) == band).ToArray();
                    margins.Add(new("all", band, group, Metrics(bandRows, "r05")));
                    foreach (var side in Sides(band))
                        margins.Add(new(side, band, group,
                            Metrics(bandRows.Where(r => Side(r.Forecast.Margin) == side).ToArray(), "r05")));
                }
                continue;
            }
            foreach (var method in Methods)
                groups.Add(new(group, method, Metrics(subset, method)));
            foreach (var (baseline, candidate) in new[]
                { ("raw", "deviation"), ("deviation", "quarters"), ("raw", "quarters"), ("r05", "quarters") })
            {
                var common = subset.Where(r => r.Actual.HasValue && Estimate(r.Forecast, baseline).HasValue
                    && Estimate(r.Forecast, candidate).HasValue).ToArray();
                var a = Metrics(common, baseline);
                var b = Metrics(common, candidate);
                comparisons.Add(new(group, baseline, candidate, a, b, a.MaeSeconds - b.MaeSeconds));
            }
            foreach (var band in DeviationBands)
            {
                var cell = subset.Where(r => Band(r.Forecast.DeltaSeconds) == band).ToArray();
                var observed = cell.Select(r => r.Actual).OfType<int>().Select(v => (double)v).Order().ToArray();
                deviations.Add(new(group, band, cell.Length, observed.Length,
                    cell.Average(r => (double?)r.Forecast.H1Seconds), cell.Average(r => r.Forecast.ExpectedH1Seconds),
                    cell.Average(r => r.Forecast.DeltaSeconds), cell.Average(r => (double?)r.Forecast.Q1Seconds),
                    cell.Average(r => (double?)r.Forecast.Q2Seconds), cell.Average(r => (double?)r.Actual),
                    Quantile(observed, .25), Quantile(observed, .5), Quantile(observed, .75)));
                if (group == "all" || band == "insufficient") continue;
                var example = cell.Where(r => r.Forecast.R05Seconds.HasValue && r.Forecast.QuartersSeconds.HasValue
                    && r.Actual.HasValue).OrderBy(r => r.Forecast.GameDate).ThenBy(r => r.Forecast.GameId)
                    .ThenBy(r => r.Forecast.PlayerId).FirstOrDefault();
                if (example != null)
                {
                    var f = example.Forecast;
                    examples.Add(new(f.GameId, f.GameDate, f.PlayerId, f.PlayerName, group, band,
                        f.H1Seconds, f.ExpectedH1Seconds, f.SdH1Seconds, f.DeltaSeconds, f.ZScore,
                        f.Q1Seconds, f.Q2Seconds, f.R05Seconds, f.RawSeconds, f.DeviationSeconds,
                        f.QuartersSeconds, example.Actual!.Value, f.HistoryGames));
                }
            }
        }
        return new(rows.Length, rows.Select(r => r.Forecast.GameId).Distinct().Count(),
            rows.Count(r => r.Actual.HasValue && r.Forecast.R05Seconds.HasValue), groups.ToArray(),
            comparisons.ToArray(), deviations.ToArray(), margins.ToArray(), examples.ToArray());
    }

    private static double? Estimate(R06Forecast row, string method) => method switch
    {
        "r05" => row.R05Seconds, "raw" => row.RawSeconds, "deviation" => row.DeviationSeconds,
        "quarters" => row.QuartersSeconds, _ => throw new ArgumentOutOfRangeException(nameof(method))
    };

    private static R06Metrics Metrics(IReadOnlyList<Audit> rows, string method)
    {
        var errors = new List<double>();
        var games = new HashSet<long>();
        var predicted = 0d;
        var actual = 0d;
        var under = 0;
        var over = 0;
        foreach (var row in rows)
        {
            if (row.Actual is not int y || Estimate(row.Forecast, method) is not double value) continue;
            var error = value - y;
            // Treat only floating-point roundoff as equal. UI minute:second formatting is not used for scoring.
            if (error < -1e-8) under++;
            if (error > 1e-8) over++;
            predicted += value;
            actual += y;
            games.Add(row.Forecast.GameId);
            errors.Add(error);
        }
        var n = errors.Count;
        if (n == 0) return new(rows.Count, 0, 0, null, null, null, null, null, 0, 0, 0);
        errors.Sort();
        return new(rows.Count, n, games.Count, predicted / n, actual / n, errors.Average(), Quantile(errors, .5),
            errors.Average(Math.Abs), under, over, n - under - over);
    }

    private static double? Quantile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var k = (sorted.Count - 1) * p;
        var low = (int)Math.Floor(k);
        return sorted[low] + (sorted[(int)Math.Ceiling(k)] - sorted[low]) * (k - low);
    }

    private static string Band(double? delta) => delta switch
        { null => "insufficient", < -120 => "below", > 120 => "above", _ => "usual" };

    private static string Magnitude(int? margin) => (margin.HasValue ? Math.Abs(margin.Value) : (int?)null) switch
        { null => "unknown", 0 => "0", <= 5 => "1-5", <= 10 => "6-10", <= 15 => "11-15", <= 20 => "16-20", _ => "21+" };

    private static string Side(int? margin) => margin switch
        { null => "unknown", 0 => "tied", > 0 => "leading", _ => "trailing" };

    private static string[] Sides(string band) => band switch
        { "0" => ["tied"], "unknown" => ["unknown"], _ => ["leading", "trailing"] };
}
