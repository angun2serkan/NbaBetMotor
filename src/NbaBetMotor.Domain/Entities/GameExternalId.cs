namespace NbaBetMotor.Domain.Entities;

public sealed class GameExternalId
{
    public required string Provider { get; set; }
    public required string ExternalId { get; set; }
    public long GameId { get; set; }
}
