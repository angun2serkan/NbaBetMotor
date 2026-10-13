namespace NbaBetMotor.Domain.Constants;

/// <summary>Values allowed by games.status.</summary>
public static class GameStatuses
{
    public const string Scheduled = "scheduled";
    public const string Postponed = "postponed";
    public const string InProgress = "in_progress";
    public const string Final = "final";
    public const string Cancelled = "cancelled";
}
