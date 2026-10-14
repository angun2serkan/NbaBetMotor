using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Scraping;
public static class ScrapeScheduleSelection
{
    public static string Key(ParsedScheduleGame row) => row.Game.BrefGameId ??
        $"{row.Game.GameDate:yyyyMMdd}:{row.AwayTeam.BrefCode}:{row.HomeTeam.BrefCode}";
    public static bool Includes(ParsedScheduleGame row, ScrapeRunContext context, DateOnly? firstPostseason, DateOnly? regularEnd) =>
        row.Game.GameType is GameTypes.RegularSeason or GameTypes.Unknown &&
        (context.FromDate is null || row.Game.GameDate >= context.FromDate) &&
        (context.ToDate is null || row.Game.GameDate <= context.ToDate) &&
        (firstPostseason is null || row.Game.GameDate < firstPostseason) &&
        (regularEnd is null || row.Game.GameDate <= regularEnd) &&
        (context.TargetGameKeys is null || context.TargetGameKeys.Contains(Key(row), StringComparer.Ordinal));
    public static ScrapeRunGame Tracked(long runId, ParsedScheduleGame row) => new()
    {
        RunId = runId,
        GameKey = Key(row),
        BrefGameId = row.Game.BrefGameId,
        GameDate = row.Game.GameDate,
        AwayTeam = row.AwayTeam.Name,
        HomeTeam = row.HomeTeam.Name,
        AwayBrefCode = row.AwayTeam.BrefCode,
        HomeBrefCode = row.HomeTeam.BrefCode,
        SourceUrl = row.Game.SourceUrl,
        AwayScore = row.AwayScore,
        HomeScore = row.HomeScore
    };
}
