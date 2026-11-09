namespace NbaBetMotor.Domain.Entities;

public sealed class HalftimeGame
{
    public required string NbaGameId { get; init; }
    public required string HomeTeam { get; set; }
    public required string AwayTeam { get; set; }
    public DateTimeOffset ScheduledStartAtUtc { get; set; }
    public long? GameId { get; set; }
    public bool IsScheduleManaged { get; set; }
}
