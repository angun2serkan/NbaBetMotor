using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2FoulRequest(string IdempotencyKey, int H1BandMinutes = 2);

public sealed record H2FoulSeasonReport(int SeasonEndYear, int Games, int HistoryOnlyGames, int PlayerGames,
    string ForecastHash, string SourceForecastHash, JsonElement Evaluation);

public sealed record H2FoulReport(Guid Id, string Title, DateTimeOffset CreatedAt, string ReportType, string Purpose,
    Guid SourceRunId, Guid BaselineRunId, Guid SnapshotRunId, string SourceInputHash, string SourceTargetHash, int H1BandMinutes,
    IReadOnlyList<H2FoulSeasonReport> Seasons, JsonElement Evaluation, IReadOnlyList<string> Notes)
{
    public string Status => "completed";
    public string Version => "h2-foul-analysis-v1";
}

public sealed record H2FoulJob(Guid Id, string Title, Guid SourceRunId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt, string? Error, int ProcessedSeasons, int H1BandMinutes,
    Guid? ReportId, H2FoulReport? Report)
{
    public int TotalSeasons => H2MinutesStudyProtocol.Current.SeasonEndYears.Count;
}

public interface IH2FoulAnalysisService
{
    Task<H2FoulJob> StartAsync(H2FoulRequest request, CancellationToken ct);
    Task<H2FoulJob> LatestAsync(CancellationToken ct);
    Task<H2FoulJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2FoulJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2FoulReport?> FindReportAsync(Guid id, CancellationToken ct);
}
