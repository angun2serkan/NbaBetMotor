using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

public sealed record R05MethodMetric(string Method, int Scored, double? MaeSeconds, double? BiasSeconds);
public sealed record R05Comparison(string Reference, string Candidate, int Paired, int Changed, double? ReferenceMaeSeconds, double? CandidateMaeSeconds)
{
    public double? GainSeconds => ReferenceMaeSeconds - CandidateMaeSeconds;
}
public sealed record R05TransferStage(string Stage, int PlayerGames, int ValidTargets, R05MethodMetric[] Methods, R05Comparison[] Comparisons);
public sealed record R05MetricsSummary(int Games, int PlayerGames, int ValidTargets, R05MethodMetric[] Methods,
    R05Comparison[] Comparisons, R05TransferStage[] TransferStages);

public static class R05Evaluation
{
    private sealed record Observation(R05PlayerRow Forecast, int? Actual);
    private static readonly string[] Stages = ["1-5", "6-10", "11+"];
    private static readonly (string Id, Func<R05PlayerRow,double?> Predict)[] Methods =
    [
        ("recent", p => p.RecentSeconds), ("trend", p => p.TrendSeconds), ("context", p => p.ContextSeconds),
        ("personal", p => p.PersonalSeconds), ("peer", p => p.PeerSeconds), ("blended", p => p.BlendedSeconds),
        ("r04", p => p.R04Seconds)
    ];
    private static readonly (string Reference, string Candidate)[] Pairs =
        [("recent","trend"), ("trend","context"), ("recent","context"), ("r04","context"), ("personal","blended"), ("peer","blended")];

    // Called with the forecast rows reloaded from the immutable season checkpoint.
    public static R05MetricsSummary Score(int seasonEndYear, IReadOnlyList<R05PlayerRow> forecasts, IReadOnlyList<R04Game> games)
    {
        var scored = games.Where(g => g.SeasonEndYear == seasonEndYear && g.IsScored && g.ExclusionReason == null).ToArray();
        var remaining = scored.SelectMany(g => g.Players.Select(p => (g.GameId, p.PlayerId, p.TeamSeasonId, p.H2Seconds)))
            .ToDictionary(x => (x.GameId, x.PlayerId, x.TeamSeasonId), x => x.H2Seconds);
        var observations = new List<Observation>(forecasts.Count);
        foreach (var forecast in forecasts)
        {
            if (!remaining.Remove((forecast.GameId, forecast.PlayerId, forecast.TeamSeasonId), out var actual))
                throw new InvalidDataException("R05 tahmin kaydı tek bir değerlendirme hedefiyle eşleşmedi.");
            observations.Add(new(forecast, actual));
        }
        if (remaining.Count != 0) throw new InvalidDataException("R05 değerlendirmesinde eksik oyuncu-maç tahmin satırı var.");

        var total = Measure("all", observations);
        var transferStages = Stages.Select(stage => Measure(stage, observations.Where(o => o.Forecast.IsTransfer &&
            Stage(o.Forecast.TeamGameNumber) == stage).ToArray())).ToArray();
        return new(scored.Length, total.PlayerGames, total.ValidTargets, total.Methods, total.Comparisons, transferStages);
    }

    private static string Stage(int gameNumber) => gameNumber <= 5 ? "1-5" : gameNumber <= 10 ? "6-10" : "11+";

    private static R05TransferStage Measure(string stage, IReadOnlyCollection<Observation> rows)
    {
        var valid = rows.Where(o => o.Actual.HasValue).ToArray();
        var errors = Methods.ToDictionary(m => m.Id, m => valid.Select(o => m.Predict(o.Forecast) - o.Actual).ToArray());
        var methods = Methods.Select(m =>
        {
            var values = errors[m.Id].OfType<double>().ToArray();
            return new R05MethodMetric(m.Id, values.Length, values.Select(e => (double?)Math.Abs(e)).Average(),
                values.Select(e => (double?)e).Average());
        }).ToArray();
        var comparisons = Pairs.Select(pair =>
        {
            var sample = errors[pair.Reference].Zip(errors[pair.Candidate]).Where(p => p.First.HasValue && p.Second.HasValue).ToArray();
            return new R05Comparison(pair.Reference, pair.Candidate, sample.Length,
                sample.Count(p => Math.Abs(p.First!.Value - p.Second!.Value) > 0.000001),
                sample.Select(p => (double?)Math.Abs(p.First!.Value)).Average(),
                sample.Select(p => (double?)Math.Abs(p.Second!.Value)).Average());
        }).ToArray();
        return new(stage, rows.Count, valid.Length, methods, comparisons);
    }

    public static R05MetricsSummary Combine(IEnumerable<R05MetricsSummary> seasons)
    {
        var all = seasons.ToArray();
        var groups = all.Select(s => new R05TransferStage("all", s.PlayerGames, s.ValidTargets, s.Methods, s.Comparisons));
        var total = CombineGroup("all", groups.ToArray());
        return new(all.Sum(s => s.Games), total.PlayerGames, total.ValidTargets, total.Methods, total.Comparisons,
            Stages.Select(stage => CombineGroup(stage, all.Select(s => s.TransferStages.Single(t => t.Stage == stage)).ToArray())).ToArray());
    }

    private static R05TransferStage CombineGroup(string stage, R05TransferStage[] groups)
    {
        var methods = groups.SelectMany(g => g.Methods).GroupBy(m => m.Method).Select(g =>
            new R05MethodMetric(g.Key, g.Sum(m => m.Scored),
                Weighted(g.Select(m => (m.Scored, m.MaeSeconds))), Weighted(g.Select(m => (m.Scored, m.BiasSeconds))))).ToArray();
        var pairs = groups.SelectMany(g => g.Comparisons).GroupBy(p => (p.Reference, p.Candidate)).Select(g =>
            new R05Comparison(g.Key.Reference, g.Key.Candidate, g.Sum(p => p.Paired), g.Sum(p => p.Changed),
                Weighted(g.Select(p => (p.Paired,p.ReferenceMaeSeconds))), Weighted(g.Select(p => (p.Paired,p.CandidateMaeSeconds))))).ToArray();
        return new(stage, groups.Sum(g => g.PlayerGames), groups.Sum(g => g.ValidTargets), methods, pairs);
    }

    private static double? Weighted(IEnumerable<(int Count, double? Mean)> groups)
    {
        var total = 0.0;
        var n = 0;
        foreach (var (count, mean) in groups)
        {
            if (!mean.HasValue) continue;
            total += count * mean.Value;
            n += count;
        }
        return n > 0 ? total / n : null;
    }
}
