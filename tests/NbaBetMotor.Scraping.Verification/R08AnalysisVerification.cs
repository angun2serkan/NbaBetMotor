using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public static class R08AnalysisVerification
{
    public static void Run()
    {
        var checks = 0;
        void Check(bool test,string why)
        {
            if (!test) throw new InvalidOperationException(why);
            checks++;
        }
        var inputs = new List<R08Input>();
        var first = new DateOnly(2023,1,1);
        for (var day=0;day<9;day++)
            for (var p=1;p<=40;p++)
            {
                int time = p==40 ? 0 : 630+day*10+p*4;
                int?[] obs = [p%9,p%4+1,p%4+4,p%2,2,p%2,2,p%4,(p+day)%6,p%5,day%3,p%2,day%2];
                if (p==40) Array.Fill(obs,0);
                var cards = new[]{0,5,10,20}.Select(size => new R08CardWindow(size,4,600,4,
                    Enumerable.Repeat((int?)4,13).ToArray(),
                    Enumerable.Range(0,13).Select(i=>(double?)(i%4+.25+size*.01)).ToArray())).ToArray();
                var row = new R07Input(day+100,first.AddDays(day),2023,day>0,5,p,p%2==0 && p!=40,
                    p%4==0 ? "first" : "second",time,time/2,time-time/2,day-4,500,
                    Math.Clamp(time+10*((p+day)%6)-day,0,1440),"Oyuncu "+p,0,1,1,"present");
                inputs.Add(new(row,obs,cards));
            }
        var f = R08Engine.ForecastSeason(inputs);
        var test = inputs.Single(i=>i.Source.GameId==104 && i.Source.PlayerId==5);
        R08Forecast Probe(Func<R08Input,R08Input> change) =>
            R08Engine.ForecastSeason(inputs.Select(change)).Single(v=>v.GameId==104 && v.PlayerId==5);
        var a = Probe(x=>x);
        Check(f.Length==320 && f[0].TrainedRows==40 && a.TrainedRows==160,"Warmup/daily cutoff.");
        var w = a.Windows.First();
        Check(w.Source=="card" && w.PerMinute[8]==.025 && Math.Abs(w.Expected[8]!.Value-a.H1Seconds!.Value*.025/60)<1e-12,
            "Expectations must match current H1 opportunity × dated card rate.");
        Check(a.Windows.Select(x=>x.Size).SequenceEqual(new[]{0,5,10,20}) &&
            a.Windows.Select(x=>x.Expected[8]).Distinct().Count()==4,"Window-specific exposure.");
        var changedDay = Probe(x=>x.Source.GameId==104 ? x with {Source=x.Source with {H2Seconds=20}} : x);
        Check(a.CombinedSeconds==changedDay.CombinedSeconds && a.RawSeconds==changedDay.RawSeconds,
            "Same-day labels leaked into scoring.");
        var lead = Probe(x=>x==test ? x with {Source=x.Source with {Margin=35}}:x);
        Check(a.CombinedSeconds==lead.CombinedSeconds && a.BaseSeconds==lead.BaseSeconds,
            "Margin is reserved for analysis.");
        var stats = (int?[])test.Observed.Clone();
        stats[8]+=4;
        var rebound = Probe(x=>x==test ? x with {Observed=stats}:x);
        Check(a.BaseSeconds==rebound.BaseSeconds && a.DefenseSeconds==rebound.DefenseSeconds &&
            a.ReboundsSeconds!=rebound.ReboundsSeconds,"Rebound change must affect rebound features only.");
        var tr = Probe(x=>x==test ? x with {Source=x.Source with {TeamSeasonId=8}}:x);
        Check(tr.CombinedSeconds==null && tr.BaseSeconds.HasValue && tr.Windows.All(x=>x.Source=="stint" && x.Support[8]==0),
            "Transfer matches from prior team must be cleared.");
        var partial = Probe(x=>x==test ? x with {CardWindows=x.CardWindows.Select(c=>c with {
            ValidSeconds=3, SecondsPerGame=9000}).ToArray()} : x);
        var prev = inputs.Where(i=>i.Source.PlayerId==5 && i.Source.GameId<104).ToArray();
        var rate = 60d*prev.Sum(i=>i.Observed[8]!.Value)/prev.Sum(i=>i.Source.H1Seconds!.Value);
        Check(partial.Windows.All(x=>x.Source=="reconstructed" && x.PerMinute[8]==rate),"Validity mismatch requires paired sums.");
        var empty = Probe(x=>x==test ? x with {CardWindows=x.CardWindows.Select(c=>c with {
            GamesPlayed=1,ValidSeconds=1,ValidGames=Enumerable.Repeat((int?)1,13).ToArray(),SecondsPerGame=100}).ToArray()}:x);
        Check(empty.RawSeconds.HasValue && empty.CombinedSeconds==null && empty.Windows.All(x=>x.Expected[8]==null),
            "Insufficient exposure must not silently become 0.");
        var zero = R08Engine.ForecastSeason(inputs.Select(x=>x.Source.PlayerId==40 ?
            x with {CardWindows=[]}:x)).Last(x=>x.PlayerId==40);
        Check(zero.Group=="bench_zero" && zero.Windows.All(w=>w.Expected.All(n=>n==0) && w.PerMinute.All(n=>n==null)) &&
            zero.CombinedSeconds.HasValue,"Zero exposure remains a scored candidate.");
        var missing = (int?[])test.Observed.Clone(); missing[8]=null;
        var noStat = Probe(x=>x==test ? x with {Observed=missing}:x);
        Check(noStat.RawSeconds==null && noStat.CombinedSeconds==null && noStat.BaseSeconds.HasValue,
            "Missing observed statistic must remain missing.");
        var win = R08Engine.ForecastSeason(inputs,"last5").Single(x=>x.GameId==104 && x.PlayerId==5);
        Check(win.Windows.Length==4 && win.CombinedSeconds.HasValue && win.CombinedSeconds!=a.CombinedSeconds,
            "Single-window predictor and four-window audit.");
        var ys = inputs.ToDictionary(i=>(i.Source.GameId,i.Source.PlayerId),i=>i.Source.H2Seconds);
        var results = R08Engine.Summarize(f.Select(v=>v==f[0] ? v with {CombinedSeconds=null}:v).ToArray(),ys);
        Check(results.Comparisons.First(v=>v.Group=="all" && v.Reference=="base" && v.Candidate=="raw")
            is {ReferenceMetrics.Scored:319,ReferenceMetrics.Eligible:320},"Four ablations share their evaluation cohort.");
        Check(results.Margins.Single(c=>c.Side=="tied" && c.Band=="0" && c.Group=="all").Comparison
            is {ReferenceMetrics.Games:1,ReferenceMetrics.Scored:40},"Margin bins must use halftime scores and distinct games.");
        Check(results.Signals.Any(s=>s.Metric=="drb" && s.Window==0 && s.Group=="all" && s.Band=="above") &&
            results.Conditional.Length==13,"Publish descriptive and matched H2 outcomes.");
        Console.WriteLine($"R08 H1 performance verification: {checks} checks passed.");
    }
}
