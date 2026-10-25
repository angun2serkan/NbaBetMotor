using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps scrape_runs; primary key: RunId.</summary>
public sealed class ScrapeRun
{
    public long RunId { get; set; }
    public string Provider { get; set; } = SourceProviders.BasketballReference;
    public string? SourceGameUrl { get; set; }
    public string JobType { get; set; } = ScrapeJobTypes.BoxScores;
    public required string Mode { get; set; }
    // Database-generated timestamp; read and write in UTC.
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string Status { get; set; } = ScrapeRunStatuses.Running;
    public required string ParserVersion { get; set; }
    public string? ErrorText { get; set; }
    public short? SeasonEndYear { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public bool ForceRefresh { get; set; }
    public string[]? TargetGameKeys { get; set; }
    public long? ParentRunId { get; set; }
    public bool HistoryInferred { get; set; }
}
