using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Atomic typed day storage. Dataset publication, jobs and model reads are separate stages.</summary>
public sealed partial class HistoricalPlayerDatasetStore(NbaDbContext db, ICardPersistenceStore cards,
    TimeProvider clock) : IHistoricalPlayerDatasetStore
{
    private static string ContractVersion(FrozenMetadata metadata) => HistoricalExclusionPolicy.Contract(metadata.Source.ExclusionPolicy);

    public Task<HistoricalDatasetPrepareResult> PrepareAsync(long sourceId, long referencePublicationId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default)
    {
        ValidatePrepareIds(sourceId, referencePublicationId);
        return WriteAsync(() => PrepareCoreAsync(sourceId, referencePublicationId, fromDate, toDate, cancellationToken),
            cancellationToken, IsolationLevel.RepeatableRead);
    }

    public Task<HistoricalDatasetPrepareResult> PrepareInCurrentTransactionAsync(long sourceId, long referencePublicationId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default)
    {
        ValidatePrepareIds(sourceId, referencePublicationId);
        EnsureCurrentTransaction();
        return PrepareCoreAsync(sourceId, referencePublicationId, fromDate, toDate, cancellationToken);
    }

    private async Task<HistoricalDatasetPrepareResult> PrepareCoreAsync(long sourceId, long referencePublicationId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken)
    {
        var metadata = await MetadataAsync(sourceId, referencePublicationId, cancellationToken);
        ValidateDates(metadata.Source.SeasonEndYear, fromDate, toDate);
        var days = Calendar(metadata, fromDate, toDate);
        if (days.Count == 0) throw new ArgumentException("The selected range contains no frozen match day.");
        var profile = await cards.EnsureProfileInCurrentTransactionAsync("daily", cancellationToken);
        await ValidateDailyProfileAsync(profile.ProfileId, cancellationToken);
        var hash = DatasetHash(metadata, profile.ProfileHash, fromDate, toDate, days);
        await LockAsync("historical-dataset:" + hash, cancellationToken);
        var dataset = await db.HistoricalPlayerDatasets.AsNoTracking()
            .SingleOrDefaultAsync(x => x.DatasetHash == hash, cancellationToken);
        var reused = dataset is not null;
        if (dataset is null)
        {
            dataset = new HistoricalPlayerDatasetRecord
            {
                SourceId = sourceId, ReferencePublicationId = referencePublicationId, ProfileId = profile.ProfileId,
                SeasonEndYear = metadata.Source.SeasonEndYear, FromDate = fromDate, ToDate = toDate,
                ContractVersion = ContractVersion(metadata), DatasetHash = hash, Status = "building",
                ExpectedDayCount = days.Count, ExpectedPlayerDayCount = days.Sum(x => (long)x.ExpectedPlayerCount),
                CreatedAt = clock.GetUtcNow()
            };
            db.HistoricalPlayerDatasets.Add(dataset);
            await db.SaveChangesAsync(cancellationToken);
        }
        if (dataset.Status == "deleting")
            throw new HistoricalCleanupConflictException("Bu veri setinin temizlenmesi sürüyor; aynı kapsamda üretim başlatılamaz.");
        ValidateEnvelope(dataset, metadata, profile.ProfileId, profile.ProfileHash, days);
        return new HistoricalDatasetPrepareResult(await InfoAsync(dataset, days, cancellationToken), reused);
    }

    public async Task<HistoricalDatasetInfo> GetAsync(long datasetId, CancellationToken cancellationToken = default)
    {
        if (datasetId <= 0) throw new ArgumentOutOfRangeException(nameof(datasetId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var result = await GetCoreAsync(datasetId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public Task<HistoricalDatasetInfo> GetInCurrentTransactionAsync(long datasetId, CancellationToken cancellationToken = default)
    {
        if (datasetId <= 0) throw new ArgumentOutOfRangeException(nameof(datasetId));
        EnsureCurrentTransaction();
        return GetCoreAsync(datasetId, cancellationToken);
    }

    private async Task<HistoricalDatasetInfo> GetCoreAsync(long datasetId, CancellationToken cancellationToken)
    {
        var dataset = await db.HistoricalPlayerDatasets.AsNoTracking().SingleOrDefaultAsync(x => x.DatasetId == datasetId, cancellationToken)
            ?? throw new KeyNotFoundException("Historical dataset was not found.");
        var metadata = await MetadataAsync(dataset.SourceId, dataset.ReferencePublicationId, cancellationToken);
        var profile = await ValidateDailyProfileAsync(dataset.ProfileId, cancellationToken);
        var days = Calendar(metadata, dataset.FromDate, dataset.ToDate);
        ValidateEnvelope(dataset, metadata, profile.ProfileId, profile.ProfileHash, days);
        return await InfoAsync(dataset, days, cancellationToken);
    }

    private static void ValidatePrepareIds(long sourceId, long referencePublicationId)
    {
        if (sourceId <= 0 || referencePublicationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceId), "Pinned source and reference IDs must be positive.");
    }

    private void EnsureCurrentTransaction()
    {
        // Preparation reads sealed immutable dependencies, so caller-owned admission transactions
        // may use read-committed and observe the winning request after waiting for the shared lock.
        var transaction = db.Database.CurrentTransaction;
        if (transaction is null || transaction.GetDbTransaction().IsolationLevel is not IsolationLevel.ReadCommitted
            and not IsolationLevel.RepeatableRead and not IsolationLevel.Serializable)
            throw new InvalidOperationException("Transactional historical dataset operations require an existing read-committed, repeatable-read or serializable transaction.");
    }

    public Task<HistoricalDayWriteReceipt> WriteDayAsync(long datasetId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken = default)
    {
        if (datasetId <= 0) throw new ArgumentOutOfRangeException(nameof(datasetId));
        ArgumentNullException.ThrowIfNull(day);
        return WriteAsync(async () =>
        {
            if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.DatasetId == datasetId, cancellationToken))
                throw new InvalidOperationException("A job-bound dataset requires an owning job day write.");
            return await WriteDayCoreAsync(datasetId, day, cancellationToken);
        }, cancellationToken);
    }

    private async Task<HistoricalDayWriteReceipt> WriteDayCoreAsync(long datasetId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken)
    {
        // The same lock order is used by the database guards. Concurrent days cannot seal over a partial write.
        await LockAsync("historical-dataset-write:" + datasetId, cancellationToken);
        var dataset = await db.HistoricalPlayerDatasets.FromSqlInterpolated(
                $"SELECT * FROM ml.historical_player_datasets WHERE dataset_id={datasetId} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("Historical dataset was not found.");
        if (dataset.Status == "deleting")
            throw new HistoricalCleanupConflictException("Silinmekte olan veri setinde gün yazılamaz veya hazır gün yeniden kullanılamaz.");
        var metadata = await MetadataAsync(dataset.SourceId, dataset.ReferencePublicationId, cancellationToken);
        var profile = await ValidateDailyProfileAsync(dataset.ProfileId, cancellationToken);
        var days = Calendar(metadata, dataset.FromDate, dataset.ToDate);
        ValidateEnvelope(dataset, metadata, profile.ProfileId, profile.ProfileHash, days);
        var expectedDay = days.SingleOrDefault(x => x.AsOfDateExclusive == day.AsOfDateExclusive)
            ?? throw new ArgumentException("Calculated day is outside the dataset's frozen calendar.", nameof(day));
        var projection = ProjectDay(dataset, metadata, profile, day, expectedDay.ExpectedPlayerCount);
        var existing = await db.HistoricalDatasetDays.AsNoTracking().SingleOrDefaultAsync(x => x.DatasetId == datasetId
            && x.AsOfDateExclusive == day.AsOfDateExclusive, cancellationToken);
        if (existing?.Status == "ready")
        {
            await ValidateReplayAsync(datasetId, day.AsOfDateExclusive, projection, cancellationToken);
            return new HistoricalDayWriteReceipt(datasetId, day.AsOfDateExclusive, projection.Count, true);
        }
        if (dataset.Status != "building") throw new InvalidOperationException("Only a building dataset accepts a new day.");
        if (existing is not null)
            throw new InvalidOperationException("A partial historical day cannot be overwritten by the atomic day writer.");
        db.HistoricalDatasetDays.Add(new HistoricalDatasetDayRecord
        {
            DatasetId = datasetId, AsOfDateExclusive = day.AsOfDateExclusive,
            Status = "building", ExpectedPlayerCount = expectedDay.ExpectedPlayerCount
        });
        await db.SaveChangesAsync(cancellationToken);
        db.HistoricalPlayerDays.AddRange(projection.Select(x => x.Player));
        await db.SaveChangesAsync(cancellationToken);
        foreach (var player in projection)
        {
            foreach (var window in player.Windows) window.PlayerDayId = player.Player.PlayerDayId;
            foreach (var half in player.Halves) half.PlayerDayId = player.Player.PlayerDayId;
        }
        db.HistoricalPlayerWindows.AddRange(projection.SelectMany(x => x.Windows));
        await db.SaveChangesAsync(cancellationToken);
        db.HistoricalPlayerWindowHalves.AddRange(projection.SelectMany(x => x.Halves));
        await db.SaveChangesAsync(cancellationToken);
        await db.HistoricalDatasetDays.Where(x => x.DatasetId == datasetId && x.AsOfDateExclusive == day.AsOfDateExclusive)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "ready")
                .SetProperty(x => x.ReadyAt, clock.GetUtcNow()), cancellationToken);
        return new HistoricalDayWriteReceipt(datasetId, day.AsOfDateExclusive, projection.Count, false);
    }

    private async Task<HistoricalDatasetInfo> InfoAsync(HistoricalPlayerDatasetRecord dataset,
        IReadOnlyList<HistoricalDatasetDayInfo> calendar, CancellationToken token)
    {
        var stored = await db.HistoricalDatasetDays.AsNoTracking().Where(x => x.DatasetId == dataset.DatasetId)
            .ToDictionaryAsync(x => x.AsOfDateExclusive, token);
        if (stored.Keys.Except(calendar.Select(x => x.AsOfDateExclusive)).Any())
            throw new InvalidOperationException("Stored days do not match the frozen dataset calendar.");
        var days = calendar.Select(x => stored.TryGetValue(x.AsOfDateExclusive, out var row)
            ? new HistoricalDatasetDayInfo(x.AsOfDateExclusive, row.Status, row.ExpectedPlayerCount, row.ReadyAt) : x).ToArray();
        return new(dataset.DatasetId, dataset.SourceId, dataset.ReferencePublicationId, dataset.ProfileId,
            dataset.SeasonEndYear, dataset.FromDate, dataset.ToDate, dataset.DatasetHash, dataset.Status,
            dataset.ExpectedDayCount, dataset.ExpectedPlayerDayCount, Array.AsReadOnly(days));
    }

    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Historical dataset operations own their transaction.");
    }

    private Task LockAsync(string key, CancellationToken token) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", token);

    private async Task<T> WriteAsync<T>(Func<Task<T>> action, CancellationToken token,
        IsolationLevel isolation = IsolationLevel.ReadCommitted)
    {
        EnsureOwnTransaction();
        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(isolation, token);
            try
            {
                var result = await action();
                await transaction.CommitAsync(token);
                return result;
            }
            catch (Exception exception) when (attempt < 2 && Retryable(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    private static bool Retryable(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState is "23505" or "40001" or "40P01";
}
