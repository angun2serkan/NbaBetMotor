namespace NbaBetMotor.Domain.Entities;

public sealed class HalftimeTrackingState
{
    public required string NbaGameId { get; init; }
    public required string FixtureHomeTeam { get; set; }
    public required string FixtureAwayTeam { get; set; }
    public DateTimeOffset FixtureScheduledStartAtUtc { get; set; }
    public long Revision { get; set; }
    public long FirstRevision { get; set; }
    public required string Status { get; set; }
    public required string Stage { get; set; }
    public required string Level { get; set; }
    public required string Message { get; set; }
    public DateTimeOffset LastCheckedAtUtc { get; set; }
    public DateTimeOffset? NextAttemptAtUtc { get; set; }
    public DateTimeOffset? HalftimeConfirmedAtUtc { get; set; }
    public DateTimeOffset? LastConfirmedHalftimeAtUtc { get; set; }
    public DateTimeOffset? FirstSecondHalfAtUtc { get; set; }
    public int AttemptCount { get; set; }
    public int RetryCount { get; set; }
    public string? PendingCaptureJson { get; set; }
}
