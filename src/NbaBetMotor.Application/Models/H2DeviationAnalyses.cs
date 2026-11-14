using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2DeviationRequest(string IdempotencyKey, int HistoryWindow = 10, int MinGames = 5);

public sealed record H2DeviationSeasonReport(int SeasonEndYear, int Games, int HistoryOnlyGames, int PlayerGames,
    string ForecastHash, string SourceForecastHash, JsonElement Evaluation);

public sealed record H2DeviationReport(Guid Id, string Title, DateTimeOffset CreatedAt, string ReportType, string Purpose,
    Guid SourceRunId, Guid SnapshotRunId, string SourceInputHash, string SourceTargetHash, int HistoryWindow, int MinGames,
    IReadOnlyList<H2DeviationSeasonReport> Seasons, JsonElement Evaluation, IReadOnlyList<string> Notes)
{
    public string Status => "completed";
    public string Version => "h2-deviation-analysis-v1";
}

public sealed record H2DeviationJob(Guid Id, string Title, Guid SourceRunId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt, string? Error, int ProcessedSeasons, int HistoryWindow, int MinGames,
    Guid? ReportId, Guid? MarginReportId, H2DeviationReport? Report, H2DeviationReport? MarginReport)
{
    public int TotalSeasons => H2MinutesStudyProtocol.Current.SeasonEndYears.Count;
}

public interface IH2DeviationAnalysisService
{
    Task<H2DeviationJob> StartAsync(H2DeviationRequest request, CancellationToken ct);
    Task<H2DeviationJob> LatestAsync(CancellationToken ct);
    Task<H2DeviationJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2DeviationJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2DeviationReport?> FindReportAsync(Guid id, CancellationToken ct);
}
