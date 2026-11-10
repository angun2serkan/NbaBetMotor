namespace NbaBetMotor.Application.Models;

public sealed record SecondHalfMinutesReplayResult(SecondHalfMinutesReplayPrediction Prediction,
    SecondHalfMinutesActuals Actuals, SecondHalfMinutesReplayScore Score);

/// <summary>The three replay boundaries. Observation times do not stand in for actual game events.</summary>
public sealed record SecondHalfMinutesReplayBoundaries(DateOnly HistoryCutoffDateExclusive,
    DateTimeOffset? ScheduledStartAtUtc, DateTimeOffset? ActualStartAtUtc, string PregameCutoff,
    short HalftimeCutoffPeriod, DateTimeOffset? Q2EndedAtUtc, DateTimeOffset? NativeHalftimeObservedAtUtc);

/// <summary>Exportable snapshot captured before the replay reads the outcome.</summary>
public sealed record SecondHalfMinutesReplayPrediction(string Mode, string InputVersion, string InputHash,
    string PredictorVersion, SecondHalfMinutesReplayBoundaries Boundaries, SecondHalfMinutesHalftimeInput Input,
    IReadOnlyList<SecondHalfMinutesReplayPlayerPrediction> Players);

public sealed record SecondHalfMinutesReplayPlayerPrediction(long TeamSeasonId, long PlayerId, int? PredictedSeconds);

public sealed record SecondHalfMinutesReplayScore(string Status, int ScoredPlayerCount, decimal? MeanAbsoluteErrorSeconds,
    IReadOnlyList<SecondHalfMinutesReplayPlayerScore> Players);

public sealed record SecondHalfMinutesReplayPlayerScore(long TeamSeasonId, long PlayerId, int? PredictedSeconds,
    int? ActualSeconds, int? AbsoluteErrorSeconds);

public interface ISecondHalfMinutesReplay
{
    Task<SecondHalfMinutesReplayPrediction> CaptureAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken);

    Task<SecondHalfMinutesReplayResult> RunAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken);
}
