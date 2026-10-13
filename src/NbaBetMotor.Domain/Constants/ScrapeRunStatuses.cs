namespace NbaBetMotor.Domain.Constants;

/// <summary>Values allowed by scrape_runs.status.</summary>
public static class ScrapeRunStatuses
{
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Partial = "partial";
    public const string Failed = "failed";
}
