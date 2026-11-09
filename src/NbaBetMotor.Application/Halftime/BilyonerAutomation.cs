namespace NbaBetMotor.Application.Halftime;

public sealed record BilyonerAutomationSettings(bool Enabled, DateTimeOffset? LastBrowserSeenAtUtc);
public sealed record BilyonerWorkFixture(
    string NbaGameId, string HomeTeam, string AwayTeam, DateTimeOffset ScheduledStartAtUtc, string? NbaTrackingStatus);
public sealed record BilyonerBrowserJobReport(
    string? NbaGameId, string? Status, DateTimeOffset? LastSnapshotAtUtc, int? Saved, string? Error);
public sealed record BilyonerBrowserJobStatus(
    string NbaGameId, string Status, DateTimeOffset? LastSnapshotAtUtc, int Saved, string? Error, DateTimeOffset? UpdatedAtUtc);

public interface IBilyonerAutomationStore
{
    Task<bool> GetEnabledAsync(CancellationToken ct);
    Task<BilyonerAutomationSettings> GetSettingsAsync(CancellationToken ct);
    Task SetEnabledAsync(bool enabled, CancellationToken ct);
    Task<IReadOnlyList<BilyonerWorkFixture>> GetWorkAsync(DateTimeOffset now, CancellationToken ct);
    Task<IReadOnlyList<BilyonerBrowserJobStatus>> GetJobsAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct);
    Task RecordHeartbeatAsync(IReadOnlyList<BilyonerBrowserJobReport> jobs, DateTimeOffset now, CancellationToken ct);
}
