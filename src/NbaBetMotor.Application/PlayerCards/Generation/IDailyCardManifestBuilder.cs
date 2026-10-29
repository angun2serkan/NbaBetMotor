using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Application.PlayerCards.Generation;

public sealed record DailyCardManifestReport(CardInputReadRequest Request, int GameCount,
    int PlayerCount, int SourceCount, string EvidenceJson, int ExcludedGameCount);

/// <summary>Read-only verification of a target-season prefix. This does not write a snapshot or a daily state.</summary>
public interface IDailyCardManifestBuilder
{
    Task<DailyCardManifestReport> BuildAsync(int seasonEndYear, DateOnly asOfDateExclusive,
        long referencePublicationId, CancellationToken cancellationToken = default);
}

public sealed class DailyCardSourceNotReadyException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}
