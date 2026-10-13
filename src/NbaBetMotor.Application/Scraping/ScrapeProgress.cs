namespace NbaBetMotor.Application.Scraping;
public sealed record ScrapeProgress(string Stage, int TotalGames, int ImportedGames,
    int SkippedGames, int FailedGames, string? CurrentGameId = null, string? Message = null);
