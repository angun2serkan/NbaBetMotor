namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_scrape_gaps.</summary>
public sealed class ScrapeGapsView
{
    public long? SeasonId { get; set; }
    public string? SeasonLabel { get; set; }
    public long? GameId { get; set; }
    public DateOnly? GameDate { get; set; }
    public string? SourceUrl { get; set; }
    public long? TeamSeasonId { get; set; }
    public string? TeamName { get; set; }
    public short? ScopeNo { get; set; }
    public string? ScopeLabel { get; set; }
    public string? Dataset { get; set; }
    public string? CoverageState { get; set; }
    public bool? RetryNeeded { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
    public long? SourceSnapshotId { get; set; }
    public string? ErrorText { get; set; }
}
