using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2RoleRequest(string IdempotencyKey, int ToleranceSeconds = 60, int MinGames = 5);
public sealed record H2RoleReport(Guid Id, string Title, DateTimeOffset CreatedAt, Guid SourceRunId, string SourceInputHash,
    string SourceTargetHash, int ToleranceSeconds, int MinGames, IReadOnlyList<JsonElement> Seasons, IReadOnlyList<string> Notes)
{
    public string EligibleRosterVersion { get; init; } = H2SnapshotReport.LegacyRoster;
    public string ReportType => "role_analysis";
    public string Version => "h2-role-analysis-v1";
    public string Status => "completed";
    public string Purpose => "Oyuncunun ilk yarı süresiyle geçmiş ikinci yarı süreleri arasındaki ilişkiyi ve depth chart sırasına göre örnek kapsamını ölçer.";
}

public sealed record H2RoleJob(Guid Id, string Title, Guid SourceRunId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt, string? Error, int ProcessedSeasons, int ToleranceSeconds, int MinGames, Guid? ReportId, H2RoleReport? Report)
{
    public int TotalSeasons => 4;
}
public sealed record H2RoleTeam(long TeamSeasonId, string? TeamName);
public sealed record H2RoleMatch(long GameId, int SeasonEndYear, DateOnly GameDate, string? HomeTeam, string? AwayTeam);
public interface IH2RoleAnalysisService
{
    Task<H2RoleJob> StartAsync(H2RoleRequest request, CancellationToken ct);
    Task<H2RoleJob> LatestAsync(CancellationToken ct);
    Task<H2RoleJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2RoleJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2RoleReport?> FindReportAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<H2RoleTeam>> TeamsAsync(Guid id, int seasonEndYear, CancellationToken ct);
    Task<H2MinutesPage<H2RoleMatch>> GamesAsync(Guid id, int seasonEndYear, long? teamSeasonId, int page, int pageSize, CancellationToken ct);
    Task<JsonElement> DetailAsync(Guid id, long gameId, long? playerId, CancellationToken ct);
}
