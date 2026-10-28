namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardInputRowRecord
{
    public long SnapshotId { get; set; }
    public long PlayerId { get; set; }
    public long GameId { get; set; }
    public DateOnly GameDate { get; set; }
    public long FranchiseId { get; set; }
    public long TeamSeasonId { get; set; }
    public required string RowHash { get; set; }
    public string InputJson { get; set; } = "{}";
    public string ProvenanceJson { get; set; } = "{}";
}
