using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed record SecondHalfMinutesGameBinding(long SourceId, DateOnly Cutoff, int SeasonEndYear,
    long ReferencePublicationId, string ProfileVersion, bool CurrentReviewExcluded, bool FrozenReviewExcluded)
{
    public static Task<SecondHalfMinutesGameBinding> ReadAsync(NbaDbContext db, long gameId, long datasetId,
        string expectedManifestHash, CancellationToken cancellationToken) =>
        ReadBindingAsync(db, gameId, datasetId, expectedManifestHash, forActuals: false, cancellationToken);

    public static Task<SecondHalfMinutesGameBinding> ReadForActualsAsync(NbaDbContext db, long gameId, long datasetId,
        string expectedManifestHash, CancellationToken cancellationToken) =>
        ReadBindingAsync(db, gameId, datasetId, expectedManifestHash, forActuals: true, cancellationToken);

    private static async Task<SecondHalfMinutesGameBinding> ReadBindingAsync(NbaDbContext db, long gameId, long datasetId,
        string expectedManifestHash, bool forActuals, CancellationToken cancellationToken)
    {
        if (gameId <= 0 || datasetId <= 0)
            throw new ArgumentException("Maç ve veri seti kimliği pozitif olmalı.");

        var binding = await (from dataset in db.HistoricalPlayerDatasets.AsNoTracking()
            join frozen in db.HistoricalCardSourceGames.AsNoTracking() on dataset.SourceId equals frozen.SourceId
            join game in db.Games.AsNoTracking() on frozen.GameId equals game.GameId
            join season in db.Seasons.AsNoTracking() on game.SeasonId equals season.SeasonId
            join profile in db.CardProfiles.AsNoTracking() on dataset.ProfileId equals profile.ProfileId
            where dataset.DatasetId == datasetId && frozen.GameId == gameId && season.EndYear == dataset.SeasonEndYear
                && game.Status == GameStatuses.Final && game.CountsTowardRegularSeason
            select new
            {
                dataset.Status, dataset.ManifestHash, dataset.ContractVersion, dataset.SourceId,
                dataset.SeasonEndYear, dataset.ReferencePublicationId, ProfileVersion = profile.Version,
                Cutoff = frozen.GameDate, CanonicalDate = game.GameDate,
                FrozenReviewExcluded = frozen.IsExcluded,
                CurrentReviewExcluded = db.DataReviewCases.Any(r => r.GameId == gameId && r.IsCurrent && r.Status != "approved"),
                ReadyDay = forActuals || db.HistoricalDatasetDays.Any(d => d.DatasetId == datasetId
                    && d.AsOfDateExclusive == frozen.GameDate && d.Status == "ready")
            }).TagWith("SecondHalfMinutes/gameBinding").SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Maç seçili veri setinin normal sezon kataloğunda bulunamadı.");

        if (binding.Status != "published" || binding.ContractVersion != HistoricalExclusionPolicy.FullContract)
            throw new HistoricalReadConflictException("historical_dataset_not_published", "Tam dışlama kurallarıyla yayımlanmış bir veri seti gerekir.");
        if (binding.ManifestHash != expectedManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "Veri seti beklenen yayın manifestiyle eşleşmiyor.");
        if (binding.CanonicalDate != binding.Cutoff)
            throw new HistoricalReadConflictException("historical_game_date_mismatch", "Maç tarihi sabit veri setindeki tarihle eşleşmiyor.");
        if (!forActuals && (binding.CurrentReviewExcluded || binding.FrozenReviewExcluded))
            throw new HistoricalReadConflictException("historical_game_excluded", "Maç, veri incelemesi nedeniyle model kapsamının dışında.");
        if (!binding.ReadyDay)
            throw new HistoricalReadConflictException("historical_day_not_ready", "Maç gününün oyuncu kartları seçili veri setinde hazır değil.");

        return new(binding.SourceId, binding.Cutoff, binding.SeasonEndYear, binding.ReferencePublicationId, binding.ProfileVersion,
            binding.CurrentReviewExcluded, binding.FrozenReviewExcluded);
    }
}
