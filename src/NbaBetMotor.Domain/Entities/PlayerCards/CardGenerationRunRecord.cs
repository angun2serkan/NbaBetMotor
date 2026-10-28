namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardGenerationRunRecord
{
    public long RunId { get; set; }
    public string Kind { get; set; } = "annual";
    public short SeasonEndYear { get; set; }
    public DateOnly? AsOfDateExclusive { get; set; }
    public long ProfileId { get; set; }
    public long? SnapshotId { get; set; }
    public long? ReferencePublicationId { get; set; }
    public string PublicationScope { get; set; } = "full";
    public long[] ExpectedPlayerIds { get; set; } = [];
    public required string IdempotencyKey { get; set; }
    public required string LogicalJobKey { get; set; }
    public string Status { get; set; } = "queued";
    public string ReadinessStatus { get; set; } = "unknown";
    public long? ParentRunId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
