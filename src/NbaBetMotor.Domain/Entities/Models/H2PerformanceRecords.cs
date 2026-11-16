namespace NbaBetMotor.Domain.Entities.Models;

public sealed class H2PerformanceRun
{
    public Guid Id { get; set; }
    public Guid SourceRunId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string CardWindow { get; set; } = "all";
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Error { get; set; }
    public string? ReportJson { get; set; }
}

public sealed class H2PerformanceSeason
{
    public Guid RunId { get; set; }
    public int SeasonEndYear { get; set; }
    public string ForecastHash { get; set; } = "";
}


public sealed class H2PerformanceGame
{
    public Guid RunId { get; set; }
    public int SeasonEndYear { get; set; }
    public long GameId { get; set; }
    public DateOnly GameDate { get; set; }
    public byte[] Forecasts { get; set; } = [];
    public string ForecastHash { get; set; } = "";
    public string PlayerIndex { get; set; } = "[]";
}
