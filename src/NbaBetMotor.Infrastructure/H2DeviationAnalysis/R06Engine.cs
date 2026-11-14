using NbaBetMotor.Infrastructure.Models;

namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public static partial class R06Engine
{
    private const int RawColumns = 8;
    private const int DeviationColumns = RawColumns + 1;
    private const int QuarterColumns = DeviationColumns + 1;
    private const int MinimumTrainingRows = 30;
    private const double FeatureScaleSeconds = 720;

    private sealed record History(long Team, Queue<int?> Values);

    public static R06Forecast[] ForecastSeason(IEnumerable<R06Input> inputs, int historyWindow = 10,
        int minimumHistory = 5)
    {
        if (historyWindow is < 2 or > 82 || minimumHistory < 2 || minimumHistory > historyWindow)
            throw new ArgumentOutOfRangeException(nameof(minimumHistory));
        var rows = inputs.OrderBy(r => r.GameDate).ThenBy(r => r.GameId).ThenBy(r => r.PlayerId).ToArray();
        if (rows.Select(r => r.SeasonEndYear).Distinct().Skip(1).Any())
            throw new ArgumentException("Pass exactly one season per fit.", nameof(inputs));
        var result = new List<R06Forecast>();
        var history = new Dictionary<long, History>();
        var fit = new RidgeFit(QuarterColumns, MinimumTrainingRows);
        foreach (var day in rows.GroupBy(r => r.GameDate))
        {
            var raw = fit.Solve(RawColumns);
            var deviation = fit.Solve(DeviationColumns);
            var quarters = fit.Solve(QuarterColumns);
            var training = new List<(double[] X, int Y)>();
            foreach (var row in day)
            {
                Validate(row);
                var past = history.TryGetValue(row.PlayerId, out var stint) && stint.Team == row.TeamSeasonId
                    ? stint.Values.OfType<int>().ToArray() : [];
                double? expected = past.Length >= minimumHistory ? past.Average() : null;
                double? sd = expected is double avg
                    ? Math.Sqrt(past.Sum(t => (t - avg) * (t - avg)) / (past.Length - 1)) : null;
                var delta = row.H1Seconds - expected;
                var x = Features(row, delta);
                var complete = delta.HasValue && row.Q1Seconds.HasValue && row.Q2Seconds.HasValue;
                if (row.IsScored)
                {
                    result.Add(new(row.GameId, row.GameDate, row.SeasonEndYear, row.TeamSeasonId, row.PlayerId,
                        Group(row), row.Role, row.H1Seconds, row.Q1Seconds, row.Q2Seconds, row.Margin, past.Length,
                        expected, sd, delta, sd > 0 ? delta / sd : null, fit.Rows, row.R05Seconds,
                        row.H1Seconds.HasValue ? Predict(raw, x) : null,
                        delta.HasValue ? Predict(deviation, x) : null, complete ? Predict(quarters, x) : null,
                        row.PlayerName));
                }
                if (complete && row.H2Seconds is int actual) training.Add((x, actual));
            }

            // Neither same-day H1 history nor same-day training labels may affect a forecast.
            foreach (var (x, y) in training) fit.Add(x, y);
            foreach (var row in day)
            {
                if (!history.TryGetValue(row.PlayerId, out var stint) || stint.Team != row.TeamSeasonId)
                    history[row.PlayerId] = stint = new(row.TeamSeasonId, new());
                stint.Values.Enqueue(row.H1Seconds);
                if (stint.Values.Count > historyWindow) stint.Values.Dequeue();
            }
        }
        return result.ToArray();
    }

    private static string Group(R06Input row) => (row.IsStarter, row.H1Seconds) switch
    {
        (true, _) => "starter", (false, 0) => "bench_zero", (false, > 0) => "bench_played", _ => "unknown"
    };

    private static void Validate(R06Input row)
    {
        if (row.H1Seconds is < 0 or > 1440 || row.Q1Seconds is < 0 or > 720 || row.Q2Seconds is < 0 or > 720
            || row.H2Seconds is < 0 or > 1440 || row.R05Seconds is < 0 or > 1440
            || row.Q1Seconds.HasValue && row.Q2Seconds.HasValue && row.H1Seconds != row.Q1Seconds + row.Q2Seconds)
            throw new InvalidDataException($"R06 kaynak süreleri tutarsız. Maç {row.GameId}, oyuncu {row.PlayerId}.");
    }

    private static double[] Features(R06Input row, double? delta) =>
    [
        1, (row.H1Seconds ?? 0) / FeatureScaleSeconds, row.H1Seconds == 0 ? 1 : 0,
        row.IsStarter == true ? 1 : 0, row.IsStarter == null ? 1 : 0,
        row.Role == "first" ? 1 : 0, row.Role == "second" ? 1 : 0, row.Role == "other" ? 1 : 0,
        (delta ?? 0) / FeatureScaleSeconds, ((row.Q2Seconds - row.Q1Seconds) ?? 0) / FeatureScaleSeconds
    ];

    private static double? Predict(double[]? weights, double[] x)
    {
        if (weights == null) return null;
        var value = 0d;
        for (var i = 0; i < weights.Length; i++) value += weights[i] * x[i];
        return Math.Clamp(value, 0, 1440);
    }
}
