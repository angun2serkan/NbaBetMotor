using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Application.PlayerCards.Generation;

/// <summary>Consumes one frozen day and one exact previous-season publication; it never selects latest implicitly.</summary>
public sealed record DailyStateGenerationRequest(long SnapshotId, string IdempotencyKey,
    long ReferencePublicationId, long? ParentRunId = null, bool Publish = true,
    long? ExpectedHeadPublicationId = null, long? OwningDailyJobId = null);

public sealed record DailyStateQualitySummary(int ReadyPlayers, int EmptyCurrentSeasonPlayers,
    int NoPlayedGamesPlayers, int MissingAnnualReferencePlayers, int PlayersWithIssues,
    IReadOnlyDictionary<string, int> IssueCounts, int NoUsableHistoryPlayers = 0,
    int PlayersWithExcludedGames = 0, int ExcludedSeasonGameCount = 0);

public sealed record DailyStateGenerationResult(CardRunInfo Run, int SeasonEndYear,
    DateOnly AsOfDateExclusive, int CalculatedPlayers, int ReusedPlayers,
    DailyStateQualitySummary Quality, string PublicationStatus, long? PublicationId,
    string? PublicationErrorCode, string? CalculationErrorMessage = null);

public interface IDailyStateGenerationService
{
    Task<DailyStateGenerationResult> GenerateAsync(DailyStateGenerationRequest request,
        CancellationToken cancellationToken = default);
}
