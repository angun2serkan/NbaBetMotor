using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Bounded reads of immutable typed features; never loads raw observations or recalculates a window.</summary>
public sealed partial class HistoricalModelReader(NbaDbContext db) : IHistoricalModelReader
{
    public async Task<HistoricalModelBatch> ReadAsync(HistoricalModelReadRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        var playerIds = ValidateRequest(request);
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Historical model reads own their read-only transaction.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var dataset = await ReadHeaderAsync(request.DatasetId, cancellationToken);
        if (request.FromDate < dataset.FromDate || request.ToDate > dataset.ToDate)
            throw new ArgumentOutOfRangeException(nameof(request), "Read dates must stay within the published dataset range.");
        if (request.ExpectedManifestHash is not null && request.ExpectedManifestHash != dataset.ManifestHash)
            throw new InvalidOperationException("The selected publication does not match the expected manifest.");
        var selectionHash = CardStorageJson.Hash(new
        {
            readContractVersion = HistoricalModelReadContract.Version, dataset.DatasetId, dataset.ManifestHash,
            request.FromDate, request.ToDate, playerIds
        });
        var query = db.HistoricalPlayerDays.AsNoTracking().Where(p => p.DatasetId == dataset.DatasetId
            && p.AsOfDateExclusive >= request.FromDate && p.AsOfDateExclusive <= request.ToDate);
        if (playerIds is not null) query = query.Where(p => playerIds.Contains(p.PlayerId));
        if (request.After is { } cursor)
        {
            if (cursor.ReadContractVersion != HistoricalModelReadContract.Version || cursor.DatasetId != dataset.DatasetId
                || cursor.ManifestHash != dataset.ManifestHash || cursor.SelectionHash != selectionHash
                || cursor.PlayerId <= 0 || cursor.AsOfDateExclusive < request.FromDate || cursor.AsOfDateExclusive > request.ToDate
                || !await query.TagWith("HistoricalModelRead/anchor").AnyAsync(p => p.AsOfDateExclusive == cursor.AsOfDateExclusive
                    && p.PlayerId == cursor.PlayerId, cancellationToken))
                throw new ArgumentException("The continuation does not belong to this publication and selection.", nameof(request));
            query = query.Where(p => p.AsOfDateExclusive > cursor.AsOfDateExclusive
                || p.AsOfDateExclusive == cursor.AsOfDateExclusive && p.PlayerId > cursor.PlayerId);
        }
        var candidates = await query.TagWith("HistoricalModelRead/players").OrderBy(p => p.AsOfDateExclusive).ThenBy(p => p.PlayerId)
            .Take(request.BatchSize + 1).ToArrayAsync(cancellationToken);
        var page = candidates.Take(request.BatchSize).ToArray();
        var result = new List<HistoricalModelPlayerDay>(page.Length);
        if (page.Length > 0)
        {
            var ids = page.Select(p => p.PlayerDayId).ToArray();
            var windows = await db.HistoricalPlayerWindows.AsNoTracking().TagWith("HistoricalModelRead/windows")
                .Where(w => ids.Contains(w.PlayerDayId)).OrderBy(w => w.PlayerDayId).ThenBy(w => w.WindowSize).ToArrayAsync(cancellationToken);
            var halves = await db.HistoricalPlayerWindowHalves.AsNoTracking().TagWith("HistoricalModelRead/halves")
                .Where(h => ids.Contains(h.PlayerDayId)).OrderBy(h => h.PlayerDayId).ThenBy(h => h.WindowSize).ThenBy(h => h.Scope)
                .ToArrayAsync(cancellationToken);
            var byPlayer = windows.ToLookup(w => w.PlayerDayId);
            var halvesByPlayer = halves.ToLookup(h => h.PlayerDayId);
            foreach (var player in page)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.Add(Project(dataset, player, byPlayer[player.PlayerDayId].ToArray(), halvesByPlayer[player.PlayerDayId].ToArray()));
            }
        }
        HistoricalModelReadCursor? next = candidates.Length > page.Length
            ? new(HistoricalModelReadContract.Version, dataset.DatasetId, dataset.ManifestHash, selectionHash,
                page[^1].AsOfDateExclusive, page[^1].PlayerId) : null;
        await transaction.CommitAsync(cancellationToken);
        return new(HistoricalModelReadContract.Version, dataset, request.FromDate, request.ToDate, result.AsReadOnly(), next);
    }

    private static long[]? ValidateRequest(HistoricalModelReadRequest request)
    {
        if (request.DatasetId <= 0) throw new ArgumentOutOfRangeException(nameof(request), "Dataset ID must be positive.");
        if (request.FromDate > request.ToDate) throw new ArgumentException("Read dates must be in chronological order.", nameof(request));
        if (request.BatchSize is < 1 or > HistoricalModelReadContract.MaxBatchSize)
            throw new ArgumentOutOfRangeException(nameof(request), $"Batch size must be 1–{HistoricalModelReadContract.MaxBatchSize}.");
        if (request.ExpectedManifestHash is not null && !HashFormat(request.ExpectedManifestHash))
            throw new ArgumentException("Expected manifest must be a lowercase SHA-256 hash.", nameof(request));
        if (request.PlayerIds is null) return null;
        if (request.PlayerIds.Count is < 1 or > HistoricalModelReadContract.MaxPlayerIds || request.PlayerIds.Any(id => id <= 0))
            throw new ArgumentException($"Player selection must contain 1–{HistoricalModelReadContract.MaxPlayerIds} positive IDs.", nameof(request));
        return request.PlayerIds.Distinct().Order().ToArray();
    }

    private sealed record Header(HistoricalPlayerDatasetRecord Dataset, HistoricalDatasetJobRecord? Job,
        string SourceHash, long SnapshotId, string SourceStatus, DateTimeOffset? SealedAt, int SourceSeason, string ExclusionPolicy,
        string ReferenceHash, string ReferenceKind, string ReferenceStatus, string ReferenceScope, int ReferenceSeason,
        string ProfileHash, string ProfileKind, string ProfileVersion, string CalculatorVersion, string NumericContractVersion);

    private async Task<HistoricalModelDataset> ReadHeaderAsync(long datasetId, CancellationToken token)
    {
        // Project only provenance from source/reference/profile; no snapshot, annual result JSON, or latest heads.
        var row = await (from d in db.HistoricalPlayerDatasets.AsNoTracking()
            join s in db.HistoricalCardSources.AsNoTracking() on d.SourceId equals s.SourceId
            join r in db.CardPublications.AsNoTracking() on d.ReferencePublicationId equals r.PublicationId
            join p in db.CardProfiles.AsNoTracking() on d.ProfileId equals p.ProfileId
            from j in db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.DatasetId == d.DatasetId && j.Status == "succeeded").DefaultIfEmpty()
            where d.DatasetId == datasetId
            select new Header(d, j, s.SourceHash, s.SnapshotId, s.Status, s.SealedAt, s.SeasonEndYear, s.ExclusionPolicy,
                r.ManifestHash, r.Kind, r.Status, r.PublicationScope, r.SeasonEndYear,
                p.ProfileHash, p.Kind, p.Version, p.CalculatorVersion, p.NumericContractVersion))
            .TagWith("HistoricalModelRead/header").SingleOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("Historical dataset was not found.");
        var dataset = row.Dataset;
        var job = row.Job;
        if (dataset.Status == "deleting")
            throw new HistoricalReadConflictException("historical_dataset_deleting", "Bu veri seti temizleniyor; kısmi model verisi okunamaz.");
        if (dataset.Status != "published" || !dataset.PublishedAt.HasValue || dataset.ManifestHash is null
            || !HashFormat(dataset.ManifestHash) || !HashFormat(dataset.DatasetHash)
            || !HistoricalExclusionPolicy.IsSupported(row.ExclusionPolicy)
            || dataset.ContractVersion != HistoricalExclusionPolicy.Contract(row.ExclusionPolicy)
            || row.NumericContractVersion != "decimal-mathpow-v1"
            || row.SourceStatus != "ready" || !row.SealedAt.HasValue || row.SourceSeason != dataset.SeasonEndYear
            || row.ReferenceKind != "annual" || row.ReferenceStatus != "published" || row.ReferenceScope != "full"
            || row.ReferenceSeason != dataset.SeasonEndYear - 1 || row.ProfileKind != "daily"
            || !HashFormat(row.SourceHash) || !HashFormat(row.ReferenceHash) || !HashFormat(row.ProfileHash)
            || job is null || job.DatasetId != dataset.DatasetId || job.SourceId != dataset.SourceId
            || job.ReferencePublicationId != dataset.ReferencePublicationId || job.ProfileId != dataset.ProfileId
            || job.SeasonEndYear != dataset.SeasonEndYear || job.FromDate != dataset.FromDate || job.ToDate != dataset.ToDate
            || !job.CompletedAt.HasValue || !job.LastCompletedDate.HasValue
            || job.LastCompletedDate < dataset.FromDate || job.LastCompletedDate > dataset.ToDate)
            throw new InvalidOperationException("Model reads require an immutable publication and its exact succeeded preparation job.");
        // Publication verified the complete manifest once. Immutable DB guards keep that proof valid between batches.
        return new(dataset.DatasetId, dataset.DatasetHash, dataset.ManifestHash, dataset.PublishedAt.Value, job.JobId,
            dataset.SeasonEndYear, dataset.FromDate, dataset.ToDate, dataset.ExpectedDayCount, dataset.ExpectedPlayerDayCount,
            dataset.ContractVersion, dataset.SourceId, row.SnapshotId, row.SourceHash,
            dataset.ReferencePublicationId, row.ReferenceHash, dataset.ProfileId, row.ProfileHash,
            row.ProfileVersion, row.CalculatorVersion, row.NumericContractVersion);
    }

    private static bool HashFormat(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
