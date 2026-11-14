using NbaBetMotor.Infrastructure.H2FoulAnalysis;

public static class R07AnalysisVerification
{
    public static void Run()
    {
        var checks = 0;
        void Check(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
            checks++;
        }
        var day1 = new DateOnly(2023, 1, 1);
        var data = new List<R07Input>();
        for (int day = 0; day < 8; day++)
            for (int player = 0; player < 20; player++)
            {
                var h1 = player == 19 ? 0 : 480 + player * 9;
                var pf = h1 == 0 ? 0 : (player + day) % 5;
                var q1 = day % 2 == 0 ? pf : 0;
                data.Add(new(day + 1, day1.AddDays(day), 2023, day >= 1, 1, player, player < 5,
                    player < 8 ? "first" : "other", h1, h1 / 2, h1 - h1 / 2, player - 9, 500,
                    h1 + 90 - 60 * pf + 15 * q1, null, q1, pf - q1, pf, "present"));
            }
        var rows = R07Engine.ForecastSeason(data.AsEnumerable().Reverse());
        var today = data.Single(r => r.GameId == 5 && r.PlayerId == 8);
        var marker = rows.Single(f => f.GameId == 5 && f.PlayerId == 8);
        R07Forecast Probe(R07Input current) =>
            R07Engine.ForecastSeason(data.Select(r => r == today ? current : r)).Single(f => f.GameId == 5 && f.PlayerId == 8);
        Check(rows.Count(r => r.GameId == 1) == 0 && rows.Where(r => r.GameId == 2).All(r => r.TrainedRows == 20 && r.RawSeconds == null),
            "Warmup should train without scoring; 30 prior rows required.");
        Check(marker.TrainedRows == 80 && marker.RawSeconds.HasValue && marker.QuartersSeconds.HasValue,
            "All fits must see the complete prior days only.");
        var changed = R07Engine.ForecastSeason(data.Select(r => r.GameId == 5 ? r with { H2Seconds = 1300 } : r));
        Check(rows.Where(r => r.GameId <= 5).SequenceEqual(changed.Where(r => r.GameId <= 5)),
            "Current-day labels must not influence current or earlier predictions.");
        Check(!rows.Where(r => r.GameId == 6).SequenceEqual(changed.Where(r => r.GameId == 6)),
            "Completed days must influence later predictions.");
        var lead = Probe(today with { Margin = 120 });
        Check(marker == lead with { Margin = marker.Margin }, "Margin must not enter the feature vector.");
        var newPf = Probe(today with { Q1Pf = 2, Q2Pf = 2, H1Pf = 4 });
        Check(newPf.RawSeconds == marker.RawSeconds && newPf.LinearSeconds != marker.LinearSeconds &&
            newPf.CategorySeconds != marker.CategorySeconds, "Only foul probes may use personal fouls.");
        var swapped = Probe(today with { Q1Pf = today.Q2Pf, Q2Pf = today.Q1Pf });
        Check(swapped.RawSeconds == marker.RawSeconds && swapped.LinearSeconds == marker.LinearSeconds &&
            swapped.CategorySeconds == marker.CategorySeconds && swapped.QuartersSeconds != marker.QuartersSeconds,
            "Quarter split should only affect the quarter probe.");
        var missing = Probe(today with { Q1Pf = null });
        Check(missing.QuartersSeconds == null && missing.LinearSeconds == marker.LinearSeconds &&
            missing.CategorySeconds == marker.CategorySeconds, "Missing Q1 should reduce split coverage only when H1 total is present.");
        var unknown = Probe(today with { H1Pf = null, Q1Pf = null });
        Check(unknown.RawSeconds == marker.RawSeconds && unknown.LinearSeconds == null && unknown.CategorySeconds == null,
            "Unknown total must not be replaced by an observed zero.");
        Check(rows.Any(r => r.Group == "bench_zero" && r.CategorySeconds.HasValue && r.H1Pf == 0),
            "H1 zero candidates should be retained.");
        var partial = R07Engine.ForecastSeason(data.Select(r => r.GameId == 1 && r.PlayerId == 1 ? r with { Q1Pf = null } : r));
        Check(partial.First(r => r.GameId == 5).TrainedRows == 79, "Every fit must train on the same prior complete cases.");

        var observations = Enumerable.Range(0, 8).Select(i => marker with
        {
            GameId = i + 1, PlayerId = i % 2, SeasonEndYear = 2023, TeamSeasonId = 1, Group = "starter", Role = "first",
            Context = "present", H1Seconds = 720, H1Pf = i < 4 ? 1 : 3, Margin = i < 4 ? 5 : -5,
            CategorySeconds = 100, RawSeconds = 200, R05Seconds = i == 7 ? null : 50
        }).ToArray();
        var actuals = observations.ToDictionary(r => (r.GameId, r.PlayerId), r => (int?)(r.H1Pf == 1 ? 500 : 620));
        var audit = R07Engine.Summarize(observations, actuals);
        var matched = audit.Matched.Single(c => c.Group == "all");
        Check(matched is { Strata: 1, Games: 8, ThreeCount: 4, OneCount: 4, DifferenceSeconds: 120,
            Low95Seconds: 120, High95Seconds: 120 }, "Matched means and CI must compare PF3 minus PF1.");
        Check(audit.PlayerMatched.Single(c => c.Group == "all") is { Strata: 2, DifferenceSeconds: 120 },
            "Within-player sensitivity should match only the same player and team.");
        Check(audit.Margins.Single(c => c.Group == "all" && c.Side == "all" && c.Band == "1-5").Comparison
            is { ReferenceMetrics.Games: 8, CandidateMetrics.Under: 8, GainSeconds: -100 }, "Paired direction and gain sign changed.");
        Check(audit.Margins.Single(c => c.Group == "all" && c.Side == "trailing" && c.Band == "1-5").R05Comparison
            is { ReferenceMetrics.Scored: 3, ReferenceMetrics.Eligible: 4, GainSeconds: 50 }, "Missing R05 affects only paired cohort.");
        var reassigned = observations.Select(r => r.H1Pf == 3 ? r with { H1Seconds = 721 } : r).ToArray();
        Check(R07Engine.Summarize(reassigned, actuals).Matched.First().Strata == 0,
            "Adjacent H1 bins cannot be pooled for the matched contrast.");
        var insufficient = observations.Select(r => r.H1Pf == 3 ? r with { GameId = 20, PlayerId = r.GameId } : r).ToArray();
        var y = insufficient.ToDictionary(r => (r.GameId, r.PlayerId), r => (int?)400);
        Check(R07Engine.Summarize(insufficient, y).Matched.First().DifferenceSeconds == null,
            "Two players in the same game are not independent game support.");
        var cluster = new[] {marker with { GameId = 1, PlayerId = 1, RawSeconds = 100, CategorySeconds = 200 },
            marker with { GameId = 1, PlayerId = 2, RawSeconds = 100, CategorySeconds = 200 },
            marker with { GameId = 2, PlayerId = 3, RawSeconds = 200, CategorySeconds = 100 }};
        var a = cluster.ToDictionary(r => (r.GameId, r.PlayerId), r => (int?)200);
        var interval = R07Engine.Summarize(cluster, a).Comparisons.First(r => r.Reference == "raw" && r.Candidate == "category");
        // Two game influence sums ±133.333; SE = (2 * 133.333) / 3.
        var right = 100d / 3 + 1.959963984540054 * 800d / 9;
        Check(interval.ReferenceMetrics.Games == 2 && Math.Abs(interval.High95Seconds!.Value - right) < 1e-8,
            "Gain CI must cluster both teammates into a single game.");
        Console.WriteLine($"R07 foul chronology, controlled comparisons and clustered uncertainty: {checks} checks passed.");
    }
}
