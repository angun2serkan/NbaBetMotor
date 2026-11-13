namespace NbaBetMotor.Domain.Entities;

/// <summary>An append-only human review of one exact source/layout pair; not a historical model eligibility decision.</summary>
public sealed class TeamDepthChartReview
{
    public long ReviewId { get; set; }
    public long TeamSeasonId { get; set; }
    public long SourceVersionId { get; set; }
    public long? LayoutRevisionId { get; set; }
    public string Status { get; set; } = "pending";
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
