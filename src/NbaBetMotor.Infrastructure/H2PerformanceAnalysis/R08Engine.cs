using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using NbaBetMotor.Infrastructure.Models;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public static partial class R08Engine
{
    public static IReadOnlyList<string> MetricKeys { get; } = Array.AsReadOnly(new[]
        { "pts","fgm","fga","fg3m","fg3a","ftm","fta","orb","drb","ast","tov","stl","blk" });
    private static readonly int[] WindowSizes = [0, 5, 10, 20];
    private const int BaseSize = 15;
    private const int PerformanceSize = 12;
    private const int MinimumSeconds = 720;
    private sealed class Stint(long team, bool transferred)
    {
        public long Team { get; } = team;
        public bool Transferred { get; } = transferred;
        public List<R08Input> Played { get; } = [];
    }

    internal static int[] SelectedWindows(string selection) => selection switch
    {
        "all" => WindowSizes, "season" => [0], "last5" => [5], "last10" => [10], "last20" => [20],
        _ => throw new ArgumentOutOfRangeException(nameof(selection))
    };

    public static R08Forecast[] ForecastSeason(IEnumerable<R08Input> inputs, string cardWindow = "all")
    {
        var selected = SelectedWindows(cardWindow);
        var rows = inputs.OrderBy(r => r.Source.GameDate).ThenBy(r => r.Source.GameId).ThenBy(r => r.Source.PlayerId).ToArray();
        if (rows.Select(r => r.Source.SeasonEndYear).Distinct().Skip(1).Any())
            throw new ArgumentException("Use one season per fit.", nameof(inputs));
        var nColumns = BaseSize + PerformanceSize * (1 + selected.Length);
        var models = ModelColumns(nColumns);
        var fit = new RidgeFit(nColumns, 30);
        var history = new Dictionary<long, Stint>();
        var forecasts = new List<R08Forecast>();
        foreach (var day in rows.GroupBy(r => r.Source.GameDate))
        {
            var pastCount = fit.Rows;
            var weights = models.Select(cols => fit.Solve(cols)).ToArray();
            foreach (var row in day)
            {
                var s = row.Source;
                if (row.Observed.Length != MetricKeys.Count || row.Observed.Any(v => v < 0))
                    throw new InvalidDataException("R08 ilk yarı istatistikleri geçersiz.");
                history.TryGetValue(s.PlayerId, out var last);
                var stint = last?.Team == s.TeamSeasonId ? last : new Stint(s.TeamSeasonId, last != null);
                var windows = WindowSizes.Select(size => Expectations(row, size, stint)).ToArray();
                var x = new double[nColumns];
                WriteBase(x, s);
                var observed = row.Observed.Select(n => (double?)n).ToArray();
                var raw = EncodeStats(x, BaseSize, observed);
                var residual = true;
                for (var j = 0; j < selected.Length; j++)
                {
                    var w = windows.Single(w => w.Size == selected[j]);
                    var delta = observed.Select((v, k) => v - w.Expected[k]).ToArray();
                    residual &= EncodeStats(x, BaseSize + (j + 1) * PerformanceSize, delta);
                }
                var hasBase = s.H1Seconds.HasValue && s.H1Pf.HasValue;
                var complete = hasBase && raw && residual;
                if (s.IsScored)
                {
                    double? Predict(int k, bool available)
                    {
                        if (!available || weights[k] is not {} w) return null;
                        double value = 0;
                        for (var j = 0; j < w.Length; j++) value += w[j] * x[models[k][j]];
                        return Math.Clamp(value, 0, 1440);
                    }
                    forecasts.Add(new(s.GameId,s.GameDate,s.SeasonEndYear,s.TeamSeasonId,s.PlayerId,s.PlayerName,
                        PlayerGroup(s),s.Role,s.Context,s.Margin,s.H1Seconds,row.Observed,windows,pastCount,s.R05Seconds,
                        Predict(0,hasBase),Predict(1,hasBase && raw),Predict(2,hasBase && residual),
                        Predict(3,complete),Predict(4,complete),Predict(5,complete),Predict(6,complete),Predict(7,complete)));
                }
                // Coefficients used by this day were solved above, before observing any of its outcomes.
                if (complete && s.H2Seconds.HasValue) fit.Add(x, s.H2Seconds.Value);
            }
            foreach (var row in day)
            {
                var s = row.Source;
                if (!history.TryGetValue(s.PlayerId, out var stint) || stint.Team != s.TeamSeasonId)
                    history[s.PlayerId] = stint = new(s.TeamSeasonId, stint != null);
                if (s.H1Seconds > 0 || s.H2Seconds > 0) stint.Played.Add(row);
            }
        }
        return forecasts.ToArray();
    }

    private static R08Window Expectations(R08Input row, int size, Stint stint)
    {
        var card = row.CardWindows.SingleOrDefault(w => w.Size == size);
        var support = new int[MetricKeys.Count];
        var rates = new double?[MetricKeys.Count];
        var expected = new double?[MetricKeys.Count];
        int fromCard = 0;
        var played = stint.Played;
        for (int k = 0; k < MetricKeys.Count; k++)
        {
            double seconds, production;
            if (!stint.Transferred && card != null && card.SecondsPerGame.HasValue && card.PerGame[k].HasValue
                && card.ValidSeconds == card.GamesPlayed && card.ValidGames[k] == card.GamesPlayed)
            {
                fromCard++;
                support[k] = card.GamesPlayed;
                seconds = card.SecondsPerGame.Value * support[k];
                production = card.PerGame[k]!.Value * support[k];
            }
            else
            {
                seconds = 0;
                production = 0;
                var start = size == 0 ? 0 : Math.Max(0, played.Count - size);
                for (var j = start; j < played.Count; j++)
                {
                    if (played[j].Source.H1Seconds is not int time || played[j].Observed[k] is not int stat) continue;
                    support[k]++;
                    seconds += time;
                    production += stat;
                }
            }
            if (seconds >= MinimumSeconds) rates[k] = 60 * production / seconds;
            expected[k] = row.Source.H1Seconds == 0 ? 0 : rates[k] * row.Source.H1Seconds / 60;
        }
        string source = stint.Transferred ? "stint" : fromCard == MetricKeys.Count ? "card" : fromCard == 0 ? "reconstructed" : "mixed";
        return new(size,source,support,rates,expected);
    }

    private static string PlayerGroup(R07Input s) => (s.IsStarter,s.H1Seconds) switch
        { (true,_) => "starter", (false,0) => "bench_zero", (false,> 0) => "bench_played", _ => "unknown" };

    private static void WriteBase(double[] x, R07Input s)
    {
        double[] values = [1, (s.H1Seconds ?? 0) / 720d, s.H1Seconds == 0 ? 1 : 0, s.IsStarter == true ? 1 : 0,
            s.IsStarter == null ? 1 : 0, s.Role == "first" ? 1 : 0, s.Role == "second" ? 1 : 0, s.Role == "other" ? 1 : 0,
            s.Context == "present" ? 1 : 0, s.Context == "absent" ? 1 : 0, s.Context == "unknown" ? 1 : 0,
            s.H1Pf == 1 ? 1 : 0,s.H1Pf == 2 ? 1 : 0,s.H1Pf == 3 ? 1 : 0,s.H1Pf >= 4 ? 1 : 0];
        values.CopyTo(x,0);
    }

    // PTS is displayed, and encoded without duplicating it: 2*2PM + 3*3PM + FTM.
    // Each shot type gets both makes and attempts, so 1/1 and 7/7 have different feature vectors.
    private static bool EncodeStats(double[] x, int start, double?[] values)
    {
        double?[] counts = [values[2]-values[4],values[1]-values[3],values[4],values[3],values[6],values[5],
            values[7],values[8],values[9],values[10],values[11],values[12]];
        for (int i = 0; i < counts.Length; i++) x[start+i] = counts[i].GetValueOrDefault();
        return counts.All(v => v.HasValue);
    }

    private static int[][] ModelColumns(int n)
    {
        var all = Enumerable.Range(0,n).ToArray();
        int[] Category(params int[] features) => all.Where(i => i < BaseSize || features.Contains((i-BaseSize)%PerformanceSize)).ToArray();
        return [all[..BaseSize],all[..(BaseSize+PerformanceSize)],all.Where(i => i < BaseSize || i >= BaseSize+PerformanceSize).ToArray(),
            all,Category(0,1,2,3,4,5),Category(8,9),Category(6,7),Category(10,11)];
    }
}
