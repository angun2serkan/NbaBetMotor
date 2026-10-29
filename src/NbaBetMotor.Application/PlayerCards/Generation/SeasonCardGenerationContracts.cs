using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Application.PlayerCards.Generation;

/// <summary>Always consumes an already sealed annual snapshot; publication is an explicit action.</summary>
public sealed record SeasonCardGenerationRequest(long SnapshotId, string IdempotencyKey,
    long? ParentRunId = null, bool Publish = false, long? ExpectedHeadPublicationId = null,
    long? OwningAnnualJobId = null);

public sealed record SeasonCardQualitySummary(int ReadyPlayers, int NoHistoryPlayers, int NoPlayedGamesPlayers,
    int PlayersWithIssues, IReadOnlyDictionary<string, int> IssueCounts, int NoUsableHistoryPlayers = 0,
    int PlayersWithExcludedGames = 0, int ExcludedSeasonGameCount = 0);

public sealed record SeasonCardGenerationResult(CardRunInfo Run, int SeasonEndYear, int CalculatedPlayers,
    int ReusedPlayers, SeasonCardQualitySummary Quality, string PublicationStatus,
    long? PublicationId, string? PublicationErrorCode);

public interface ISeasonCardGenerationService
{
    Task<SeasonCardGenerationResult> GenerateAsync(SeasonCardGenerationRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>One manually triggered annual producer per season; disposal releases its session lock.</summary>
public interface ISeasonCardGenerationLease
{
    Task<IAsyncDisposable?> TryAcquireAsync(int seasonEndYear, CancellationToken cancellationToken = default);
}

public sealed class CardPublicationConflictException(string message) : InvalidOperationException(message);
