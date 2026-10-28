namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardPublicationItemRecord
{
    public long PublicationId { get; set; }
    public long PlayerId { get; set; }
    public long? AnnualCardId { get; set; }
    public long? DailyStateId { get; set; }
}
