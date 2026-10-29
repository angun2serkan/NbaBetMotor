using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Application.PlayerCards.Generation;

/// <summary>A read-only source catalogue and the explicit annual capture request derived from it.</summary>
public sealed record SeasonCardManifestReport(CardInputReadRequest Request, int GameCount, int PlayerCount,
    DateOnly PostseasonStartsOn, int SourceCount, string EvidenceJson);

/// <summary>Verifies retained source documents and canonical bindings without capturing, calculating or publishing cards.</summary>
public interface ISeasonCardManifestBuilder
{
    Task<SeasonCardManifestReport> BuildAsync(int seasonEndYear, CancellationToken cancellationToken = default);
}
