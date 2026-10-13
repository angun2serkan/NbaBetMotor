namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.seasons table.</summary>
public sealed class Season
{
    public long SeasonId { get; set; }
    public short StartYear { get; set; }
    public short EndYear { get; set; }
    public required string Label { get; set; }
    public DateOnly? RegularSeasonStart { get; set; }
    public DateOnly? RegularSeasonEnd { get; set; }
}
