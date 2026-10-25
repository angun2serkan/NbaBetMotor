namespace NbaBetMotor.Domain.Constants;

public static class SourceProviders
{
    public const string BasketballReference = "basketball_reference";
    public const string Nba = "nba";
    public const string Espn = "espn";

    public static bool IsKnown(string provider) => provider is BasketballReference or Nba or Espn;

    public static bool IsAllowedForJob(string provider, string jobType) => jobType switch
    {
        ScrapeJobTypes.BoxScores => provider is BasketballReference or Nba,
        ScrapeJobTypes.DepthCharts => provider is BasketballReference or Espn,
        _ => false
    };
}
