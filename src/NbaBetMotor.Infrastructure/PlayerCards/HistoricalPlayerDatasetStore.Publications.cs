using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalPlayerDatasetStore : IHistoricalDatasetPublicationService
{
    private const string ManifestVersion = "historical-dataset-publication-v1";

    public Task<HistoricalDatasetPublicationInfo> PublishAsync(long jobId, CancellationToken cancellationToken = default)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        return WriteAsync(async () =>
        {
            var job = await db.HistoricalDatasetJobs.FromSqlInterpolated(
                    $"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={jobId} FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                ?? throw new KeyNotFoundException("Tarihsel hazırlama işi bulunamadı.");
            if (job.Status is not ("prepared" or "succeeded") || !job.DatasetId.HasValue)
                throw new InvalidOperationException("Yayın için bütün günleri hazırlanmış iş gerekir.");
            var dataset = await db.HistoricalPlayerDatasets.FromSqlInterpolated(
                    $"SELECT * FROM ml.historical_player_datasets WHERE dataset_id={job.DatasetId.Value} FOR UPDATE")
                .AsNoTracking().SingleAsync(cancellationToken);
            ValidatePublishingJob(job, dataset);
            var manifest = await BuildManifestAsync(dataset, cancellationToken);
            if (job.Status == "succeeded")
                return PublishedInfo(job, dataset, manifest);
            if (dataset.Status != "building")
                throw new InvalidOperationException("Hazırlanmış iş yalnız kendi yayımlanmamış veri setini yayımlayabilir.");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('nbm.historical_publication_job_id', {jobId.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)", cancellationToken);
            if (await db.HistoricalPlayerDatasets.Where(d => d.DatasetId == dataset.DatasetId && d.Status == "building")
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, "published")
                    .SetProperty(d => d.PublishedAt, clock.GetUtcNow()).SetProperty(d => d.ManifestHash, manifest.Hash), cancellationToken) != 1)
                throw new InvalidOperationException("Veri setinin yayın durumu değişti.");
            // CompletedAt remains the immutable calculation completion time. PublishedAt belongs to the dataset.
            if (await db.HistoricalDatasetJobs.Where(j => j.JobId == jobId && j.Status == "prepared")
                .ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, "succeeded"), cancellationToken) != 1)
                throw new InvalidOperationException("Yayının hazırlama işi değişti.");
            var published = await db.HistoricalPlayerDatasets.AsNoTracking()
                .SingleAsync(d => d.DatasetId == dataset.DatasetId, cancellationToken);
            job.Status = "succeeded";
            return PublishedInfo(job, published, manifest);
        }, cancellationToken);
    }

    Task<HistoricalDatasetPublicationInfo> IHistoricalDatasetPublicationService.GetAsync(long datasetId,
        CancellationToken cancellationToken) => GetPublicationAsync(datasetId, cancellationToken);

    public async Task<HistoricalDatasetPublicationInfo> GetPublicationAsync(long datasetId,
        CancellationToken cancellationToken = default)
    {
        if (datasetId <= 0) throw new ArgumentOutOfRangeException(nameof(datasetId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var dataset = await db.HistoricalPlayerDatasets.AsNoTracking().SingleOrDefaultAsync(d => d.DatasetId == datasetId, cancellationToken)
            ?? throw new KeyNotFoundException("Tarihsel veri seti bulunamadı.");
        if (dataset.Status != "published") throw new InvalidOperationException("Veri seti henüz yayımlanmadı.");
        var job = await db.HistoricalDatasetJobs.AsNoTracking()
            .SingleOrDefaultAsync(j => j.DatasetId == datasetId && j.Status == "succeeded", cancellationToken)
            ?? throw new InvalidOperationException("Yayının başarılı hazırlama işi bulunamadı.");
        ValidatePublishingJob(job, dataset);
        var result = PublishedInfo(job, dataset, await BuildManifestAsync(dataset, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private sealed record PublicationPlayer(long PlayerDayId, DateOnly AsOfDateExclusive, long PlayerId,
        long? AnnualCardId, string InputHash, string ResultHash);
    private sealed record PublicationManifest(string Hash, IReadOnlyList<HistoricalPublishedDay> Days, long PlayerCount);

    private async Task<PublicationManifest> BuildManifestAsync(HistoricalPlayerDatasetRecord dataset, CancellationToken token)
    {
        var metadata = await MetadataAsync(dataset.SourceId, dataset.ReferencePublicationId, token);
        var profile = await ValidateDailyProfileAsync(dataset.ProfileId, token);
        var calendar = Calendar(metadata, dataset.FromDate, dataset.ToDate);
        ValidateEnvelope(dataset, metadata, profile.ProfileId, profile.ProfileHash, calendar);
        var days = await db.HistoricalDatasetDays.AsNoTracking().Where(d => d.DatasetId == dataset.DatasetId)
            .OrderBy(d => d.AsOfDateExclusive).ToArrayAsync(token);
        if (calendar.Count == 0 || !days.Select(d => d.AsOfDateExclusive).SequenceEqual(calendar.Select(d => d.AsOfDateExclusive))
            || days.Where((d, i) => d.Status != "ready" || !d.ReadyAt.HasValue || d.ExpectedPlayerCount != calendar[i].ExpectedPlayerCount).Any())
            throw new InvalidOperationException("Yayın bütün beklenen hazır günleri gerektirir.");
        var players = await db.HistoricalPlayerDays.AsNoTracking().Where(p => p.DatasetId == dataset.DatasetId)
            .OrderBy(p => p.AsOfDateExclusive).ThenBy(p => p.PlayerId)
            .Select(p => new PublicationPlayer(p.PlayerDayId, p.AsOfDateExclusive, p.PlayerId, p.AnnualCardId, p.InputHash, p.ResultHash))
            .ToArrayAsync(token);
        if (players.LongLength != dataset.ExpectedPlayerDayCount)
            throw new InvalidOperationException("Oyuncu-gün kapsamı eksik.");
        var windows = await (from w in db.HistoricalPlayerWindows.AsNoTracking()
                             join p in db.HistoricalPlayerDays.AsNoTracking() on w.PlayerDayId equals p.PlayerDayId
                             where p.DatasetId == dataset.DatasetId
                             group w by w.PlayerDayId into rows
                             select new { Id = rows.Key, Count = rows.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, token);
        var halves = await (from h in db.HistoricalPlayerWindowHalves.AsNoTracking()
                            join p in db.HistoricalPlayerDays.AsNoTracking() on h.PlayerDayId equals p.PlayerDayId
                            where p.DatasetId == dataset.DatasetId
                            group h by h.PlayerDayId into rows
                            select new { Id = rows.Key, Count = rows.Count() }).ToDictionaryAsync(x => x.Id, x => x.Count, token);
        var byDay = players.ToLookup(p => p.AsOfDateExclusive);
        var universe = metadata.Annual.Keys.ToHashSet();
        var gameIndex = 0;
        var manifests = new List<HistoricalPublishedDay>(days.Length);
        foreach (var day in days)
        {
            token.ThrowIfCancellationRequested();
            while (gameIndex < metadata.Games.Count && metadata.Games[gameIndex].GameDate < day.AsOfDateExclusive)
                universe.UnionWith(metadata.Games[gameIndex++].RosterPlayerIds);
            var entries = byDay[day.AsOfDateExclusive].ToArray();
            if (!entries.Select(p => p.PlayerId).SequenceEqual(universe.Order()) || entries.Length != day.ExpectedPlayerCount)
                throw new InvalidOperationException("Günün tam geçmiş oyuncu evreni doğrulanamadı.");
            foreach (var player in entries)
            {
                metadata.Annual.TryGetValue(player.PlayerId, out var annual);
                if (player.AnnualCardId != annual?.CardId
                    || player.InputHash != PlayerInputHash(metadata, profile, day.AsOfDateExclusive, player.PlayerId,
                        annual?.CardId, annual?.ResultHash)
                    || !HashFormat(player.ResultHash) || windows.GetValueOrDefault(player.PlayerDayId) != 4
                    || halves.GetValueOrDefault(player.PlayerDayId) != 8)
                    throw new InvalidOperationException("Oyuncu sonucunun bağımlılık veya pencere/yarı kapsamı doğrulanamadı.");
            }
            var dayHash = CardStorageJson.Hash(new
            {
                manifestVersion = ManifestVersion, day.AsOfDateExclusive, day.ExpectedPlayerCount,
                players = entries.Select(p => new { p.PlayerId, p.AnnualCardId, p.InputHash, p.ResultHash }).ToArray()
            });
            manifests.Add(new(day.AsOfDateExclusive, entries.Length, dayHash));
        }
        var hash = CardStorageJson.Hash(new
        {
            manifestVersion = ManifestVersion, dataset.DatasetId, dataset.DatasetHash, dataset.ContractVersion,
            metadata.Source.SourceId, metadata.Source.SourceHash, metadata.Source.SnapshotId,
            referencePublicationId = metadata.Reference.PublicationId, referenceManifestHash = metadata.Reference.ManifestHash,
            profile.ProfileId, profile.ProfileHash, profile.Version, profile.CalculatorVersion, profile.NumericContractVersion,
            dataset.SeasonEndYear, dataset.FromDate, dataset.ToDate, dataset.ExpectedDayCount, dataset.ExpectedPlayerDayCount,
            days = manifests.ToArray()
        });
        return new(hash, manifests.AsReadOnly(), players.LongLength);
    }

    private static void ValidatePublishingJob(HistoricalDatasetJobRecord job, HistoricalPlayerDatasetRecord dataset)
    {
        if (job.DatasetId != dataset.DatasetId || job.SourceId != dataset.SourceId || job.ProfileId != dataset.ProfileId
            || job.ReferencePublicationId != dataset.ReferencePublicationId || job.SeasonEndYear != dataset.SeasonEndYear
            || job.FromDate != dataset.FromDate || job.ToDate != dataset.ToDate || !job.CompletedAt.HasValue
            || !job.LastCompletedDate.HasValue)
            throw new InvalidOperationException("Yayın işi tam ve sabit veri seti zarfıyla eşleşmiyor.");
    }

    private static HistoricalDatasetPublicationInfo PublishedInfo(HistoricalDatasetJobRecord job,
        HistoricalPlayerDatasetRecord dataset, PublicationManifest manifest)
    {
        if (job.Status != "succeeded" || dataset.Status != "published" || !dataset.PublishedAt.HasValue
            || dataset.ManifestHash != manifest.Hash || job.LastCompletedDate != manifest.Days[^1].AsOfDateExclusive)
            throw new InvalidOperationException("Saklanan yayın manifest'i doğrulanamadı.");
        return new(dataset.DatasetId, job.JobId, dataset.ManifestHash, dataset.PublishedAt.Value,
            manifest.Days.Count, manifest.PlayerCount, manifest.Days);
    }

    private static bool HashFormat(string hash) => hash.Length == 64 && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
