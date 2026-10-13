namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.venues table.</summary>
public sealed class Venue
{
    public long VenueId { get; set; }
    public required string Name { get; set; }
    public string? City { get; set; }
    public string? CountryCode { get; set; }
    public string? TimezoneName { get; set; }
}
