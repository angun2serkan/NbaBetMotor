namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardPublicationHeadRecord
{
    public required string HeadKey { get; set; }
    public string Kind { get; set; } = "annual";
    public short SeasonEndYear { get; set; }
    public DateOnly? AsOfDateExclusive { get; set; }
    public long ProfileId { get; set; }
    public string PublicationScope { get; set; } = "full";
    public bool IsCurrent { get; set; }
    public long PublicationId { get; set; }
    public long Revision { get; set; } = 1;
}
