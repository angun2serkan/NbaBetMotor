namespace NbaBetMotor.Domain.Entities;

public sealed class HalftimeTrackingEvent
{
    public long EventId { get; init; }
    public required string NbaGameId { get; init; }
    public long Revision { get; init; }
    public required string Status { get; init; }
    public required string Stage { get; init; }
    public required string Level { get; init; }
    public required string Message { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public int AttemptCount { get; init; }
    public int RetryCount { get; init; }
}
