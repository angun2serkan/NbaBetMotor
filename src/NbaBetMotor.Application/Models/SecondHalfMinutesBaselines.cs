namespace NbaBetMotor.Application.Models;

public sealed record SecondHalfMinutesBaselinesResult(long GameId, DateOnly GameDate, long DatasetId,
    string ManifestHash, string InputHash, SecondHalfMinutesBaselineSettings Settings,
    IReadOnlyList<SecondHalfMinutesBaseline> Baselines, SecondHalfMinutesActuals Actuals);

public sealed record SecondHalfMinutesBaselineSettings(string Version, int HistoryWindow, int MinimumHistoryGames,
    int BenchPriorSeconds, decimal B2FirstHalfWeight, string B2WeightStatus);

public sealed record SecondHalfMinutesBaseline(string Id, string Status, IReadOnlyList<SecondHalfMinutesBaselineTeam> Teams,
    SecondHalfMinutesReplayScore Score);

public sealed record SecondHalfMinutesBaselineTeam(long TeamSeasonId, string Name, string Side, string Status,
    string? ReasonCode, int? TotalSeconds, IReadOnlyList<SecondHalfMinutesBaselinePlayer> Players);

public sealed record SecondHalfMinutesBaselinePlayer(long PlayerId, string Name, bool IsCandidate, decimal? RawSeconds,
    int? PredictedSeconds, string Source, int HistoricalGames);

public sealed record SecondHalfMinutesBaselinePrediction(SecondHalfMinutesReplayPrediction Capture,
    SecondHalfMinutesBaselineSettings Settings, IReadOnlyList<SecondHalfMinutesBaselineAllocation> Baselines);

public sealed record SecondHalfMinutesBaselineAllocation(string Id, string Status, IReadOnlyList<SecondHalfMinutesBaselineTeam> Teams);

public sealed record SecondHalfMinutesBaselineEvaluation(SecondHalfMinutesActuals Actuals, IReadOnlyList<SecondHalfMinutesBaselineScore> Scores);

public sealed record SecondHalfMinutesBaselineScore(string Id, SecondHalfMinutesReplayScore Score);

public interface ISecondHalfMinutesBaselines
{
    const decimal DefaultB2FirstHalfWeight = .5m;

    Task<SecondHalfMinutesBaselinesResult> RunAsync(long gameId, long datasetId, string expectedManifestHash,
        decimal b2FirstHalfWeight, CancellationToken cancellationToken);

    Task<SecondHalfMinutesBaselinePrediction> PredictAsync(long gameId, long datasetId, string expectedManifestHash,
        decimal b2FirstHalfWeight, CancellationToken cancellationToken);

    Task<SecondHalfMinutesBaselineEvaluation> EvaluateAsync(SecondHalfMinutesBaselinePrediction prediction,
        CancellationToken cancellationToken);
}
