namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardRunItemRecord
{
    public long RunId { get; set; }
    public long PlayerId { get; set; }
    public string Status { get; set; } = "queued";
    public long? AnnualCardId { get; set; }
    public long? DailyStateId { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
