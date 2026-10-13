using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface ISeasonRepository
{
    /// <summary>Lists seasons from the most recent end year to the oldest.</summary>
    Task<IReadOnlyList<Season>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Finds a season by its end year; returns null when absent.</summary>
    Task<Season?> GetByEndYearAsync(short endYear, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a season by EndYear and returns its persisted values.
    /// SeasonId is assigned by the database and retained when the season already exists.
    /// Null dates preserve known dates on update; they represent unavailable information.
    /// </summary>
    Task<Season> UpsertAsync(Season season, CancellationToken cancellationToken = default);
}
