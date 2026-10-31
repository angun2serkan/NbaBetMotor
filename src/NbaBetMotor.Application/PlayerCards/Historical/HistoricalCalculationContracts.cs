namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalAnnualReference(long PlayerId, long AnnualCardId, string ResultHash,
    SeasonCardResult Value);

/// <summary>One frozen input bundle, loaded once. Match dates and roster identities include excluded games.</summary>
public sealed record HistoricalCalculationInput(StoredHistoricalCardSource Source, long ReferencePublicationId,
    string ReferenceManifestHash, IReadOnlyList<HistoricalAnnualReference> References,
    IReadOnlyList<CardGameInput> Observations);

public sealed record HistoricalCalculatedPlayer(long PlayerId, long? AnnualCardId, string? AnnualResultHash,
    DailyStateResult Value);

public sealed record HistoricalCalculatedDay(long SourceId, string SourceHash, long ReferencePublicationId,
    string ReferenceManifestHash, DateOnly AsOfDateExclusive, IReadOnlyList<HistoricalCalculatedPlayer> Players);

/// <summary>Reads only pinned immutable source/publication rows, never current canonical data.</summary>
public interface IHistoricalCalculationInputReader
{
    Task<HistoricalCalculationInput> LoadAsync(long sourceId, long referencePublicationId,
        CancellationToken cancellationToken = default);
}
