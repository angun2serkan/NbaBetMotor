namespace NbaBetMotor.Domain.Entities;

public sealed class TeamSeasonExternalId
{
    public required string Provider { get; set; }
    public long SeasonId { get; set; }
    public required string ExternalId { get; set; }
    public long TeamSeasonId { get; set; }
}
