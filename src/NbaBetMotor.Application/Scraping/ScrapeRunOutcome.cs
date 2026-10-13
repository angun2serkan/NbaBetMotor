using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

public sealed record ScrapeRunOutcome(
    int ImportedGames,
    int SkippedGames,
    int FailedGames,
    string? ErrorText = null);

public sealed record ScrapeRunCompletion(ScrapeRun Run, ScrapeRunOutcome Outcome);
