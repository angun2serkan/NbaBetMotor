namespace NbaBetMotor.Domain.Entities;

public sealed class PlayerExternalId
{
    public required string Provider { get; set; }
    public required string ExternalId { get; set; }
    public long PlayerId { get; set; }
}
