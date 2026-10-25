namespace NbaBetMotor.Domain.Entities;

/// <summary>Immutable parsed source observation with a versioned reconciliation outcome.</summary>
public sealed class BoxScoreSourceImport
{
    public long ImportId { get; set; }
    public required string Provider { get; set; }
    public required string ExternalGameId { get; set; }
    public long? GameId { get; set; }
    public long SeasonId { get; set; }
    public long SourceSnapshotId { get; set; }
    public required string ParsedNbaGameJson { get; set; }
    public required string ContentHash { get; set; }
    public string Status { get; set; } = "pending_identity";
    public int Version { get; set; } = 1;
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
}
