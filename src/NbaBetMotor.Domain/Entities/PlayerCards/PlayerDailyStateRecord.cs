namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class PlayerDailyStateRecord
{
    public long StateId { get; set; }
    public long PlayerId { get; set; }
    public short SeasonEndYear { get; set; }
    public DateOnly AsOfDateExclusive { get; set; }
    public long SnapshotId { get; set; }
    public long ProfileId { get; set; }
    public long? AnnualCardId { get; set; }
    public required string AnnualDependencyHash { get; set; }
    public required string InputHash { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public required string ResultHash { get; set; }
    public DateTimeOffset CalculatedAt { get; set; }
}
