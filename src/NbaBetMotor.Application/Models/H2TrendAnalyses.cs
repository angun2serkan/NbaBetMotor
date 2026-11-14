using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2TrendRequest(string IdempotencyKey, int ToleranceSeconds = 60, int MinGames = 5, int PeerWeight = 5);
public sealed record H2TrendReport(Guid Id, string Title, DateTimeOffset CreatedAt, Guid SourceRunId, string SourceInputHash,
    string SourceTargetHash, int ToleranceSeconds, int MinGames, int PeerWeight, IReadOnlyList<H2TrendSeason> Seasons, JsonElement Evaluation, IReadOnlyList<string> Notes)
{
    public string EligibleRosterVersion => H2SnapshotReport.CurrentRoster;
    public string ReportType => "trend_analysis";
    public string Version => "h2-trend-analysis-v1";
    public string Status => "completed";
    public string Purpose => "Süre trendinin, kadro koşullarının ve transfer sonrası rol bilgisinin ikinci yarı süre tahminine katkısını geçmiş maçlarda ölçer.";
}

public sealed record H2TrendJob(Guid Id, string Title, Guid SourceRunId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt, string? Error, int ProcessedSeasons, int ToleranceSeconds, int MinGames, int PeerWeight, Guid? ReportId, H2TrendReport? Report)
{
    public int TotalSeasons => 4;
}
public sealed record H2TrendSeason(int SeasonEndYear, int Games, int HistoryOnlyGames, int PlayerGames,
    string DataHash, string ForecastHash, JsonElement Evaluation, IReadOnlyList<H2TrendExample> TransferExamples);

public sealed record H2TrendExample(long GameId, DateOnly GameDate, long PlayerId, string PlayerName,
    long TeamSeasonId, string? TeamName, int TeamGameNumber, int PersonalMatches, int PeerMatches);

public interface IH2TrendAnalysisService
{
    Task<H2TrendJob> StartAsync(H2TrendRequest request, CancellationToken ct);
    Task<H2TrendJob> LatestAsync(CancellationToken ct);
    Task<H2TrendJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2TrendJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2TrendReport?> FindReportAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<H2RoleTeam>> TeamsAsync(Guid id, int seasonEndYear, CancellationToken ct);
    Task<H2MinutesPage<H2RoleMatch>> GamesAsync(Guid id, int seasonEndYear, long? teamSeasonId, int page, int pageSize, CancellationToken ct);
    Task<JsonElement> DetailAsync(Guid id, long gameId, long? playerId, CancellationToken ct);
}
