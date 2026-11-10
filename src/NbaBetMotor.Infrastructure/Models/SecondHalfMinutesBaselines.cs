using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesBaselines(ISecondHalfMinutesReplay replay,
    SecondHalfMinutesBaselineHistory historyReader, ISecondHalfMinutesActualsReader actuals) : ISecondHalfMinutesBaselines
{
    private const int MinimumHistoryGames = 5;
    private const int BenchPriorSeconds = 120;
    private const string Ready = "ready";
    private const string Skipped = "skipped";
    internal const string HistoryFallback = "insufficient_history_b0";
    internal static IReadOnlyList<string> BaselineIds { get; } = Array.AsReadOnly(new[] { "B0", "B1", "B2" });

    public async Task<SecondHalfMinutesBaselinesResult> RunAsync(long gameId, long datasetId, string expectedManifestHash,
        decimal b2FirstHalfWeight, CancellationToken cancellationToken)
    {
        var prediction = await PredictAsync(gameId, datasetId, expectedManifestHash, b2FirstHalfWeight, cancellationToken);
        var evaluation = await EvaluateAsync(prediction, cancellationToken);
        var input = prediction.Capture.Input;
        var baselines = prediction.Baselines.Zip(evaluation.Scores, (baseline, score) =>
            new SecondHalfMinutesBaseline(baseline.Id, baseline.Status, baseline.Teams, score.Score)).ToArray();
        return new(input.GameId, input.GameDate, input.DatasetId, input.ManifestHash, prediction.Capture.InputHash,
            prediction.Settings, baselines, evaluation.Actuals);
    }

    public async Task<SecondHalfMinutesBaselinePrediction> PredictAsync(long gameId, long datasetId, string expectedManifestHash,
        decimal b2FirstHalfWeight, CancellationToken cancellationToken)
    {
        var settings = Settings(b2FirstHalfWeight);
        var capture = await replay.CaptureAsync(gameId, datasetId, expectedManifestHash, cancellationToken);
        var input = capture.Input;
        var history = await historyReader.ReadAsync(input, cancellationToken);
        var stats = history.Games.GroupBy(g => g.PlayerId).Select(Summarize).ToDictionary(s => s.PlayerId);
        var rolePools = stats.Values.Where(s => s.Role.HasValue && s.Games >= MinimumHistoryGames)
            .ToLookup(s => s.Role!.Value);

        var b0Teams = new List<SecondHalfMinutesBaselineTeam>();
        var b1Teams = new List<SecondHalfMinutesBaselineTeam>();
        var b2Teams = new List<SecondHalfMinutesBaselineTeam>();
        foreach (var team in input.Teams)
        {
            var franchise = history.FranchiseByTeamId[team.TeamSeasonId];
            var raw = team.Players.Where(p => p.IsCandidate).ToDictionary(p => p.PlayerId, player =>
            {
                var playerHistory = stats.GetValueOrDefault(player.PlayerId);
                var b0 = FirstHalf(player, playerHistory);
                var b1 = Historical(playerHistory, franchise, rolePools, b0);
                return (B0: b0, B1: b1, B2: Blend(player, b0, b1, b2FirstHalfWeight));
            });
            b0Teams.Add(Allocate(team, raw.ToDictionary(p => p.Key, p => p.Value.B0)));
            b1Teams.Add(Allocate(team, raw.ToDictionary(p => p.Key, p => p.Value.B1)));
            b2Teams.Add(Allocate(team, raw.ToDictionary(p => p.Key, p => p.Value.B2)));
        }

        return new(capture, settings, [Allocation("B0", b0Teams), Allocation("B1", b1Teams), Allocation("B2", b2Teams)]);
    }

    public async Task<SecondHalfMinutesBaselineEvaluation> EvaluateAsync(SecondHalfMinutesBaselinePrediction prediction,
        CancellationToken cancellationToken)
    {
        var observed = await actuals.ReadForReplayAsync(prediction.Capture.Input, cancellationToken);
        return new(observed, prediction.Baselines.Select(b => new SecondHalfMinutesBaselineScore(b.Id, Score(b, observed))).ToArray());
    }

    internal static SecondHalfMinutesBaselineSettings Settings(decimal b2FirstHalfWeight)
    {
        if (b2FirstHalfWeight is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(b2FirstHalfWeight), "B2 ilk yarı ağırlığı 0 ile 1 arasında olmalı.");
        return new("team-duration-baselines-v1", SecondHalfMinutesBaselineHistory.HistoryWindow,
            MinimumHistoryGames, BenchPriorSeconds, b2FirstHalfWeight, "exploratory_fixed");
    }

    private static HistoryStats Summarize(IGrouping<long, SecondHalfMinutesHistoryGame> games)
    {
        var recent = games.OrderByDescending(g => g.GameDate).ThenByDescending(g => g.GameId)
            .Take(SecondHalfMinutesBaselineHistory.HistoryWindow).ToArray();
        var valid = recent.Where(g => g.H2Seconds.HasValue).ToArray();
        var roles = recent.Where(g => g.Starter.HasValue).ToArray();
        bool? role = roles.Length == 0 ? null : roles.Count(g => g.Starter == true) * 2 >= roles.Length;
        var current = valid.Count(g => g.IsCurrentSeason);
        return new(games.Key, recent[0].FranchiseId, role, valid.Length, current,
            valid.Average(g => (decimal?)g.H2Seconds), valid.Any(g => g.H2Seconds > 0));
    }

    private static RawPrediction FirstHalf(SecondHalfMinutesHalftimePlayer player, HistoryStats? history)
    {
        if (player.Seconds is null) return new(null, "h1_unavailable", 0);
        if (player.Seconds == 0 && player.Starter != true && (player.Played == true || history?.HasPositiveSeconds == true))
            return new(BenchPriorSeconds, "bench_role_prior", history?.Games ?? 0);
        return new(player.Seconds.Value, "h1", 0);
    }

    private static RawPrediction Historical(HistoryStats? history, long franchise, ILookup<bool, HistoryStats> rolePools,
        RawPrediction b0)
    {
        var games = history?.Games ?? 0;
        if (history is not null && games >= MinimumHistoryGames)
        {
            var source = history.CurrentGames == games ? "history_current"
                : history.CurrentGames == 0 ? "history_prior_season" : "history_mixed";
            return new(history.MeanSeconds, source, games);
        }

        if (history?.Role is { } role)
        {
            var league = rolePools[role].Where(peer => peer.PlayerId != history.PlayerId).ToArray();
            var team = league.Where(peer => peer.LatestFranchise == franchise).ToArray();
            var peers = team.Length >= 2 ? team : league;
            if (peers.Length >= 2)
            {
                var prior = peers.Average(peer => peer.MeanSeconds!.Value);
                var mean = ((history.MeanSeconds ?? 0) * games + prior * (MinimumHistoryGames - games)) / MinimumHistoryGames;
                return new(mean, team.Length >= 2 ? "history_shrunk_team_role" : "history_shrunk_league_role", games);
            }
        }
        return new(b0.Seconds, HistoryFallback, games);
    }

    private static RawPrediction Blend(SecondHalfMinutesHalftimePlayer player, RawPrediction b0, RawPrediction b1, decimal weight)
    {
        var source = b1.Source == HistoryFallback ? HistoryFallback : player.Seconds.HasValue ? "blend"
            : weight == 1 ? "h1_unavailable" : "missing_h1_b1";
        return new(BlendSeconds(player.Seconds, b0.Seconds, b1.Seconds, b1.Source, weight), source, b1.HistoricalGames);
    }

    internal static decimal? BlendSeconds(int? firstHalf, decimal? b0, decimal? b1, string? b1Source, decimal weight)
    {
        if (b1Source == HistoryFallback) return b0;
        if (firstHalf.HasValue) return weight * firstHalf.Value + (1 - weight) * b1;
        return weight == 1 ? null : b1;
    }

    private static SecondHalfMinutesBaselineTeam Allocate(SecondHalfMinutesHalftimeTeam team,
        IReadOnlyDictionary<long, RawPrediction> raw)
    {
        var reason = raw.Count < SecondHalfMinutesAllocation.MinimumPlayers ? "insufficient_candidates"
            : raw.Values.Any(p => p.Seconds is null) ? "missing_player_input" : null;
        var seconds = reason is null
            ? SecondHalfMinutesAllocation.Allocate(raw.ToDictionary(p => p.Key, p => p.Value.Seconds!.Value)) : null;
        var players = team.Players.Select(p =>
        {
            if (!p.IsCandidate) return new SecondHalfMinutesBaselinePlayer(p.PlayerId, p.Name, false, 0, 0, "unavailable", 0);
            var estimate = raw[p.PlayerId];
            return new SecondHalfMinutesBaselinePlayer(p.PlayerId, p.Name, true, estimate.Seconds,
                seconds?[p.PlayerId], estimate.Source, estimate.HistoricalGames);
        }).ToArray();
        return new(team.TeamSeasonId, team.Name, team.Side, seconds is null ? Skipped : Ready,
            seconds is null ? reason ?? "insufficient_candidate_capacity" : null, seconds?.Values.Sum(), players);
    }

    private static SecondHalfMinutesBaselineAllocation Allocation(string id, List<SecondHalfMinutesBaselineTeam> teams)
    {
        var ready = teams.Count(t => t.Status == Ready);
        return new(id, ready == teams.Count ? Ready : ready == 0 ? Skipped : "partial", teams.AsReadOnly());
    }

    private static SecondHalfMinutesReplayScore Score(SecondHalfMinutesBaselineAllocation allocation,
        SecondHalfMinutesActuals observed)
    {
        var predictions = allocation.Teams.SelectMany(t => t.Players.Where(p => p.IsCandidate)
            .Select(p => new SecondHalfMinutesReplayPlayerPrediction(t.TeamSeasonId, p.PlayerId, p.PredictedSeconds))).ToArray();
        var score = SecondHalfMinutesReplay.Score(predictions, observed);
        if (allocation.Status != Ready && score.Status == "scored")
            score = score with { Status = "partial", MeanAbsoluteErrorSeconds = null };
        return score;
    }

    private sealed record RawPrediction(decimal? Seconds, string Source, int HistoricalGames);
    private sealed record HistoryStats(long PlayerId, long LatestFranchise, bool? Role, int Games, int CurrentGames,
        decimal? MeanSeconds, bool HasPositiveSeconds);
}
