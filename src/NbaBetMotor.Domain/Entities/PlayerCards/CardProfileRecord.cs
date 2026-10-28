namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardProfileRecord
{
    public long ProfileId { get; set; }
    public string Kind { get; set; } = "annual";
    public required string Version { get; set; }
    public required string CalculatorVersion { get; set; }
    public required string NumericContractVersion { get; set; }
    public string ParametersJson { get; set; } = "{}";
    public required string ProfileHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
