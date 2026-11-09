namespace NbaBetMotor.Application.Models;

/// <summary>Reconstructed inputs at the end of Q2. GameDate is the exclusive history cutoff.</summary>
public sealed record SecondHalfMinutesHalftimeInput(long GameId, DateOnly GameDate, int SeasonEndYear,
    long DatasetId, string ManifestHash, long ReferencePublicationId, string ProfileVersion,
    int? AwayScore, int? HomeScore, int? ScoreDifference, IReadOnlyList<SecondHalfMinutesHalftimeTeam> Teams,
    IReadOnlyList<string> Warnings);

public sealed record SecondHalfMinutesHalftimeTeam(long TeamSeasonId, string Name, string Side,
    IReadOnlyList<SecondHalfMinutesHalftimeQuarter> Quarters, IReadOnlyList<SecondHalfMinutesHalftimePlayer> Players);

public sealed record SecondHalfMinutesHalftimeQuarter(short Quarter, int? Points, string Coverage, bool Complete);

public sealed record SecondHalfMinutesHalftimePlayer(long PlayerId, string Name, bool IsCandidate,
    string RosterSource, string Availability, bool? Played, int? Seconds, int? Points, int? Fouls,
    bool? Starter, SecondHalfMinutesPlayerCard? Card);

public interface ISecondHalfMinutesHalftimeReader
{
    Task<SecondHalfMinutesHalftimeInput> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken);
}
