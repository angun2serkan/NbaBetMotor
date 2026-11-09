namespace NbaBetMotor.Domain.Entities;

public sealed class BilyonerAutomationState
{
    public short Id { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset? LastBrowserSeenAtUtc { get; set; }
}

public sealed class BilyonerBrowserJob
{
    public required string NbaGameId { get; init; }
    public required string Status { get; set; }
    public DateTimeOffset? LastSnapshotAtUtc { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
