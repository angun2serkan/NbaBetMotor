namespace NbaBetMotor.Domain.Constants;

/// <summary>Values allowed by box_score_coverage.state.</summary>
public static class BoxScoreCoverageStates
{
    public const string Pending = "pending";
    public const string Available = "available";
    public const string Unavailable = "unavailable";
    public const string Failed = "failed";
}
