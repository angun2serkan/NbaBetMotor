namespace NbaBetMotor.Infrastructure.Scraping.Espn;

public sealed class EspnClientOptions
{
    public const string SectionName = "EspnScraping";
    public int DelayMilliseconds { get; set; } = 3100;
    public int RequestTimeoutSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 3;
}
