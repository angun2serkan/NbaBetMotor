using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps the nba.games table.</summary>
public sealed class Game
{
    public long GameId { get; set; }
    public long SeasonId { get; set; }
    public string? BrefGameId { get; set; }
    public string? SourceUrl { get; set; }

    /// <summary>The source schedule date, independent of UTC conversion.</summary>
    public DateOnly GameDate { get; set; }

    /// <summary>The scheduled start timestamp in UTC.</summary>
    public DateTimeOffset? ScheduledStartAt { get; set; }

    public string? SourceStartTimeText { get; set; }
    public string? SourceStartTimezone { get; set; }
    public string Status { get; set; } = GameStatuses.Scheduled;
    public string GameType { get; set; } = GameTypes.Unknown;
    public bool CountsTowardRegularSeason { get; set; }
    public bool NeutralSite { get; set; }
    public long? VenueId { get; set; }
    public int? Attendance { get; set; }
    public int? ElapsedSeconds { get; set; }
    public int? OvertimeCount { get; set; }
    public string? Notes { get; set; }

    /// <summary>The creation timestamp assigned by PostgreSQL, read as UTC.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The update timestamp, read as UTC.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
