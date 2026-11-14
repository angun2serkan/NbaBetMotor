using NbaBetMotor.Infrastructure.H2DeviationAnalysis;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public sealed record R07Input(long GameId, DateOnly GameDate, int SeasonEndYear, bool IsScored, long TeamSeasonId,
    long PlayerId, bool? IsStarter, string Role, int? H1Seconds, int? Q1Seconds, int? Q2Seconds, int? Margin,
    double? R05Seconds, int? H2Seconds, string? PlayerName, int? Q1Pf, int? Q2Pf, int? H1Pf, string Context = "unknown");

// Current H2 is joined separately after these forecasts have been persisted.
public sealed record R07Forecast(long GameId, DateOnly GameDate, int SeasonEndYear, long TeamSeasonId,
    long PlayerId, string Group, string Role, string Context, int? H1Seconds, int? Margin, int? H1Pf, int? Q1Pf,
    int? Q2Pf, int TrainedRows, double? R05Seconds, double? RawSeconds, double? LinearSeconds,
    double? CategorySeconds, double? QuartersSeconds);

public sealed record R07Cell(string Group, string Method, R06Metrics Metrics);
public sealed record R07Pair(string Group, string Reference, string Candidate, R06Metrics ReferenceMetrics,
    R06Metrics CandidateMetrics, double? GainSeconds, double? Low95Seconds, double? High95Seconds);
public sealed record R07Margin(string Side, string Band, string Group, R07Pair Comparison, R07Pair R05Comparison);
public sealed record R07FoulCell(string Group, string H1Band, string FoulBand, int Eligible, int Observed, int Games,
    double? MeanH1Seconds, double? MeanH2Seconds, double? MeanQ1Pf, double? MeanQ2Pf, double? Low95Seconds, double? High95Seconds);
public sealed record R07Matched(string Group, int Strata, int OneCount, int ThreeCount, int Games,
    double? OneMeanH2Seconds, double? ThreeMeanH2Seconds, double? DifferenceSeconds, double? Low95Seconds, double? High95Seconds);
public sealed record R07Summary(int PlayerGames, int Games, int Measured, R07Cell[] Groups, R07Pair[] Comparisons,
    R07Margin[] Margins, R07FoulCell[] Fouls, R07Matched[] Matched, R07Matched[] PlayerMatched);
