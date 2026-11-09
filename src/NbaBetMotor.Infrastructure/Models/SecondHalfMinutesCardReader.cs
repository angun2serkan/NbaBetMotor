using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesCardReader(NbaDbContext db, IHistoricalModelReader modelReader)
    : ISecondHalfMinutesCardReader
{
    public async Task<SecondHalfMinutesGameCards> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        IReadOnlyList<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (gameId <= 0 || datasetId <= 0)
            throw new ArgumentException("Maç ve veri seti kimliği pozitif olmalı.");
        if (playerIds.Count is < 1 or > ISecondHalfMinutesCardReader.MaxPlayerIds || playerIds.Any(id => id <= 0))
            throw new ArgumentException($"1–{ISecondHalfMinutesCardReader.MaxPlayerIds} pozitif oyuncu kimliği girin.", nameof(playerIds));
        var selectedPlayers = playerIds.Distinct().Order().ToArray();

        var binding = await (from dataset in db.HistoricalPlayerDatasets.AsNoTracking()
            join frozen in db.HistoricalCardSourceGames.AsNoTracking() on dataset.SourceId equals frozen.SourceId
            join game in db.Games.AsNoTracking() on frozen.GameId equals game.GameId
            join season in db.Seasons.AsNoTracking() on game.SeasonId equals season.SeasonId
            where dataset.DatasetId == datasetId && frozen.GameId == gameId && season.EndYear == dataset.SeasonEndYear
                && game.Status == GameStatuses.Final && game.CountsTowardRegularSeason
            select new
            {
                dataset.Status, dataset.ManifestHash, dataset.ContractVersion,
                Cutoff = frozen.GameDate, CanonicalDate = game.GameDate,
                Excluded = frozen.IsExcluded || db.DataReviewCases.Any(r => r.GameId == gameId && r.IsCurrent && r.Status != "approved"),
                ReadyDay = db.HistoricalDatasetDays.Any(d => d.DatasetId == datasetId
                    && d.AsOfDateExclusive == frozen.GameDate && d.Status == "ready")
            }).TagWith("SecondHalfMinutesCards/binding").SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Maç seçili veri setinin normal sezon kataloğunda bulunamadı.");

        if (binding.Status != "published" || binding.ContractVersion != HistoricalExclusionPolicy.FullContract)
            throw new HistoricalReadConflictException("historical_dataset_not_published", "Tam dışlama kurallarıyla yayımlanmış bir veri seti gerekir.");
        if (binding.ManifestHash != expectedManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "Veri seti beklenen yayın manifestiyle eşleşmiyor.");
        if (binding.CanonicalDate != binding.Cutoff)
            throw new HistoricalReadConflictException("historical_game_date_mismatch", "Maç tarihi sabit veri setindeki tarihle eşleşmiyor.");
        if (binding.Excluded)
            throw new HistoricalReadConflictException("historical_game_excluded", "Maç, veri incelemesi nedeniyle model kapsamının dışında.");
        if (!binding.ReadyDay)
            throw new HistoricalReadConflictException("historical_day_not_ready", "Maç gününün oyuncu kartları seçili veri setinde hazır değil.");

        var batch = await modelReader.ReadAsync(new(datasetId, binding.Cutoff, binding.Cutoff, selectedPlayers,
            selectedPlayers.Length, ExpectedManifestHash: expectedManifestHash), cancellationToken);
        if (!CardCalculationProfile.IsSupportedDailyVersion(batch.Dataset.ProfileVersion))
            throw new HistoricalReadConflictException("historical_card_profile_unsupported", "Bu kart profili süre modeli tarafından desteklenmiyor.");

        var byPlayer = batch.Items.ToDictionary(card => card.PlayerId);
        var cards = selectedPlayers.Select(id => byPlayer.TryGetValue(id, out var card)
            ? Project(card)
            : new SecondHalfMinutesPlayerCard(id, null, null, "missing", null, null, null, null, [])).ToArray();
        return new(gameId, binding.Cutoff, batch.Dataset.SeasonEndYear, batch.Dataset.DatasetId,
            batch.Dataset.ManifestHash, batch.Dataset.ReferencePublicationId, batch.Dataset.ProfileVersion, cards);
    }

    private static SecondHalfMinutesPlayerCard Project(HistoricalModelPlayerDay card)
    {
        var windows = card.Windows.Values.OrderBy(w => w.WindowSize).Select(w =>
        {
            var metrics = w.Halves[CardScope.H2].Metrics;
            return new SecondHalfMinutesCardWindow(w.WindowSize, w.GamesObserved, w.GamesPlayed,
                w.LatestObservedDate, w.LatestPlayedDate, metrics["rosterMinutesPlayed"].PerGame * 60m,
                metrics["secondsPlayed"].PerGame);
        }).ToArray();
        return new(card.PlayerId, card.PlayerDayId, card.AnnualCardId, card.Status, card.ReferenceStatus,
            card.ReferenceSeasonEndYear, card.CoverageStatus, card.IncludedPlayerGames, windows);
    }
}
