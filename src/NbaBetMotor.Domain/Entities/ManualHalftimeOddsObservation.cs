namespace NbaBetMotor.Domain.Entities;

public sealed class ManualHalftimeOddsObservation
{
    public Guid SubmissionId { get; init; }
    public required string NbaGameId { get; init; }
    public DateTimeOffset ObservedAtUtc { get; init; }
    public DateTimeOffset RecordedAtUtc { get; init; }
    // Team order on Bilyoner can differ from the NBA home/away order.
    public bool? Team1IsHome { get; init; }
    public List<ManualHalftimeOddsLine> Lines { get; init; } = [];
}

public sealed class ManualHalftimeOddsLine
{
    public Guid SubmissionId { get; init; }
    public short LineNo { get; init; }
    public required string Market { get; init; }
    public decimal Line { get; init; }
    public decimal? OverOdds { get; init; }
    public decimal? UnderOdds { get; init; }
    public decimal? Team1Odds { get; init; }
    public decimal? Team2Odds { get; init; }
    public string? HandicapSide { get; init; }
}
