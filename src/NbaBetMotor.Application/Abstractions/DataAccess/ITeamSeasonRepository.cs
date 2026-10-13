using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface ITeamSeasonRepository
{
    Task<IReadOnlyList<TeamSeason>> GetBySeasonAsync(long seasonId, CancellationToken cancellationToken = default);

    Task<TeamSeason?> GetByIdAsync(long teamSeasonId, CancellationToken cancellationToken = default);

    Task<TeamSeason?> GetByCodeAsync(long seasonId, string brefCode, CancellationToken cancellationToken = default);

    Task<TeamSeason?> GetLatestByCodeAsync(string brefCode, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves by SeasonId and FranchiseId, retaining the database identity.
    /// Null metadata preserves known city, conference, division and source URL values.
    /// </summary>
    Task<TeamSeason> UpsertAsync(TeamSeason teamSeason, CancellationToken cancellationToken = default);
}
