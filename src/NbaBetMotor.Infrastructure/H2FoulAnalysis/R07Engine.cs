using NbaBetMotor.Infrastructure.Models;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public static partial class R07Engine
{
    private const int BaseWidth = 11;
    private const int CategoryWidth = BaseWidth + 4;
    private const int QuarterWidth = CategoryWidth + 1;
    private const int MinTrainingRows = 30;

    public static R07Forecast[] ForecastSeason(IEnumerable<R07Input> inputs)
    {
        var rows = inputs.OrderBy(r => r.GameDate).ThenBy(r => r.GameId).ThenBy(r => r.PlayerId).ToArray();
        if (rows.Select(r => r.SeasonEndYear).Distinct().Skip(1).Any())
            throw new ArgumentException("Each fit needs a single season.", nameof(inputs));
        var categoryFit = new RidgeFit(QuarterWidth, MinTrainingRows);
        var linearFit = new RidgeFit(BaseWidth + 1, MinTrainingRows);
        var forecasts = new List<R07Forecast>();
        foreach (var day in rows.GroupBy(r => r.GameDate))
        {
            var dayStartRows = categoryFit.Rows;
            var raw = categoryFit.Solve(BaseWidth);
            var linear = linearFit.Solve(BaseWidth + 1);
            var category = categoryFit.Solve(CategoryWidth);
            var quarters = categoryFit.Solve(QuarterWidth);
            foreach (var row in day)
            {
                if (row.H1Pf < 0 || row.Q1Pf < 0 || row.Q2Pf < 0 || row.H1Seconds is < 0 or > 1440 ||
                    row.H2Seconds is < 0 or > 1440 || row.Q1Pf.HasValue && row.Q2Pf.HasValue && row.H1Pf.HasValue &&
                    row.Q1Pf + row.Q2Pf != row.H1Pf)
                    throw new InvalidDataException($"R07 süre veya faul kaydı tutarsız. Maç {row.GameId}, oyuncu {row.PlayerId}.");
                var total = row.H1Pf;
                var hasTime = row.H1Seconds.HasValue;
                var hasSplit = row.Q1Pf.HasValue && row.Q2Pf.HasValue;
                double[] x = [1, (row.H1Seconds ?? 0) / 720d, row.H1Seconds == 0 ? 1 : 0,
                    row.IsStarter == true ? 1 : 0, row.IsStarter == null ? 1 : 0, row.Role == "first" ? 1 : 0,
                    row.Role == "second" ? 1 : 0, row.Role == "other" ? 1 : 0, row.Context == "present" ? 1 : 0,
                    row.Context == "absent" ? 1 : 0, row.Context == "unknown" ? 1 : 0,
                    total == 1 ? 1 : 0, total == 2 ? 1 : 0, total == 3 ? 1 : 0, total >= 4 ? 1 : 0,
                    ((row.Q2Pf - row.Q1Pf) ?? 0) / 3d];
                var xl = x[..(BaseWidth + 1)];
                xl[BaseWidth] = (total ?? 0) / 3d;
                if (row.IsScored)
                    forecasts.Add(new(row.GameId, row.GameDate, row.SeasonEndYear, row.TeamSeasonId, row.PlayerId,
                        Group(row), row.Role, row.Context, row.H1Seconds, row.Margin, total, row.Q1Pf, row.Q2Pf,
                        // Solved weights are frozen for this entire day, including the training count.
                        dayStartRows, row.R05Seconds, hasTime ? Predict(raw, x) : null,
                        hasTime && total.HasValue ? Predict(linear, xl) : null,
                        hasTime && total.HasValue ? Predict(category, x) : null,
                        hasTime && total.HasValue && hasSplit ? Predict(quarters, x) : null));
                if (hasTime && total.HasValue && hasSplit && row.H2Seconds is int actual)
                {
                    categoryFit.Add(x, actual);
                    linearFit.Add(xl, actual);
                }
            }
        }
        return forecasts.ToArray();
    }

    private static string Group(R07Input row) => (row.IsStarter, row.H1Seconds) switch
    {
        (true, _) => "starter", (false, 0) => "bench_zero", (false, > 0) => "bench_played", _ => "unknown"
    };

    private static double? Predict(double[]? weights, double[] x)
    {
        if (weights == null) return null;
        double seconds = 0;
        for (var i = 0; i < weights.Length; i++) seconds += weights[i] * x[i];
        return Math.Clamp(seconds, 0, 1440);
    }
}
