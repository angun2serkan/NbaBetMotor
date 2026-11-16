using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2PerformanceRequest(string IdempotencyKey, string CardWindow = "all");

public sealed record H2PerformanceSeasonReport(int SeasonEndYear, int Games, int HistoryOnlyGames, int PlayerGames,
    string ForecastHash, string SourceForecastHash, JsonElement Evaluation);

public sealed record H2PerformanceReport(Guid Id, string Title, DateTimeOffset CreatedAt, string ReportType, string Purpose,
    Guid SourceRunId, Guid BaselineRunId, Guid SnapshotRunId, string SourceInputHash, string SourceTargetHash, string CardWindow,
    IReadOnlyList<H2PerformanceSeasonReport> Seasons, JsonElement Evaluation, IReadOnlyList<string> Notes)
{
    public string Status => "completed";
    public string Version => "h2-performance-analysis-v1";
}

public sealed record H2PerformanceJob(Guid Id, string Title, Guid SourceRunId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt, string? Error, int ProcessedSeasons, string CardWindow,
    Guid? ReportId, H2PerformanceReport? Report)
{
    public int TotalSeasons => H2MinutesStudyProtocol.Current.SeasonEndYears.Count;
}

public interface IH2PerformanceAnalysisService
{
    Task<H2PerformanceJob> StartAsync(H2PerformanceRequest request, CancellationToken ct);
    Task<H2PerformanceJob> LatestAsync(CancellationToken ct);
    Task<H2PerformanceJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2PerformanceJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2MinutesPage<H2PerformancePlayer>> PlayersAsync(Guid id, int year, int page, int pageSize, string? search, CancellationToken ct);
    Task<H2PerformancePlayerDetail> PlayerAsync(Guid id, int year, long gameId, long playerId, CancellationToken ct);
    Task<H2PerformanceReport?> FindReportAsync(Guid id, CancellationToken ct);
}


public sealed record H2PerformancePlayer(long GameId, DateOnly GameDate, long TeamSeasonId, long PlayerId,
    string? PlayerName, string Group, int? H1Seconds, double? CombinedSeconds, int? ActualH2Seconds);
public sealed record H2PerformancePlayerDetail(JsonElement Player, int? ActualH2Seconds, IReadOnlyList<string> MetricKeys);
