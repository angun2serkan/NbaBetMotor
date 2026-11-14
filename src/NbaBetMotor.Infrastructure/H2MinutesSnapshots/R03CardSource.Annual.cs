using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed partial class R03CardSource
{
    private static async Task<Dictionary<long, AnnualReference>> LoadAnnualsAsync(NbaDbContext db,
        int priorYear, long? pinnedPublicationId, HashSet<long> excluded, CancellationToken ct)
    {
        var publication = await FullAnnualPublications(db, priorYear)
            .Where(p => !pinnedPublicationId.HasValue || p.PublicationId == pinnedPublicationId)
            .Select(p => new { p.PublicationId, p.SnapshotId, p.ProfileId }).FirstOrDefaultAsync(ct);
        if (publication is null)
        {
            if (pinnedPublicationId.HasValue) throw new InvalidDataException("Historical dataset previous-season publication is unavailable.");
            return [];
        }
        var entries = await (from item in db.CardPublicationItems.AsNoTracking()
            join card in db.PlayerSeasonCards on item.AnnualCardId equals card.CardId
            where item.PublicationId == publication.PublicationId
            select new { item.PlayerId, card.CardId, card.SeasonEndYear, card.SnapshotId, card.ProfileId,
                card.ResultHash, card.PayloadJson }).ToArrayAsync(ct);
        var values = new Dictionary<long, AnnualReference>();
        foreach (var item in entries)
        {
            ct.ThrowIfCancellationRequested();
            var canonical = CardStorageJson.Canonicalize(item.PayloadJson);
            if (CardStorageJson.HashText(canonical) != item.ResultHash)
                throw new InvalidDataException("Previous-season card digest mismatch.");
            var value = JsonSerializer.Deserialize<SeasonCardResult>(canonical, Json) ?? throw new InvalidDataException("Empty annual card.");
            if (value.PlayerId != item.PlayerId || value.SeasonEndYear != priorYear || item.SeasonEndYear != priorYear
                || !value.IsSeasonClosed || value.Summary.LatestObservedDate >= new DateOnly(priorYear, 10, 1)
                || !CardCalculationProfile.IsSupportedSeasonVersion(value.ProfileVersion)
                || value.CalculatorVersion != CardCalculationProfile.CalculatorVersion || item.SnapshotId != publication.SnapshotId
                || item.ProfileId != publication.ProfileId)
                throw new InvalidDataException("Wrong annual reference for historical card.");
            long? cardId = item.CardId;
            var hash = item.ResultHash;
            if (value.Summary.RosterGameIds.Any(excluded.Contains))
            {
                var raw = await db.CardInputRows.AsNoTracking().Where(r => r.SnapshotId == publication.SnapshotId
                    && r.PlayerId == item.PlayerId).Select(r => new { r.GameId, r.InputJson }).ToArrayAsync(ct);
                var games = raw.Where(r => !excluded.Contains(r.GameId)).Select(r =>
                    JsonSerializer.Deserialize<CardGameInput>(r.InputJson, Json) ?? throw new InvalidDataException("Empty prior game."));
                value = new SeasonCardCalculator().Calculate(item.PlayerId, priorYear, games, true);
                hash = CardStorageJson.Hash(value);
                cardId = null;
            }
            values.Add(item.PlayerId, new(publication.PublicationId, cardId, hash, value, Window(value.Summary)));
        }
        return values;
    }
}
