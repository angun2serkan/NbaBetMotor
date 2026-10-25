using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using System.Text;
using System.Text.RegularExpressions;
using NbaBetMotor.Application.Abstractions.DataAccess;

namespace NbaBetMotor.Infrastructure.Nba;

/// <summary>Finds an already resolved fixture when NBA evidence arrived before its BRef identity.</summary>
public sealed class BrefGameIdentityResolver(NbaDbContext db, IUnitOfWork? unitOfWork = null) : IBrefGameIdentityResolver
{
    public async Task<Game?> WithFixtureLockAsync(Game incoming, long awayTeamSeasonId, long homeTeamSeasonId,
        Func<CancellationToken, Task<Game?>> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(operation);
        var key = FormattableString.Invariant($"canonical-game:{incoming.SeasonId}:{awayTeamSeasonId}:{homeTeamSeasonId}:{incoming.GameDate:yyyy-MM-dd}");
        async Task<Game?> Locked(CancellationToken token)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", token);
            return await operation(token);
        }
        if (db.Database.CurrentTransaction is not null) return await Locked(cancellationToken);
        if (unitOfWork is null) throw new InvalidOperationException("Fixture resolution requires the shared database unit of work.");
        Game? result = null;
        await unitOfWork.ExecuteAsync(async token => { result = await Locked(token); }, cancellationToken);
        return result;
    }

    public async Task<Player?> ResolvePlayerAsync(Player incoming, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentException.ThrowIfNullOrWhiteSpace(incoming.BrefPlayerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(incoming.FullName);
        var bound = await db.Players.AsNoTracking().SingleOrDefaultAsync(player => player.BrefPlayerId == incoming.BrefPlayerId, cancellationToken);
        if (bound is not null) return bound;
        var unmapped = await db.Players.AsNoTracking().Where(player => player.BrefPlayerId == null)
            .Select(player => new { player.FullName, player.BirthDate }).ToArrayAsync(cancellationToken);
        var name = NormalizeName(incoming.FullName);
        if (unmapped.Any(player => NormalizeName(player.FullName) == name &&
            (incoming.BirthDate == null || player.BirthDate == null || incoming.BirthDate == player.BirthDate)))
            throw new InvalidDataException("An NBA-only player with this name requires explicit BRef alias mapping in source identity review before importing; no name-based merge or duplicate was created.");
        return null;
    }

    public async Task<Game?> ResolveAsync(Game incoming, long awayTeamSeasonId, long homeTeamSeasonId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        if (incoming.SeasonId <= 0 || string.IsNullOrWhiteSpace(incoming.BrefGameId) || awayTeamSeasonId <= 0 || homeTeamSeasonId <= 0 || awayTeamSeasonId == homeTeamSeasonId)
            throw new ArgumentException("A BRef fixture requires a season, source identity and resolved home/away teams.", nameof(incoming));
        var pair = db.Games.AsNoTracking().Where(game => game.SeasonId == incoming.SeasonId && game.GameDate == incoming.GameDate
                && (game.BrefGameId == null || game.BrefGameId == incoming.BrefGameId)
                && db.GameTeams.Any(team => team.GameId == game.GameId && team.Side == GameSides.Away && team.TeamSeasonId == awayTeamSeasonId)
                && db.GameTeams.Any(team => team.GameId == game.GameId && team.Side == GameSides.Home && team.TeamSeasonId == homeTeamSeasonId));
        var matches = await pair.Where(game => incoming.ScheduledStartAt == null || game.ScheduledStartAt == null || game.ScheduledStartAt == incoming.ScheduledStartAt)
            .OrderBy(game => game.GameId).Take(2).ToArrayAsync(cancellationToken);
        if (matches.Length > 1) throw new InvalidDataException("The BRef fixture matches multiple canonical games; explicit identity resolution is required.");
        if (matches.Length == 0 && incoming.ScheduledStartAt is not null &&
            await pair.AnyAsync(game => game.ScheduledStartAt != null && game.ScheduledStartAt != incoming.ScheduledStartAt, cancellationToken))
            throw new InvalidDataException("The existing canonical fixture has a different UTC tip time; explicit source identity review is required before creating another game.");
        return matches.SingleOrDefault();
    }

    private static string NormalizeName(string value) => Regex.Replace(value.Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ")
        .ToUpperInvariant();
}
