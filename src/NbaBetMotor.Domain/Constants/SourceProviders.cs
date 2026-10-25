namespace NbaBetMotor.Domain.Constants;

public static class SourceProviders
{
    public const string BasketballReference = "basketball_reference";
    public const string Nba = "nba";
    public static bool IsKnown(string provider) => provider is BasketballReference or Nba;
}
