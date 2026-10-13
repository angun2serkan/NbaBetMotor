using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IGameImportWriter
{
    /// <summary>Saves a validated batch atomically and replaces only datasets available in that batch.</summary>
    Task<Game> SaveAsync(GameImportBatch batch, CancellationToken cancellationToken = default);
}
