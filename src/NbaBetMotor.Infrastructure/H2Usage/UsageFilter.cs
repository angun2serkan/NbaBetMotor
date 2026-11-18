namespace NbaBetMotor.Infrastructure.H2Usage;

public sealed record UsageFilter(
    int SourceId = 0, int? CompareSourceId = null, string Stage = "allocated", int Window = 0,
    string Grouping = "minutes", int WidthMinutes = 8, int Season = 0, long TeamId = 0,
    decimal? MinMeanMinutes = null, decimal? MaxMeanMinutes = null,
    decimal? MinH1Minutes = null, decimal? MaxH1Minutes = null,
    int? MinAbsMargin = null, int? MaxAbsMargin = null, int MinHistory = 0,
    string Depth = "all", string Starter = "all", string PredictionSource = "all",
    string? Bucket = null, string? Search = null);
