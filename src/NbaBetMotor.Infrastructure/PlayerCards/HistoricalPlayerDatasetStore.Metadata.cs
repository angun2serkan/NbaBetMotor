using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalPlayerDatasetStore
{
    private sealed record AnnualIdentity(long PlayerId, long CardId, string ResultHash);
    private sealed record FrozenMetadata(HistoricalCardSourceRecord Source, CardPublicationRecord Reference,
        IReadOnlyList<HistoricalCardSourceGameRecord> Games, IReadOnlyDictionary<long, AnnualIdentity> Annual);

    private async Task<FrozenMetadata> MetadataAsync(long sourceId, long referencePublicationId, CancellationToken token)
    {
        var source = await db.HistoricalCardSources.AsNoTracking().SingleOrDefaultAsync(x => x.SourceId == sourceId, token)
            ?? throw new KeyNotFoundException("Historical source was not found.");
        if (source.Status != "ready" || !source.SealedAt.HasValue)
            throw new InvalidOperationException("Historical source must be sealed before dataset preparation.");
        var reference = await db.CardPublications.AsNoTracking().SingleOrDefaultAsync(x => x.PublicationId == referencePublicationId, token)
            ?? throw new ArgumentException("Pinned annual publication was not found.", nameof(referencePublicationId));
        var annualProfile = await db.CardProfiles.AsNoTracking().SingleAsync(x => x.ProfileId == reference.ProfileId, token);
        if (reference.Kind != "annual" || reference.Status != "published" || reference.PublicationScope != "full"
            || reference.SeasonEndYear != source.SeasonEndYear - 1 || annualProfile.Kind != "annual"
            || !CardCalculationProfile.IsSupportedSeasonVersion(annualProfile.Version)
            || annualProfile.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
            throw new ArgumentException("Historical reference must be the supported full published previous season.", nameof(referencePublicationId));
        var annual = await (from item in db.CardPublicationItems.AsNoTracking()
            join card in db.PlayerSeasonCards.AsNoTracking() on item.AnnualCardId equals card.CardId
            where item.PublicationId == referencePublicationId
            select new AnnualIdentity(item.PlayerId, card.CardId, card.ResultHash)).ToArrayAsync(token);
        if (annual.Length == 0 || annual.Select(x => x.PlayerId).Distinct().Count() != annual.Length
            || !annual.Select(x => x.PlayerId).Order().SequenceEqual(reference.ExpectedPlayerIds.Order()))
            throw new InvalidOperationException("Pinned annual manifest has inconsistent player membership.");
        var games = await db.HistoricalCardSourceGames.AsNoTracking().Where(x => x.SourceId == sourceId)
            .OrderBy(x => x.GameDate).ThenBy(x => x.GameId).ToArrayAsync(token);
        if (games.Length != source.GameCount || games.Length == 0)
            throw new InvalidOperationException("Frozen historical catalogue is incomplete.");
        return new(source, reference, Array.AsReadOnly(games), annual.ToDictionary(x => x.PlayerId));
    }

    private async Task<CardProfileRecord> ValidateDailyProfileAsync(long profileId, CancellationToken token)
    {
        var profile = await db.CardProfiles.AsNoTracking().SingleAsync(x => x.ProfileId == profileId, token);
        if (profile.Kind != "daily" || !CardCalculationProfile.IsSupportedDailyVersion(profile.Version)
            || profile.CalculatorVersion != CardCalculationProfile.CalculatorVersion
            || profile.NumericContractVersion != "decimal-mathpow-v1")
            throw new InvalidOperationException("Historical storage requires the approved daily calculation profile.");
        return profile;
    }

    private static void ValidateDates(int year, DateOnly fromDate, DateOnly toDate)
    {
        if (fromDate < new DateOnly(year - 1, 10, 1) || toDate > new DateOnly(year, 10, 1) || fromDate > toDate)
            throw new ArgumentOutOfRangeException(nameof(fromDate), "Dataset dates must belong to the frozen target season.");
    }

    private static IReadOnlyList<HistoricalDatasetDayInfo> Calendar(FrozenMetadata metadata, DateOnly fromDate, DateOnly toDate)
    {
        var known = metadata.Annual.Keys.ToHashSet();
        var days = new List<HistoricalDatasetDayInfo>();
        foreach (var group in metadata.Games.GroupBy(x => x.GameDate).OrderBy(x => x.Key))
        {
            if (group.Key >= fromDate && group.Key <= toDate)
                days.Add(new(group.Key, "pending", known.Count, null));
            // A day's results and roster identities become usable only on a later date.
            foreach (var game in group) known.UnionWith(game.RosterPlayerIds);
        }
        return days.AsReadOnly();
    }

    private static string DatasetHash(FrozenMetadata metadata, string profileHash, DateOnly fromDate, DateOnly toDate,
        IReadOnlyList<HistoricalDatasetDayInfo> days) => CardStorageJson.Hash(new
        {
            contractVersion = ContractVersion(metadata), metadata.Source.SourceId, metadata.Source.SourceHash,
            metadata.Source.SnapshotId, referencePublicationId = metadata.Reference.PublicationId,
            referenceManifestHash = metadata.Reference.ManifestHash, profileHash, fromDate, toDate,
            days = days.Select(x => new { x.AsOfDateExclusive, x.ExpectedPlayerCount }).ToArray()
        });

    private static void ValidateEnvelope(HistoricalPlayerDatasetRecord dataset, FrozenMetadata metadata,
        long profileId, string profileHash, IReadOnlyList<HistoricalDatasetDayInfo> days)
    {
        if (dataset.ContractVersion != ContractVersion(metadata) || dataset.SourceId != metadata.Source.SourceId
            || dataset.ReferencePublicationId != metadata.Reference.PublicationId || dataset.ProfileId != profileId
            || dataset.SeasonEndYear != metadata.Source.SeasonEndYear || dataset.ExpectedDayCount != days.Count
            || dataset.ExpectedPlayerDayCount != days.Sum(x => (long)x.ExpectedPlayerCount)
            || dataset.DatasetHash != DatasetHash(metadata, profileHash, dataset.FromDate, dataset.ToDate, days))
            throw new InvalidOperationException("Historical dataset envelope does not match its pinned dependencies.");
    }

    private async Task ValidateReplayAsync(long datasetId, DateOnly cutoff, IReadOnlyList<PlayerProjection> incoming, CancellationToken token)
    {
        var players = await db.HistoricalPlayerDays.AsNoTracking().Where(x => x.DatasetId == datasetId && x.AsOfDateExclusive == cutoff)
            .OrderBy(x => x.PlayerId).ToArrayAsync(token);
        if (!players.Select(x => x.PlayerId).SequenceEqual(incoming.Select(x => x.Player.PlayerId)))
            throw new InvalidOperationException("A sealed historical day has different player membership.");
        var ids = players.Select(x => x.PlayerDayId).ToArray();
        var windows = await db.HistoricalPlayerWindows.AsNoTracking().Where(x => ids.Contains(x.PlayerDayId))
            .OrderBy(x => x.WindowSize).ToArrayAsync(token);
        var halves = await db.HistoricalPlayerWindowHalves.AsNoTracking().Where(x => ids.Contains(x.PlayerDayId))
            .OrderBy(x => x.WindowSize).ThenBy(x => x.Scope).ToArrayAsync(token);
        for (var index = 0; index < players.Length; index++)
        {
            var stored = players[index];
            var playerWindows = windows.Where(x => x.PlayerDayId == stored.PlayerDayId).ToArray();
            var playerHalves = halves.Where(x => x.PlayerDayId == stored.PlayerDayId).ToArray();
            foreach (var window in playerWindows) window.PlayerDayId = 0;
            foreach (var half in playerHalves) half.PlayerDayId = 0;
            if (playerWindows.Length != 4 || playerHalves.Length != 8
                || stored.InputHash != incoming[index].Player.InputHash || stored.ResultHash != incoming[index].Player.ResultHash
                || ResultHash(stored, playerWindows, playerHalves) != stored.ResultHash)
                throw new InvalidOperationException("A sealed historical day differs from the replay; change the source or calculation version.");
        }
    }
}
