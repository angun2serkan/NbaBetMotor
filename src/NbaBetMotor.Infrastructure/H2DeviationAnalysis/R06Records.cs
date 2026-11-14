namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public sealed record R06Input(long GameId, DateOnly GameDate, int SeasonEndYear, bool IsScored,
    long TeamSeasonId, long PlayerId, bool? IsStarter, string Role, int? H1Seconds, int? Q1Seconds,
    int? Q2Seconds, int? Margin, double? R05Seconds, int? H2Seconds, string? PlayerName = null);

// The archived predictions never contain the current H2 outcome.
public sealed record R06Forecast(long GameId, DateOnly GameDate, int SeasonEndYear, long TeamSeasonId,
    long PlayerId, string Group, string Role, int? H1Seconds, int? Q1Seconds, int? Q2Seconds, int? Margin,
    int HistoryGames, double? ExpectedH1Seconds, double? SdH1Seconds, double? DeltaSeconds, double? ZScore,
    int TrainedRows, double? R05Seconds, double? RawSeconds, double? DeviationSeconds, double? QuartersSeconds,
    string? PlayerName);

public sealed record R06Metrics(int Eligible, int Scored, int Games, double? MeanForecastSeconds,
    double? MeanActualSeconds, double? BiasSeconds, double? MedianErrorSeconds, double? MaeSeconds,
    int Under, int Over, int Tied);
public sealed record R06Cell(string Group, string Method, R06Metrics Metrics);
public sealed record R06Pair(string Group, string Reference, string Candidate,
    R06Metrics ReferenceMetrics, R06Metrics CandidateMetrics, double? GainSeconds);
public sealed record R06DeviationCell(string Group, string Band, int Eligible, int WithTarget,
    double? MeanH1Seconds, double? MeanExpectedH1Seconds, double? MeanDeltaSeconds, double? MeanQ1Seconds,
    double? MeanQ2Seconds, double? MeanH2Seconds, double? P25H2Seconds, double? MedianH2Seconds, double? P75H2Seconds);
public sealed record R06MarginCell(string Side, string Band, string Group, R06Metrics Metrics);
public sealed record R06Example(long GameId, DateOnly GameDate, long PlayerId, string? PlayerName, string Group,
    string Band, int? H1Seconds, double? ExpectedH1Seconds, double? SdH1Seconds, double? DeltaSeconds,
    double? ZScore, int? Q1Seconds, int? Q2Seconds, double? R05Seconds, double? RawSeconds,
    double? DeviationSeconds, double? QuartersSeconds, int ActualH2Seconds, int HistoryGames);
public sealed record R06Summary(int PlayerGames, int Games, int Measured, R06Cell[] Groups,
    R06Pair[] Comparisons, R06DeviationCell[] Deviations, R06MarginCell[] Margins, R06Example[] Examples);
