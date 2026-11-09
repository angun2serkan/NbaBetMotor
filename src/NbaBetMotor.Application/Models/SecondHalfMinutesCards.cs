namespace NbaBetMotor.Application.Models;

public static class SecondHalfMinutesPilot
{
    public const int SeasonEndYear = 2024;
    public const long DatasetId = 1;
    public const string ManifestHash = "89ffa6eb083fa2fed7b31edc5d9fdd76777aa0f2e7653e7ebdc96807c58fbd26";
}

/// <summary>GameDate is the exclusive history cutoff for every player in this result.</summary>
public sealed record SecondHalfMinutesGameCards(long GameId, DateOnly GameDate, int SeasonEndYear,
    long DatasetId, string ManifestHash, long ReferencePublicationId, string ProfileVersion,
    IReadOnlyList<SecondHalfMinutesPlayerCard> Players);

public sealed record SecondHalfMinutesPlayerCard(long PlayerId, long? PlayerDayId, long? AnnualCardId,
    string Status, string? ReferenceStatus, int? ReferenceSeasonEndYear, string? CoverageStatus,
    int? IncludedPlayerGames, IReadOnlyList<SecondHalfMinutesCardWindow> Windows);

public sealed record SecondHalfMinutesCardWindow(int WindowSize, int GamesObserved, int GamesPlayed,
    DateOnly? LatestObservedDate, DateOnly? LatestPlayedDate, decimal? H2SecondsPerRosterGame,
    decimal? H2SecondsPerPlayedGame);

public interface ISecondHalfMinutesCardReader
{
    const int MaxPlayerIds = 50;

    Task<SecondHalfMinutesGameCards> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        IReadOnlyList<long> playerIds, CancellationToken cancellationToken);
}
