namespace NbaBetMotor.Application.PlayerCards.Persistence;

/// <summary>Explicit capture scope and caller-supplied catalogue/quality attestations; absent expectations remain unknown.</summary>
public sealed record CardInputReadRequest(string Kind, int SeasonEndYear, DateOnly? AsOfDateExclusive,
    IReadOnlyList<long> PlayerIds, IReadOnlyList<long>? ExpectedGameIds = null,
    bool SeasonClosureConfirmed = false, string? SourceCatalogVersion = null, bool QualityAccepted = false,
    IReadOnlyList<long>? ExpectedPlayerIds = null, string? PlayerUniverseVersion = null,
    string? AttestationEvidenceJson = null, string ReviewPolicy = "block");

/// <summary>The review-aware numerical input and the exact source metadata used to reconstruct it.</summary>
public sealed record CardCapturedObservation(CardGameInput Game, string ProvenanceJson);

/// <summary>A current review that caused its entire game to be excluded from numerical input.</summary>
public sealed record CardExcludedReview(long ReviewId, int Version, string Status,
    bool KeepsApprovedData, string SourceFingerprint);

/// <summary>Canonical game and roster identities retained even when the game contributes no observations.</summary>
public sealed record CardGameExclusion(long GameId, string Reason, IReadOnlyList<long> PlayerIds,
    IReadOnlyList<CardExcludedReview> Reviews);

/// <summary>A frozen read result. A ready read transaction is independent from source completeness and publication readiness.</summary>
public sealed record CardInputCapture(string Kind, short SeasonEndYear, DateOnly? AsOfDateExclusive,
    IReadOnlyList<long> PlayerIds, IReadOnlyList<long> GameIds, IReadOnlyList<long>? ExpectedGameIds,
    DateTimeOffset SourceCapturedAt, string SourceCoverage, string QualityStatus, bool IsSeasonClosed,
    string EvidenceJson, IReadOnlyList<CardCapturedObservation> Rows,
    IReadOnlyList<long>? ExpectedPlayerIds = null, string? PlayerUniverseVersion = null,
    string ReviewPolicy = "block", IReadOnlyList<CardGameExclusion>? ExcludedGames = null);

public interface ICardInputReader
{
    Task<CardInputCapture> ReadAsync(CardInputReadRequest request, CancellationToken cancellationToken = default);
}
