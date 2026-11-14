using NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public static class R06AnalysisVerification
{
    public static void Run()
    {
        var checks = 0;
        void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
            checks++;
        }

        var start = new DateOnly(2023, 1, 1);
        var data = new List<R06Input>();
        for (var day = 0; day < 15; day++)
        {
            for (var player = 1; player <= 20; player++)
            {
                var h1 = player == 1 ? 0 : 180 + (player * 27 + day * 30) % 450;
                var q1 = h1 / (day % 2 + 2);
                var q2 = h1 - q1;
                var h2 = player == 1 ? 0 : (h1 / 3 + q2 + 90);
                var margin = player % 2 == 0 ? day : -day;
                data.Add(new(day + 1, start.AddDays(day), 2023, day >= 4, player % 2 + 1,
                    player, player > 10, player > 10 ? "first" : "second", h1, q1, q2, margin, 600, h2));
            }
        }
        var forecasts = R06Engine.ForecastSeason(data.AsEnumerable().Reverse(), 5, 2);
        var marker = forecasts.Single(f => f.GameId == 9 && f.PlayerId == 2);
        var prior = data.Where(i => i.PlayerId == 2 && i.GameId is >= 4 and <= 8).Select(i => i.H1Seconds!.Value);
        Check(marker.ExpectedH1Seconds == prior.Average() && marker.HistoryGames == 5 && marker.DeltaSeconds == marker.H1Seconds - prior.Average(),
            "Deviation did not use the strictly prior rolling five observations.");
        Check(marker.RawSeconds.HasValue && marker.DeviationSeconds.HasValue && marker.QuartersSeconds.HasValue && marker.TrainedRows == 120,
            "Ridge fits must use the same prior complete cases, including warm-up dates.");
        var zero = forecasts.Single(f => f.PlayerId == 1 && f.GameId == 9);
        Check(zero.Group == "bench_zero" && zero.ExpectedH1Seconds == 0 && zero.ZScore == null && zero.DeltaSeconds == 0,
            "Zero H1 is an observation; zero variance must not cause division by zero.");

        var thisDay = data.Single(i => i.GameId == 9 && i.PlayerId == 2);
        var changed = data.Select(i => i.GameId == 9 ? i with { H2Seconds = 1440 } : i)
            .Append(thisDay with { GameId = 1000, H1Seconds = 1439, Q1Seconds = 719, Q2Seconds = 720 }).ToArray();
        var changedForecasts = R06Engine.ForecastSeason(changed, 5, 2);
        Check(changedForecasts.Where(f => f.GameId <= 9).SequenceEqual(forecasts.Where(f => f.GameId <= 9)),
            "Current or same-day inputs and targets from another game changed an earlier prediction.");
        var next = changedForecasts.Single(f => f.GameId == 10 && f.PlayerId == 2);
        Check(next.ExpectedH1Seconds != forecasts.Single(f => f.GameId == 10 && f.PlayerId == 2).ExpectedH1Seconds,
            "Completed team-day entries must enter the next day's rolling history.");
        var trade = data.Select(i => i.PlayerId == 2 && i.GameId == 9 ? i with { TeamSeasonId = 999 } : i).ToArray();
        var stints = R06Engine.ForecastSeason(trade, 5, 2).Where(i => i.PlayerId == 2 && i.GameId is 9 or 10);
        Check(stints.All(f => f.HistoryGames == 0 && f.ExpectedH1Seconds == null && f.RawSeconds.HasValue && f.DeviationSeconds == null),
            "A trade and a return to the old team must both restart the player's history.");
        var missingQ = R06Engine.ForecastSeason(data.Select(r => r == thisDay ? r with { Q1Seconds = null } : r), 5, 2)
            .Single(f => f.GameId == 9 && f.PlayerId == 2);
        Check(missingQ.DeviationSeconds == marker.DeviationSeconds && missingQ.QuartersSeconds == null,
            "Missing quarter must affect only quarter prediction coverage.");
        var swapped = R06Engine.ForecastSeason(data.Select(r => r == thisDay
            ? r with { Q1Seconds = 0, Q2Seconds = r.H1Seconds } : r), 5, 2)
            .Single(f => f.GameId == 9 && f.PlayerId == 2);
        Check(swapped.RawSeconds == marker.RawSeconds && swapped.DeviationSeconds == marker.DeviationSeconds &&
            Math.Abs((swapped.QuartersSeconds - marker.QuartersSeconds)!.Value) > 1,
            "Changing Q1/Q2 with H1 held fixed must affect only the quarter probe.");
        var otherMargin = R06Engine.ForecastSeason(data.Select(i => i with { Margin = -i.Margin }), 5, 2);
        Check(otherMargin.Select(f => f with { Margin = -f.Margin }).SequenceEqual(forecasts),
            "Margin must be descriptive, never a hidden feature in the R06 probes.");

        var x = new[]
        {
            marker with { PlayerId = 1, Group = "starter", Margin = 5, R05Seconds = 300, RawSeconds = null },
            marker with { PlayerId = 2, Group = "bench_zero", Margin = -5, R05Seconds = 500 },
            marker with { PlayerId = 3, Group = "bench_played", Margin = 5, R05Seconds = 301 },
            marker with { PlayerId = 4, Group = "unknown", Margin = null, R05Seconds = 600 },
            marker with { PlayerId = 5, Group = "starter", Margin = 0, R05Seconds = null },
            marker with { PlayerId = 6, Group = "starter", Margin = 6, R05Seconds = 150 },
            marker with { PlayerId = 7, Group = "starter", Margin = -21, R05Seconds = 60 }
        };
        var actual = x.ToDictionary(f => (f.GameId, f.PlayerId), f => f.PlayerId switch
            { 1 => (int?)600, 2 => 200, 3 => 301, 4 => 200, 5 => 0, 6 => 100, _ => null });
        var report = R06Engine.Summarize(x, actual, true);
        var band = report.Margins.Single(s => s.Group == "all" && s.Side == "all" && s.Band == "1-5").Metrics;
        Check(band is { Eligible: 3, Games: 1, Scored: 3, Under: 1, Over: 1, Tied: 1, BiasSeconds: 0, MaeSeconds: 200 },
            "Absolute range must count each game once and preserve both error directions and ties.");
        Check(report.Margins.Single(s => s.Group == "all" && s.Side == "trailing" && s.Band == "1-5").Metrics.BiasSeconds == 300,
            "Regression sign for team-perspective margin.");
        Check(report.Margins.Single(s => s.Group == "all" && s.Side == "unknown").Metrics.Scored == 1 &&
            report.Margins.Single(s => s.Group == "all" && s.Side == "tied").Metrics is { Eligible: 1, Scored: 0, BiasSeconds: null },
            "Unknown margins and unavailable forecasts must stay distinct from ties.");
        Check(report.Margins.Single(s => s.Group == "all" && s.Side == "leading" && s.Band == "6-10").Metrics.Scored == 1
            && report.Margins.Single(s => s.Group == "all" && s.Side == "trailing" && s.Band == "21+").Metrics.Scored == 0,
            "Magnitude band boundaries or handling of missing targets changed.");
        var main = R06Engine.Summarize(x, actual, false);
        Check(main.Comparisons.Single(p => p.Group == "all" && p.Reference == "raw" && p.Candidate == "quarters")
            is { ReferenceMetrics.Scored: 5, CandidateMetrics.Scored: 5 }, "Paired MAE must exclude missing forecasts on either side.");
        Check(main.Groups.Single(s => s.Group == "all" && s.Method == "r05").Metrics is { Scored: 5, Eligible: 7, Games: 1 },
            "Published coverage must include all candidates and count only measured errors.");
        Console.WriteLine($"R06 chronological features, controlled comparisons and margin verification: {checks} checks passed.");
    }
}
