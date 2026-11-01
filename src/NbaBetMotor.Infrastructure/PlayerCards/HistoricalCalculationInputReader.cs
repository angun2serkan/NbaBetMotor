using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>One bulk read of frozen observations and the exact previous publication. No canonical fallbacks.</summary>
public sealed class HistoricalCalculationInputReader(NbaDbContext db, IHistoricalCardSourceService sources)
    : IHistoricalCalculationInputReader
{
    public async Task<HistoricalCalculationInput> LoadAsync(long sourceId, long referencePublicationId,
        CancellationToken cancellationToken = default)
    {
        if (referencePublicationId <= 0) throw new ArgumentOutOfRangeException(nameof(referencePublicationId));
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Historical input reading owns its read-only transaction.");
        // Sources and publications are sealed/immutable, so their identity cannot drift between these reads.
        var source = await sources.GetAsync(sourceId, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var reference = await (from publication in db.CardPublications.AsNoTracking()
                               join profile in db.CardProfiles.AsNoTracking() on publication.ProfileId equals profile.ProfileId
                               where publication.PublicationId == referencePublicationId
                               select new { Publication = publication, profile.Kind, profile.Version, profile.CalculatorVersion })
            .SingleOrDefaultAsync(cancellationToken);
        if (reference is null || reference.Publication.Kind != "annual" || reference.Publication.Status != "published"
            || reference.Publication.PublicationScope != "full" || reference.Publication.SeasonEndYear != source.SeasonEndYear - 1
            || reference.Kind != "annual" || !CardCalculationProfile.IsSupportedSeasonVersion(reference.Version)
            || reference.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
            throw new HistoricalSourceNotReadyException("historical_reference_missing", "Uyumlu ve tam önceki sezon yayını seçilmelidir.");
        var cards = await (from item in db.CardPublicationItems.AsNoTracking()
                           join card in db.PlayerSeasonCards.AsNoTracking() on item.AnnualCardId equals card.CardId
                           where item.PublicationId == referencePublicationId
                           orderby item.PlayerId
                           select new { item.PlayerId, Card = card }).ToArrayAsync(cancellationToken);
        if (cards.Length == 0 || !cards.Select(c => c.PlayerId).SequenceEqual(reference.Publication.ExpectedPlayerIds.Order()))
            throw InvalidFrozen("Önceki yayının oyuncu kapsamı doğrulanamadı.");
        var annuals = cards.Select(entry =>
        {
            var card = entry.Card;
            if (card.PlayerId != entry.PlayerId || card.SeasonEndYear != source.SeasonEndYear - 1
                || card.ProfileId != reference.Publication.ProfileId || CardStorageJson.HashText(CardStorageJson.Canonicalize(card.PayloadJson)) != card.ResultHash)
                throw InvalidFrozen("Önceki oyuncu kartının bağı veya hash'i doğrulanamadı.");
            return new HistoricalAnnualReference(entry.PlayerId, card.CardId, card.ResultHash,
                CardStorageJson.Read<SeasonCardResult>(card.PayloadJson));
        }).ToArray();
        var snapshot = await db.CardInputSnapshots.AsNoTracking().SingleAsync(s => s.SnapshotId == source.SnapshotId, cancellationToken);
        if (snapshot.Status != "ready" || snapshot.Kind != "annual" || snapshot.InputHash != source.SourceHash
            || snapshot.SeasonEndYear != source.SeasonEndYear || snapshot.AsOfDateExclusive.HasValue
            || snapshot.SourceCoverage != "complete" || snapshot.QualityStatus != "accepted" || !snapshot.IsSeasonClosed
            || snapshot.ReviewPolicy != "exclude_pending_reviews_v1"
            || !HistoricalExclusionPolicy.IsSupported(source.ExclusionPolicy))
            throw InvalidFrozen("Dondurulmuş ham kaynak desteklenmiyor.");
        var rows = await db.CardInputRows.AsNoTracking().Where(r => r.SnapshotId == source.SnapshotId)
            .OrderBy(r => r.GameDate).ThenBy(r => r.GameId).ThenBy(r => r.PlayerId).ToArrayAsync(cancellationToken);
        if (rows.LongLength != source.ObservationCount) throw InvalidFrozen("Dondurulmuş gözlem sayısı eşleşmiyor.");
        var observations = rows.Select(row =>
        {
            var input = CardStorageJson.Canonicalize(row.InputJson);
            var provenance = CardStorageJson.Canonicalize(row.ProvenanceJson);
            if (CardStorageJson.Hash(new { input, provenance }) != row.RowHash)
                throw InvalidFrozen("Dondurulmuş gözlem hash'i doğrulanamadı.");
            var value = CardStorageJson.Read<CardGameInput>(input);
            if (value.PlayerId != row.PlayerId || value.GameId != row.GameId || value.GameDate != row.GameDate
                || value.FranchiseId != row.FranchiseId || value.TeamSeasonId != row.TeamSeasonId)
                throw InvalidFrozen("Dondurulmuş gözlem kimliği eşleşmiyor.");
            return value;
        }).ToArray();
        var result = new HistoricalCalculationInput(source, referencePublicationId, reference.Publication.ManifestHash,
            Array.AsReadOnly(annuals), Array.AsReadOnly(observations));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static HistoricalSourceNotReadyException InvalidFrozen(string message) => new("historical_source_integrity_invalid", message);
}
