using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesCardReader(NbaDbContext db, IHistoricalModelReader modelReader)
    : ISecondHalfMinutesCardReader
{
    public async Task<SecondHalfMinutesGameCards> ReadAsync(long gameId, long datasetId, string expectedManifestHash,
        IReadOnlyList<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        if (playerIds.Count is < 1 or > ISecondHalfMinutesCardReader.MaxPlayerIds || playerIds.Any(id => id <= 0))
            throw new ArgumentException($"1–{ISecondHalfMinutesCardReader.MaxPlayerIds} pozitif oyuncu kimliği girin.", nameof(playerIds));
        var selectedPlayers = playerIds.Distinct().Order().ToArray();

        var binding = await SecondHalfMinutesGameBinding.ReadAsync(db, gameId, datasetId, expectedManifestHash, cancellationToken);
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
