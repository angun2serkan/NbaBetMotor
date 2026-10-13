namespace NbaBetMotor.Infrastructure.Scraping;

public sealed class ScrapingOptions
{
    public const string SectionName = "Scraping";

    /// <summary>The effective request gap is always at least 3,100 milliseconds.</summary>
    public int DelayMilliseconds { get; set; } = 3100;

    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>The effective attempt count is bounded to one through three.</summary>
    public int MaxAttempts { get; set; } = 3;

    public string RawHtmlDirectory { get; set; } = Path.Combine("data", "raw-html");
}
