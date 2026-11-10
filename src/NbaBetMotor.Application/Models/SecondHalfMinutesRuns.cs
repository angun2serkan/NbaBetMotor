namespace NbaBetMotor.Application.Models;

public sealed record CreateSecondHalfMinutesRunRequest(string IdempotencyKey, int SeasonEndYear, long DatasetId,
    string ExpectedManifestHash, DateOnly FromDate, DateOnly ToDate, long? GameId = null,
    decimal B2FirstHalfWeight = ISecondHalfMinutesBaselines.DefaultB2FirstHalfWeight,
    string Mode = "historical_reconstruction");

public sealed record SecondHalfMinutesRunDefinition(int SeasonEndYear, long DatasetId, string ManifestHash,
    long SourceId, string SourceHash, long ReferencePublicationId, string ReferenceManifestHash, string CardProfileVersion,
    string Mode, string InputVersion, string LabelVersion, string ScoringVersion,
    SecondHalfMinutesBaselineSettings BaselineSettings, IReadOnlyList<string> BaselineIds, long? SelectedGameId);

public sealed record SecondHalfMinutesRunSummary(Guid RunId, string Status, SecondHalfMinutesRunDefinition Definition,
    DateOnly FromDate, DateOnly ToDate, int TotalGames, int ProcessedGames, int SkippedGames, string? ErrorCode,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? CompletedAt);

public sealed record SecondHalfMinutesRunPage(int Page, int PageSize, int Total, IReadOnlyList<SecondHalfMinutesRunSummary> Items);

public sealed record SecondHalfMinutesRunGameSummary(long GameId, DateOnly GameDate, string Status, string? ErrorCode,
    int? LatestScoreRevision, string? LabelStatus, DateTimeOffset UpdatedAt);

public sealed record SecondHalfMinutesRunGamePage(Guid RunId, int Page, int PageSize, int Total,
    IReadOnlyList<SecondHalfMinutesRunGameSummary> Items);

public sealed record SecondHalfMinutesRunGameDetail(Guid RunId, SecondHalfMinutesRunGameSummary Game,
    SecondHalfMinutesBaselinePrediction? Prediction, SecondHalfMinutesRunScore? Score);

public sealed record SecondHalfMinutesRunScore(int Revision, string TruthHash, DateTimeOffset CreatedAt,
    SecondHalfMinutesBaselineEvaluation Evaluation);

public interface ISecondHalfMinutesRuns
{
    Task<SecondHalfMinutesRunSummary> CreateAsync(CreateSecondHalfMinutesRunRequest request, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunPage> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunSummary> ReadAsync(Guid runId, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunGamePage> ListGamesAsync(Guid runId, int page, int pageSize, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunGameDetail> ReadGameAsync(Guid runId, long gameId, int? scoreRevision, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunSummary> CancelAsync(Guid runId, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunSummary> RetryAsync(Guid runId, CancellationToken cancellationToken);
    Task<SecondHalfMinutesRunGameDetail> RescoreAsync(Guid runId, long gameId, CancellationToken cancellationToken);
}

public interface ISecondHalfMinutesRunProcessor
{
    Task<bool> ProcessNextAsync(CancellationToken cancellationToken);
}
