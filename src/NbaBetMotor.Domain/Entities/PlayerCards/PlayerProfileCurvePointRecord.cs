namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class PlayerProfileCurvePointRecord
{
    public long CurvePointId { get; set; }
    public long PlayerId { get; set; }
    public string Kind { get; set; } = "annual";
    public short SeasonEndYear { get; set; }
    public DateOnly? SourceDate { get; set; }
    public long? AnnualCardId { get; set; }
    public long? DailyStateId { get; set; }
    public string Scope { get; set; } = "H1";
    public required string MetricKey { get; set; }
    public int? WindowSize { get; set; }
    public required string ValueKind { get; set; }
    public decimal? Value { get; set; }
    public string SupportJson { get; set; } = "{}";
    public required string SemanticKey { get; set; }
}
