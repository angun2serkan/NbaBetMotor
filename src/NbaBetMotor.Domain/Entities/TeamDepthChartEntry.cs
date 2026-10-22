namespace NbaBetMotor.Domain.Entities;

/// <summary>A source-ordered player in one position group of an immutable chart version.</summary>
public sealed class TeamDepthChartEntry
{
    public long VersionId { get; set; }
    public required string PositionCode { get; set; }
    public short SourceOrder { get; set; }
    public long PlayerId { get; set; }
    public required string SourcePlayerName { get; set; }
    public required string PositionRaw { get; set; }
    public decimal? MinutesPlayed { get; set; }
    public decimal? PointsPerGame { get; set; }
    public decimal? ReboundsPerGame { get; set; }
    public decimal? AssistsPerGame { get; set; }
    public decimal? WinShares { get; set; }
    public string? SourceStatsRaw { get; set; }
}
