namespace NbaBetMotor.Application.Models;

/// <summary>Postgame regulation Q3/Q4 observations for evaluation, separate from the halftime input.</summary>
public sealed record SecondHalfMinutesActuals(long GameId, DateOnly GameDate, long DatasetId, string ManifestHash,
    string Status, IReadOnlyList<string> ReasonCodes, IReadOnlyList<SecondHalfMinutesActualsTeam> Teams);

public sealed record SecondHalfMinutesActualsTeam(long TeamSeasonId, string? TeamCode, string TeamName, string Side,
    IReadOnlyList<SecondHalfMinutesActualsQuarter> Quarters, IReadOnlyList<SecondHalfMinutesActualsPlayer> Players,
    int? OutsideCandidatePlayerCount, int? OutsideCandidateSeconds);

public sealed record SecondHalfMinutesActualsQuarter(short Quarter, string Status, int? SecondsPlayed, int? DeltaSeconds,
    IReadOnlyList<string> ReasonCodes);

public sealed record SecondHalfMinutesActualsPlayer(long PlayerId, string PlayerName, bool? IsCandidate,
    SecondHalfMinutesPlayerQuarter Q3, SecondHalfMinutesPlayerQuarter Q4, int? SecondsPlayed, string Status);

public sealed record SecondHalfMinutesPlayerQuarter(int? SecondsPlayed, string Status);

public interface ISecondHalfMinutesActualsReader
{
    Task<SecondHalfMinutesActuals> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken);

    Task<SecondHalfMinutesActuals> ReadForReplayAsync(SecondHalfMinutesHalftimeInput frozenInput,
        CancellationToken cancellationToken);
}
