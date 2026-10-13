using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Scraping;
public sealed record ParsedTeam(string BrefCode, string Name, string SourceUrl);
/// <summary>Schedule classification is provisional; a completed game must also pass box-score title classification.</summary>
public sealed record ParsedScheduleGame(Game Game, ParsedTeam AwayTeam, ParsedTeam HomeTeam,
    int? AwayScore, int? HomeScore, string? VenueName = null);
public sealed record ParsedSchedulePage(IReadOnlyList<ParsedScheduleGame> Games,
    IReadOnlyList<Uri> MonthUrls, DateOnly? RegularSeasonEndDate = null,
    DateOnly? FirstPostseasonDate = null);
