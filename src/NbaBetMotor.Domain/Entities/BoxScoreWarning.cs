namespace NbaBetMotor.Domain.Entities;

/// <summary>A source statistic rejected from the current facts; original HTML remains in its snapshot.</summary>
public sealed class BoxScoreWarning
{
    public long WarningId { get; set; }
    public long GameId { get; set; }
    public long TeamSeasonId { get; set; }
    public long? PlayerId { get; set; }
    public short ScopeNo { get; set; }
    public required string Dataset { get; set; }
    /// <summary>Camel-case statistic property used by the API, e.g. astRatio.</summary>
    public required string Statistic { get; set; }
    public required string SourceStatistic { get; set; }
    public required string RawValue { get; set; }
    public required string Reason { get; set; }
    public long SourceSnapshotId { get; set; }
}
