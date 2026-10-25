namespace NbaBetMotor.Application.DepthCharts;

public sealed record EspnTeamIdentity(string EspnTeamId, string Code, string Name);
public sealed record EspnPlayerIdentity(string EspnAthleteId, string FullName, DateOnly? BirthDate = null);
public sealed record EspnPlayerCandidate(long PlayerId, string FullName, DateOnly? BirthDate, string? BrefPlayerId);
public sealed record EspnTeamCandidate(long TeamSeasonId, string Name, string? BrefCode);
public sealed record EspnPlayerIdentityResolution(string EspnAthleteId, string FullName, long? PlayerId,
    IReadOnlyList<EspnPlayerCandidate> Candidates);
public sealed record EspnIdentityReport(long? TeamSeasonId, bool TeamIsBound,
    IReadOnlyList<EspnTeamCandidate> TeamCandidates, IReadOnlyList<EspnPlayerIdentityResolution> Players)
{
    public bool IsResolved => TeamIsBound && TeamSeasonId is > 0 && Players.All(x => x.PlayerId is > 0);
}

public sealed record EspnPlayerBinding(string EspnAthleteId, long? PlayerId, bool CreateNew = false);
public sealed record EspnIdentityBindings(long? TeamSeasonId, IReadOnlyList<EspnPlayerBinding> Players, string Reason);

/// <summary>Only known provider aliases resolve players automatically; name candidates require an explicit binding.</summary>
public interface IEspnIdentityService
{
    Task<EspnIdentityReport> InspectAsync(short seasonEndYear, EspnTeamIdentity team,
        IReadOnlyList<EspnPlayerIdentity> players, CancellationToken cancellationToken = default);
    Task<EspnIdentityReport> BindAsync(short seasonEndYear, EspnTeamIdentity team,
        IReadOnlyList<EspnPlayerIdentity> players, EspnIdentityBindings bindings,
        CancellationToken cancellationToken = default);
}

public sealed class EspnIdentityValidationException(string message) : ArgumentException(message);
public sealed class EspnIdentityConflictException(string message) : InvalidOperationException(message);
