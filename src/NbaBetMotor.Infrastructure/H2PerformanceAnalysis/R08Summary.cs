using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using NbaBetMotor.Infrastructure.Models;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public static partial class R08Engine
{
    private sealed record Audit(R08Forecast Forecast, int? Actual);
    private static readonly string[] Groups = ["all", "starter", "bench_played", "bench_zero", "unknown"];
    private static readonly string[] Methods = ["base","raw","deviation","combined","shooting","handling","rebounds","defense","r05"];
    private static readonly string[] Components = ["shooting","handling","rebounds","defense"];
    private static readonly string[] MarginBands = ["0","1-5","6-10","11-15","16-20","21+","unknown"];

    public static R08Summary Summarize(IReadOnlyList<R08Forecast> forecasts,
        IReadOnlyDictionary<(long GameId,long PlayerId),int?> actuals, string cardWindow = "all")
    {
        var all = forecasts.Select(f => new Audit(f,actuals[(f.GameId,f.PlayerId)])).ToArray();
        var cells = new List<R07Cell>();
        var pairs = new List<R07Pair>();
        var margins = new List<R08Margin>();
        foreach (var group in Groups)
        {
            var rows = group == "all" ? all : all.Where(r => r.Forecast.Group == group).ToArray();
            foreach (var method in Methods)
                cells.Add(new(group,method,Metrics(rows,method)));
            foreach (var method in Methods.Where(m => m != "base" && m != "r05"))
                pairs.Add(Pair(group,rows,"base",method));
            foreach (var method in new[]{"base","raw","deviation","combined"})
                pairs.Add(Pair(group,rows,"r05",method));
            foreach (var method in new[]{"raw","deviation"})
                pairs.Add(Pair(group,rows,method,"combined"));
            var byBand = rows.ToLookup(r => Magnitude(r.Forecast.Margin));
            foreach (var band in MarginBands)
            {
                var bandRows = byBand[band].ToArray();
                string[] sides = band switch { "0" => ["all","tied"], "unknown" => ["all","unknown"], _ => ["all","leading","trailing"] };
                foreach (var side in sides)
                {
                    var selected = side == "all" ? bandRows : bandRows.Where(r => Side(r.Forecast.Margin)==side).ToArray();
                    margins.Add(new(side,band,group,Pair(group,selected,"base","combined"),Pair(group,selected,"r05","combined"),
                        Components.Select(m => Pair(group,selected,"base",m)).ToArray()));
                }
            }
        }
        var (signals,conditional) = Describe(all,SelectedWindows(cardWindow)[0]);
        return new(all.Length, all.Select(r => r.Forecast.GameId).Distinct().Count(),
            all.Count(r => r.Actual.HasValue && r.Forecast.R05Seconds.HasValue),cells.ToArray(),pairs.ToArray(),
            margins.ToArray(),signals,conditional);
    }

    private static double? Estimate(R08Forecast r,string method) => method switch
    {
        "base" => r.BaseSeconds, "raw" => r.RawSeconds, "deviation" => r.DeviationSeconds,
        "combined" => r.CombinedSeconds, "shooting" => r.ShootingSeconds, "handling" => r.HandlingSeconds,
        "rebounds" => r.ReboundsSeconds, "defense" => r.DefenseSeconds, "r05" => r.R05Seconds,
        _ => throw new ArgumentOutOfRangeException(nameof(method))
    };
    private static R06Metrics Metrics(Audit[] rows, string method) =>
        H2PairedMetrics.Metrics(rows, method, r => r.Actual, (r,m) => Estimate(r.Forecast,m), r => r.Forecast.GameId);
    private static R07Pair Pair(string group, Audit[] rows, string baseline, string candidate)
    {
        var sample = baseline == "r05" ? rows : rows.Where(r => r.Forecast.CombinedSeconds.HasValue).ToArray();
        var pair = H2PairedMetrics.Pair(group, sample, baseline, candidate,
            r => r.Actual, (r,m) => Estimate(r.Forecast,m), r => r.Forecast.GameId);
        return pair with
        {
            ReferenceMetrics = pair.ReferenceMetrics with { Eligible = rows.Length },
            CandidateMetrics = pair.CandidateMetrics with { Eligible = rows.Length }
        };
    }

    private static string Magnitude(int? margin) => (margin.HasValue ? Math.Abs(margin.Value) : (int?)null) switch
        { null => "unknown", 0 => "0", <= 5 => "1-5", <= 10 => "6-10", <= 15 => "11-15", <= 20 => "16-20", _ => "21+" };
    private static string Side(int? margin) => margin switch
        { null => "unknown", 0 => "tied", > 0 => "leading", _ => "trailing" };

}
