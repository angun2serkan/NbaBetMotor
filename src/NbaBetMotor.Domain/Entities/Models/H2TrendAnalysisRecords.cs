namespace NbaBetMotor.Domain.Entities.Models;

public sealed class H2TrendAnalysisRun
{
    public Guid Id { get; set; }
    public Guid SourceRunId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Title { get; set; } = "";
    public int ToleranceSeconds { get; set; }
    public int MinGames { get; set; }
    public int PeerWeight { get; set; }
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Error { get; set; }
    public string? ReportJson { get; set; }
}

public sealed class H2TrendAnalysisSeason
{
    public Guid RunId { get; set; }
    public int SeasonEndYear { get; set; }
    public string DataHash { get; set; } = "";
    public byte[] Forecasts { get; set; } = [];
    public string ForecastHash { get; set; } = "";
    public string? SummaryJson { get; set; }
}
