namespace NbaBetMotor.Application.Models;

public sealed record SecondHalfMinutesReferenceRunReport(Guid? RunId, IReadOnlyList<Guid> RunIds, int SeasonEndYear,
    long DatasetId, string ManifestHash, decimal B2Weight, string CohortHash, SecondHalfMinutesReferenceWindow Window);

public sealed record SecondHalfMinutesValidationPreflight(int TotalGames, int ReconstructionReady, int ReviewExcluded,
    IReadOnlyDictionary<string, int> ReasonCounts);

public sealed record SecondHalfMinutesReferenceValidation(IReadOnlyList<Guid> RunIds, long DatasetId, string ManifestHash,
    string CohortHash, SecondHalfMinutesValidationPreflight Preflight, SecondHalfMinutesReferenceWeightSelection Selection,
    SecondHalfMinutesReferenceWindow Late);

public sealed record SecondHalfMinutesReferenceAcceptance(decimal MinimumMaeImprovementRate, decimal MinimumScoredGameRate,
    decimal MinimumCapturedSecondsRate, int MaximumCriticalGroupMaeIncreaseSeconds, int MinimumCriticalGroupPlayers,
    IReadOnlyList<string> CriticalGroups, decimal PairedConfidenceLevel, decimal IntervalTargetCoverage,
    decimal IntervalCoverageTolerance);

public sealed record SecondHalfMinutesReferenceReport(string Version, SecondHalfMinutesReferenceRunReport Opening,
    SecondHalfMinutesReferenceRunReport Pilot, SecondHalfMinutesReferenceValidation Validation, string StrongestReference,
    SecondHalfMinutesReferenceAcceptance Acceptance);

public sealed record BuildSecondHalfMinutesReferenceReport(Guid OpeningRunId, IReadOnlyList<Guid> PilotRunIds,
    IReadOnlyList<Guid> ValidationSelectionRunIds, IReadOnlyList<Guid> ValidationComparisonRunIds);

public sealed record SelectSecondHalfMinutesReferenceWeight(IReadOnlyList<Guid> RunIds);

public interface ISecondHalfMinutesReferenceReports
{
    Task<SecondHalfMinutesReferenceRunReport> ReadRunAsync(Guid runId, CancellationToken cancellationToken);
    Task<SecondHalfMinutesReferenceWeightSelection> SelectAsync(SelectSecondHalfMinutesReferenceWeight request, CancellationToken cancellationToken);
    Task<SecondHalfMinutesReferenceReport> BuildAsync(BuildSecondHalfMinutesReferenceReport request, CancellationToken cancellationToken);
    SecondHalfMinutesReferenceReport ReadPublished(string? version);
}
