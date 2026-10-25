using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IBrefGameIdentityResolver
{
    Task<Game?> ResolveAsync(Game incoming, long awayTeamSeasonId, long homeTeamSeasonId,
        CancellationToken cancellationToken = default);

    Task<Player?> ResolvePlayerAsync(Player incoming, CancellationToken cancellationToken = default) => Task.FromResult<Player?>(null);

    Task<Game?> WithFixtureLockAsync(Game incoming, long awayTeamSeasonId, long homeTeamSeasonId,
        Func<CancellationToken, Task<Game?>> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
}
