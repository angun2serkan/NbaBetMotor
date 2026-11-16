namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public static partial class R08Engine
{
    private sealed class Moments
    {
        public int Count, Games;
        public long SumH1, SumH2;
        private long? lastGame;

        public void Add(long game, int h1, int h2)
        {
            Count++;
            SumH1 += h1;
            SumH2 += h2;
            if (lastGame != game) Games++;
            lastGame = game;
        }
    }

    private readonly record struct SignalKey(string Group,int Size,int Index,string Band);
    private readonly record struct Stratum(int Season,string Group,string Role,string Context,int H1Band,int Index);

    private static (R08Signal[],R08Conditional[]) Describe(Audit[] rows, int primary)
    {
        var observed = new Dictionary<SignalKey,Moments>();
        var matched = new Dictionary<Stratum,(Moments Above,Moments Usual)>();
        foreach (var row in rows.OrderBy(r => r.Forecast.GameId))
        {
            var f = row.Forecast;
            if (row.Actual is not int y || f.H1Seconds is not int h1) continue;
            foreach (var w in f.Windows)
                for (var i=0; i<MetricKeys.Count; i++)
                {
                    if (f.Observed[i] - w.Expected[i] is not double delta) continue;
                    var band = delta >= 1 ? "above" : delta <= -1 ? "below" : "usual";
                    Add("all"); Add(f.Group);
                    void Add(string group)
                    {
                        var key = new SignalKey(group,w.Size,i,band);
                        if (!observed.TryGetValue(key,out var m)) observed.Add(key,m=new());
                        m.Add(f.GameId,h1,y);
                    }
                    if (w.Size != primary || h1 == 0 || f.Group == "unknown" || band == "below") continue;
                    var stratum = new Stratum(f.SeasonEndYear,f.Group,f.Role,f.Context,(h1-1)/120,i);
                    if (!matched.TryGetValue(stratum,out var arms))
                        matched.Add(stratum,arms=(new(),new()));
                    (band == "above" ? arms.Above : arms.Usual).Add(f.GameId,h1,y);
                }
        }
        var signals = observed.OrderBy(kv=>kv.Key.Group,StringComparer.Ordinal).ThenBy(kv=>kv.Key.Size)
            .ThenBy(kv=>kv.Key.Index).ThenBy(kv=>kv.Key.Band,StringComparer.Ordinal).Select(pair =>
            {
                var k = pair.Key;
                var m = pair.Value;
                var family = k.Index switch { <=6 => "shooting", <=8 => "rebounds", <=10 => "handling", _ => "defense" };
                return new R08Signal(k.Group,family,k.Size,MetricKeys[k.Index],k.Band,m.Count,m.Games,
                    (double)m.SumH2/m.Count,(double)m.SumH1/m.Count);
            }).ToArray();
        var comparisons = new List<R08Conditional>();
        for (var i=0;i<MetricKeys.Count;i++)
        {
            var arms = matched.Where(x => x.Key.Index == i && x.Value.Above.Games >= 2 && x.Value.Usual.Games >= 2)
                .Select(x=>x.Value).ToArray();
            var n = arms.Sum(a=>a.Above.Count);
            double? above = n==0 ? null : (double)arms.Sum(a=>a.Above.SumH2)/n;
            double? usual = n==0 ? null : arms.Sum(a=>(double)a.Above.Count*a.Usual.SumH2/a.Usual.Count)/n;
            comparisons.Add(new(MetricKeys[i],primary,arms.Length,n,arms.Sum(a=>a.Usual.Count),above,usual,above-usual));
        }
        return (signals,comparisons.ToArray());
    }
}
