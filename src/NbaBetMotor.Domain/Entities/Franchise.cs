namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.franchises table.</summary>
public sealed class Franchise
{
    public long FranchiseId { get; set; }
    public required string Name { get; set; }
}
