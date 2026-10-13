namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps nba.game_teams; primary key: (GameId, TeamSeasonId).</summary>
public sealed class GameTeam
{
    public long GameId { get; set; }
    public long SeasonId { get; set; }
    public long TeamSeasonId { get; set; }
    public required string Side { get; set; }
    public int? ReportedScore { get; set; }
    public long? ScheduleSnapshotId { get; set; }
}
