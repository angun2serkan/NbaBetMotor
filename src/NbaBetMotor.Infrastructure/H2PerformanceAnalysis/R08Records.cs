using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public sealed record R08Input(R07Input Source, int?[] Observed, R08CardWindow[] CardWindows);
public sealed record R08CardWindow(int Size, int GamesPlayed, double? SecondsPerGame, int ValidSeconds,
    int?[] ValidGames, double?[] PerGame);

public sealed record R08Window(int Size, string Source, int[] Support, double?[] PerMinute, double?[] Expected);

public sealed record R08Forecast(long GameId, DateOnly GameDate, int SeasonEndYear, long TeamSeasonId,
    long PlayerId, string? PlayerName, string Group, string Role, string Context, int? Margin, int? H1Seconds,
    int?[] Observed, R08Window[] Windows, int TrainedRows, double? R05Seconds, double? BaseSeconds,
    double? RawSeconds, double? DeviationSeconds, double? CombinedSeconds, double? ShootingSeconds,
    double? HandlingSeconds, double? ReboundsSeconds, double? DefenseSeconds);

public sealed record R08Margin(string Side, string Band, string Group, R07Pair Comparison,
    R07Pair R05Comparison, R07Pair[] Contributions);
public sealed record R08Signal(string Group, string StatGroup, int Window, string Metric, string Band,
    int Observed, int Games, double MeanActualSeconds, double MeanH1Seconds);
public sealed record R08Conditional(string Metric, int Window, int Strata, int AboveCount, int UsualCount,
    double? AboveMeanSeconds, double? UsualMeanSeconds, double? DifferenceSeconds);
public sealed record R08Summary(int PlayerGames, int Games, int Measured, R07Cell[] Groups, R07Pair[] Comparisons,
    R08Margin[] Margins, R08Signal[] Signals, R08Conditional[] Conditional);
