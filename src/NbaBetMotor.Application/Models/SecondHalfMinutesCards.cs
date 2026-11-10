namespace NbaBetMotor.Application.Models;

public static class SecondHalfMinutesPilot
{
    public const int SeasonEndYear = 2024;
    public const long DatasetId = 1;
    public const string ManifestHash = "89ffa6eb083fa2fed7b31edc5d9fdd76777aa0f2e7653e7ebdc96807c58fbd26";
}

public sealed record SecondHalfMinutesReferenceSeason(int EndYear, long DatasetId, long AnnualPublicationId,
    string ManifestHash, DateOnly FromDate, DateOnly ToDate)
{
    public static SecondHalfMinutesReferenceSeason Pilot { get; } = new(SecondHalfMinutesPilot.SeasonEndYear,
        SecondHalfMinutesPilot.DatasetId, 1, SecondHalfMinutesPilot.ManifestHash, new(2023, 10, 24), new(2024, 4, 14));
    public static SecondHalfMinutesReferenceSeason Validation { get; } = new(2025, 3, 2,
        "e3de208411f3047929b1d03bb331dac798faddcf228caee496783fdec8b5d1fa", new(2024, 10, 22), new(2025, 4, 13));

    public static SecondHalfMinutesReferenceSeason ForYear(int endYear) => endYear switch
    {
        2024 => Pilot,
        2025 => Validation,
        _ => throw new ArgumentOutOfRangeException(nameof(endYear), "Yalnız geliştirme ve doğrulama sezonları kullanılabilir.")
    };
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
