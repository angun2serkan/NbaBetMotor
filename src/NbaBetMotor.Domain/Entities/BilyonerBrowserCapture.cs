namespace NbaBetMotor.Domain.Entities;

/// <summary>A browser observation accepted inside a server-verified NBA halftime window.</summary>
public sealed class BilyonerBrowserCapture
{
    public required string NbaGameId { get; init; }
    public required string EventId { get; init; }
    public required string SourceUrl { get; init; }
    public required string Team1 { get; init; }
    public required string Team2 { get; init; }
    public bool Team1IsHome { get; init; }
    public string? BrowserClock { get; init; }
    public DateTimeOffset ObservedAtUtc { get; init; }
    public DateTimeOffset ReceivedAtUtc { get; init; }
    public DateTimeOffset NbaConfirmedAtUtc { get; init; }
    public DateTimeOffset NbaVerifiedAtUtc { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; }
    public required string MarketsJson { get; init; }
}
