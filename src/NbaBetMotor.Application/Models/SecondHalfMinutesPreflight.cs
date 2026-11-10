namespace NbaBetMotor.Application.Models;

public sealed record SecondHalfMinutesPreflightReport(int SeasonEndYear, long DatasetId, string ManifestHash,
    int RoundingToleranceSeconds, IReadOnlyList<SecondHalfMinutesPreflightGame> Games);

public sealed record SecondHalfMinutesPreflightGame(long GameId, DateOnly GameDate, string? BrefGameId,
    string? AwayTeam, string? HomeTeam, int? OvertimeCount, long? ReviewId, string? ReviewStatus,
    bool ReviewExcluded, int CoverageAvailableSlots, int ValidRawSlots, bool CardDayReady,
    DateTimeOffset? CardPublishedAtUtc, DateTimeOffset? NativeH1ObservedAtUtc, string PregameRosterEvidence,
    string PregameDepthEvidence, int DepthSeasonSummaryTeams, int DepthPregameSnapshotTeams,
    bool ReconstructionPreflightReady, bool VerifiedReplayReady,
    IReadOnlyList<string> ReasonCodes, IReadOnlyList<SecondHalfMinutesPreflightPeriod> Periods);

public sealed record SecondHalfMinutesPreflightPeriod(string Side, int Quarter, string? Team,
    string CoverageState, string? CoverageProvider, int? RawRows, int? PlayedRows,
    int? ValidPlayedSeconds, int? H2ToleranceSeconds, int? H2DeltaSeconds);

public interface ISecondHalfMinutesPreflight
{
    Task<SecondHalfMinutesPreflightReport> ReadAsync(CancellationToken cancellationToken);
    Task<SecondHalfMinutesPreflightReport> ReadAsync(int seasonEndYear, CancellationToken cancellationToken);
}
