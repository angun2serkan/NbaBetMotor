using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Published archive metadata only; no production readiness, job or source catalogue reads.</summary>
public sealed class PlayerCardArchiveService(NbaDbContext db) : IPlayerCardArchiveService
{
    public async Task<PlayerCardArchiveOptions> GetOptionsAsync(CancellationToken token = default)
    {
        var publications = await db.CardPublications.AsNoTracking()
            .Where(p => p.Status == "published" && p.PublicationScope == "full")
            .GroupBy(p => new { p.SeasonEndYear, p.Kind })
            .Select(group => new { group.Key.SeasonEndYear, group.Key.Kind, Count = group.Count() }).ToArrayAsync(token);
        var historical = await db.HistoricalPlayerDatasets.AsNoTracking().Where(d => d.Status == "published")
            .GroupBy(d => d.SeasonEndYear).Select(group => new { SeasonEndYear = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.SeasonEndYear, row => row.Count, token);
        var seasons = await db.Seasons.AsNoTracking().Where(s => s.EndYear >= 1947 && s.EndYear <= 9998)
            .OrderByDescending(s => s.EndYear).Select(s => new { s.EndYear, s.Label }).ToArrayAsync(token);
        return new(seasons.Select(s => new PlayerCardArchiveSeason(s.EndYear, s.Label,
            publications.SingleOrDefault(p => p.SeasonEndYear == s.EndYear && p.Kind == "annual")?.Count ?? 0,
            publications.SingleOrDefault(p => p.SeasonEndYear == s.EndYear && p.Kind == "daily")?.Count ?? 0,
            historical.GetValueOrDefault(s.EndYear))).ToArray());
    }
}
