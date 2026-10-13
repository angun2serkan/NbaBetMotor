using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>
/// Maps box_score_coverage; composite primary key: GameId, TeamSeasonId, ScopeNo, Dataset.
/// Coverage is tracked separately for each team, scope and dataset.
/// </summary>
public sealed class BoxScoreCoverage
{
    public long GameId { get; set; }
    public long TeamSeasonId { get; set; }
    public short ScopeNo { get; set; }
    public required string Dataset { get; set; }
    public string State { get; set; } = BoxScoreCoverageStates.Pending;
    public long? SourceSnapshotId { get; set; }
    // Read and write in UTC.
    public DateTimeOffset? CheckedAt { get; set; }
    public string? ErrorText { get; set; }
}
