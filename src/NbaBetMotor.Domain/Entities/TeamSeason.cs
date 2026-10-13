namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.team_seasons table.</summary>
public sealed class TeamSeason
{
    public long TeamSeasonId { get; set; }
    public long SeasonId { get; set; }
    public long FranchiseId { get; set; }
    public required string BrefCode { get; set; }
    public required string Name { get; set; }
    public string? City { get; set; }
    public string? Conference { get; set; }
    public string? Division { get; set; }
    public string? SourceUrl { get; set; }
}
