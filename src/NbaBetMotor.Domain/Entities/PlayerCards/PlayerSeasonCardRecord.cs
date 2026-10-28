namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class PlayerSeasonCardRecord
{
    public long CardId { get; set; }
    public long PlayerId { get; set; }
    public short SeasonEndYear { get; set; }
    public long SnapshotId { get; set; }
    public long ProfileId { get; set; }
    public required string InputHash { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public required string ResultHash { get; set; }
    public DateTimeOffset CalculatedAt { get; set; }
}
