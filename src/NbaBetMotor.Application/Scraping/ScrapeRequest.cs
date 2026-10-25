using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Application.Scraping;

public sealed class ScrapeRequest
{
    public required short SeasonEndYear { get; init; }
    public string Mode { get; init; } = ScrapeRunModes.Historical;
    public string ParserVersion { get; init; } = "bref-v1";
    public string Provider { get; init; } = SourceProviders.BasketballReference;
    public string? SourceGameUrl { get; init; }
    /// <summary>Dates use the source schedule calendar, not a UTC or Istanbul date conversion.</summary>
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    public bool ForceRefresh { get; init; }
    public string[]? TargetGameKeys { get; init; }
    public long? ParentRunId { get; init; }
}
