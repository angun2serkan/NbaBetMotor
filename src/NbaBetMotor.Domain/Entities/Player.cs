namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.players table.</summary>
public sealed class Player
{
    public long PlayerId { get; set; }
    public required string BrefPlayerId { get; set; }
    public required string FullName { get; set; }
    public DateOnly? BirthDate { get; set; }
    public decimal? HeightCm { get; set; }
    public decimal? ListedWeightKg { get; set; }
    public string? Shoots { get; set; }
    public string? SourceUrl { get; set; }
}
