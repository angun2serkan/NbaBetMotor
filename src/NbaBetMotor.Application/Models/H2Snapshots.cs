using System.Text.Json;

namespace NbaBetMotor.Application.Models;

public sealed record H2SnapshotRequest(string Scope, long? GameId, string IdempotencyKey);
public sealed record H2SnapshotSeason(int SeasonEndYear, int Games, int ExcludedGames, int PlayerGames,
    int ZeroH1, int ValidTargets, int MissingTargets, int HistoryOnlyGames, int HistoryOnlyPlayerGames,
    string InputHash, string TargetHash);
public sealed record H2SnapshotReport(Guid Id, string Title, DateTimeOffset CreatedAt, string Scope,
    string InputHash, string TargetHash, IReadOnlyList<H2SnapshotSeason> Seasons, IReadOnlyList<string> Notes)
{
    public const string CurrentRoster = "quarter-roster-v2";
    public const string LegacyRoster = "legacy-quarter-rows";
    public string EligibleRosterVersion { get; init; } = LegacyRoster;
    public string Purpose => "Devredeki oyuncu, H1, maç öncesi kart ve depth chart kapsamını gerçekleşen Q3+Q4 süreleriyle doğrular.";
    public string Status => "completed";
    public string ReportType => "halftime_snapshot";
    public string Version => "h2-snapshot-v1";
}
public sealed record H2SnapshotJob(Guid Id, string Title, string Scope, long? GameId, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, string? Error, int ProcessedGames, int TotalGames,
    string Stage, Guid? ReportId, H2SnapshotReport? Report);
public sealed record H2SnapshotMatch(long GameId, int SeasonEndYear, DateOnly GameDate, string? HomeTeam, string? AwayTeam,
    string Status, string? ExclusionReason, int PlayerCount, int ZeroH1Count, int ValidTargetCount, string? InputHash, string? TargetHash);

public interface IH2SnapshotService
{
    Task<H2SnapshotJob> StartAsync(H2SnapshotRequest request, CancellationToken ct);
    Task<H2SnapshotJob> LatestAsync(CancellationToken ct);
    Task<H2SnapshotJob> GetAsync(Guid id, CancellationToken ct);
    Task<H2SnapshotJob> CancelAsync(Guid id, CancellationToken ct);
    Task<H2MinutesPage<H2SnapshotMatch>> GamesAsync(Guid id, int? seasonEndYear, int page, int pageSize, CancellationToken ct);
    Task<JsonElement> DetailAsync(Guid id, long gameId, long? playerId, CancellationToken ct);
    Task<H2SnapshotReport?> FindReportAsync(Guid id, CancellationToken ct);
}
