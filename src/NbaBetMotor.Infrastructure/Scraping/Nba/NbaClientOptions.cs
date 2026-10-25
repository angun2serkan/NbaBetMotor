namespace NbaBetMotor.Infrastructure.Scraping.Nba;

public sealed class NbaClientOptions
{
    public const string SectionName = "NbaScraping";
    public int DelayMilliseconds { get; set; } = 3100;
    public int RequestTimeoutSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 3;
}
