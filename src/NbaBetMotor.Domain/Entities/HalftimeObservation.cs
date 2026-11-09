namespace NbaBetMotor.Domain.Entities;

/// <summary>NBA data observed in the halftime window, stored separately from final box scores.</summary>
public sealed class HalftimeObservation
{
    public required string NbaGameId { get; init; }
    public DateTimeOffset? ConfirmedAtUtc { get; init; }
    public DateTimeOffset ObservedAtUtc { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; }
    public short? HomeScore { get; init; }
    public short? AwayScore { get; init; }
    public string? StatisticsJson { get; init; }
    public string? SourceUrl { get; init; }
}
