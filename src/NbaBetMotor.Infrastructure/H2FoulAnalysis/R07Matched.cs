namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public static partial class R07Engine
{
    private static R07Matched Match(string group, Audit[] rows, int width, bool samePlayer)
    {
        var strata = rows.Where(r => r.Actual.HasValue && r.Forecast.H1Seconds.HasValue &&
            r.Forecast.Group != "unknown" && r.Forecast.H1Pf is 1 or 3).GroupBy(r =>
            (r.Forecast.SeasonEndYear, r.Forecast.Group, r.Forecast.Role, r.Forecast.Context,
            Band: H1Band(r.Forecast.H1Seconds, width), Team: samePlayer ? r.Forecast.TeamSeasonId : 0,
            Player: samePlayer ? r.Forecast.PlayerId : 0));

        var threeCount = 0;
        var oneCount = 0;
        var sharedStrata = 0;
        double oneSum = 0, threeSum = 0;
        var scores = new Dictionary<long, double>();
        var threePerGame = new Dictionary<long, int>();
        foreach (var stratum in strata)
        {
            var ones = stratum.Where(r => r.Forecast.H1Pf == 1).ToArray();
            var threes = stratum.Where(r => r.Forecast.H1Pf == 3).ToArray();
            if (!HasGameSupport(ones) || !HasGameSupport(threes)) continue;
            var oneMean = ones.Average(r => (double)r.Actual!.Value);
            var weight = (double)threes.Length / ones.Length;
            oneSum += threes.Length * oneMean;
            threeSum += threes.Sum(r => (double)r.Actual!.Value);
            oneCount += ones.Length;
            threeCount += threes.Length;
            sharedStrata++;
            // PF3-weighted standardisation. The PF1 group contributes estimation
            // uncertainty around its stratum mean. PF3 defines the target case mix.
            foreach (var r in ones) Accumulate(scores, r.Forecast.GameId, -weight * (r.Actual!.Value - oneMean));
            foreach (var r in threes)
            {
                Accumulate(scores, r.Forecast.GameId, r.Actual!.Value - oneMean);
                threePerGame[r.Forecast.GameId] = threePerGame.GetValueOrDefault(r.Forecast.GameId) + 1;
            }
        }
        if (threeCount == 0) return new(group, 0, 0, 0, 0, null, null, null, null, null);
        var difference = (threeSum - oneSum) / threeCount;
        foreach (var (game, n) in threePerGame) Accumulate(scores, game, -n * difference);
        var (low, high) = Interval(difference, scores, threeCount);
        return new(group, sharedStrata, oneCount, threeCount, scores.Count, oneSum / threeCount,
            threeSum / threeCount, difference, low, high);
    }

    private static bool HasGameSupport(Audit[] rows) =>
        rows.Length > 1 && rows.Any(r => r.Forecast.GameId != rows[0].Forecast.GameId);
}
