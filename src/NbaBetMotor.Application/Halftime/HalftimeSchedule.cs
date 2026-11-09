namespace NbaBetMotor.Application.Halftime;

public sealed record NbaScheduledFixture(string NbaGameId, string HomeTeam, string AwayTeam, DateTimeOffset ScheduledStartAtUtc);
public sealed record NbaScheduleReadResult(IReadOnlyList<NbaScheduledFixture> Fixtures, string? Issue);

public interface INbaHalftimeScheduleSource
{
    Task<NbaScheduleReadResult> ReadAsync(IReadOnlyList<DateOnly> easternDates, CancellationToken ct);
}

public interface IHalftimeScheduleStore
{
    Task ImportAsync(IReadOnlyList<NbaScheduledFixture> fixtures, CancellationToken ct);
}

public sealed record HalftimeScheduleStatus(
    DateTimeOffset? LastAttemptAtUtc = null, DateTimeOffset? LastSuccessfulSyncAtUtc = null,
    string? LastError = null, int? FixtureCount = null);

public sealed class HalftimeScheduleHealth
{
    private HalftimeScheduleStatus status = new();

    public HalftimeScheduleStatus Read() => Volatile.Read(ref status);

    public void Attempted(DateTimeOffset at) => Volatile.Write(ref status, Read() with { LastAttemptAtUtc = at });

    public void Succeeded(DateTimeOffset at, int fixtureCount) => Volatile.Write(ref status,
        Read() with { LastSuccessfulSyncAtUtc = at, LastError = null, FixtureCount = fixtureCount });

    public void Failed(string message) => Volatile.Write(ref status, Read() with { LastError = message });
}
