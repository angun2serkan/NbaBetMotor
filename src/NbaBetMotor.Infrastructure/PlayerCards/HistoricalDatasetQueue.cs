using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Durable admission for explicit frozen-season requests. No work is claimed or generated here.</summary>
public sealed partial class HistoricalDatasetQueue(NbaDbContext db, IHistoricalPlayerDatasetStore datasets,
    ICardPersistenceStore cards, TimeProvider clock) : IHistoricalDatasetQueue, IHistoricalDatasetProductionQueue
{
    public async Task<HistoricalDatasetJobInfo> EnqueueAsync(EnqueueHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);
        EnsureOwnTransaction();
        for (var attempt = 0; ; attempt++)
        {
            // ReadCommitted sees the winning request after waiting for the shared admission lock.
            // A repeatable-read snapshot taken before that wait could miss a job in another table.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", cancellationToken);
                await RejectDeletedRequestKeyAsync(request.IdempotencyKey, cancellationToken);
                var existing = await db.HistoricalDatasetJobs.AsNoTracking()
                    .SingleOrDefaultAsync(j => j.IdempotencyKey == request.IdempotencyKey, cancellationToken);
                if (existing is not null)
                {
                    if (existing.SourceSelectionMode != "frozen" || existing.ParentJobId.HasValue || existing.SeasonEndYear != request.SeasonEndYear
                        || existing.SourceId != request.SourceId || existing.ReferencePublicationId != request.ReferencePublicationId
                        || existing.FromDate != request.FromDate || existing.ToDate != request.ToDate)
                        throw new DailyCardJobConflictException("İstek anahtarı başka bir tarihsel sezon hazırlığı için kullanılmış.");
                    var replay = await GetCoreAsync(existing, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return replay;
                }
                await EnsureIdleAsync(cancellationToken);
                var prepared = await datasets.PrepareInCurrentTransactionAsync(request.SourceId, request.ReferencePublicationId,
                    request.FromDate, request.ToDate, cancellationToken);
                var dataset = prepared.Dataset;
                if (dataset.SeasonEndYear != request.SeasonEndYear)
                    throw new ArgumentException("Kaynak, seçilen hedef sezona ait değil.", nameof(request));
                if (dataset.Status != "building")
                    throw new DailyCardJobConflictException("Yalnız hazırlık durumundaki veri seti için yeni iş oluşturulabilir.");
                if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.DatasetId == dataset.DatasetId, cancellationToken))
                    throw new DailyCardJobConflictException("Bu veri setinin kalıcı işi zaten var. Mevcut istek anahtarını kullanın; durmuş işler açık yeniden deneme akışı gerektirir.");
                var job = new HistoricalDatasetJobRecord
                {
                    SeasonEndYear = checked((short)request.SeasonEndYear), FromDate = request.FromDate, ToDate = request.ToDate,
                    SourceId = dataset.SourceId, DatasetId = dataset.DatasetId, ReferencePublicationId = dataset.ReferencePublicationId,
                    ProfileId = dataset.ProfileId, IdempotencyKey = request.IdempotencyKey, CreatedAt = clock.GetUtcNow()
                };
                db.HistoricalDatasetJobs.Add(job);
                await db.SaveChangesAsync(cancellationToken);
                var result = Info(job, dataset);
                await transaction.CommitAsync(cancellationToken);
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

    public async Task<HistoricalDatasetJobInfo> GetJobAsync(long jobId, CancellationToken cancellationToken = default)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var job = await db.HistoricalDatasetJobs.AsNoTracking().SingleOrDefaultAsync(j => j.JobId == jobId, cancellationToken)
            ?? throw new KeyNotFoundException("Tarihsel sezon hazırlama işi bulunamadı.");
        var result = await GetCoreAsync(job, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<HistoricalDatasetJobInfo> GetCoreAsync(HistoricalDatasetJobRecord job, CancellationToken token)
    {
        if (!job.SourceId.HasValue || !job.DatasetId.HasValue)
            throw new InvalidOperationException("Tarihsel hazırlama işi dondurulmuş kaynak ve veri setine bağlı değil.");
        return Info(job, await datasets.GetInCurrentTransactionAsync(job.DatasetId.Value, token));
    }

    private static HistoricalDatasetJobInfo Info(HistoricalDatasetJobRecord job, HistoricalDatasetInfo dataset)
    {
        if (job.SourceId != dataset.SourceId || job.DatasetId != dataset.DatasetId || job.ProfileId != dataset.ProfileId
            || job.ReferencePublicationId != dataset.ReferencePublicationId || job.SeasonEndYear != dataset.SeasonEndYear
            || job.FromDate != dataset.FromDate || job.ToDate != dataset.ToDate)
            throw new InvalidOperationException("Tarihsel işin sabitlenmiş veri seti bağı doğrulanamadı.");
        return new(job.JobId, job.IdempotencyKey, job.Status, job.ParentJobId, job.CreatedAt,
            job.StartedAt, job.CompletedAt, job.LastCompletedDate, job.ErrorCode, job.Message, dataset);
    }

    private async Task EnsureIdleAsync(CancellationToken token)
    {
        if (await db.HistoricalDatasetJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "capturing"
                || j.Status == "running" || j.Status == "cancel_requested", token)
            || await db.AnnualCardJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "capturing"
                || j.Status == "running" || j.Status == "cancel_requested", token)
            || await db.DailyCardJobs.AsNoTracking().AnyAsync(j => j.Status == "queued" || j.Status == "running"
                || j.Status == "cancel_requested", token))
            throw new DailyCardJobConflictException("Bir oyuncu kartı üretimi zaten sırada veya çalışıyor. Önce o işi tamamlayın ya da iptal edin.");
    }

    private void ValidateRequest(EnqueueHistoricalDatasetRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 160)
            throw new ArgumentException("En fazla 160 karakterli bir istek anahtarı gereklidir.", nameof(request));
        if (request.SeasonEndYear is < 1947 or > 9998
            || request.SeasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
            throw new ArgumentException("Tamamlanmış bir geçmiş sezon seçin.", nameof(request));
        if (request.SourceId <= 0 || request.ReferencePublicationId <= 0)
            throw new ArgumentException("Dondurulmuş kaynak ve önceki yayın kimlikleri pozitif olmalıdır.", nameof(request));
        if (request.FromDate < new DateOnly(request.SeasonEndYear - 1, 10, 1)
            || request.ToDate > new DateOnly(request.SeasonEndYear, 10, 1) || request.FromDate > request.ToDate)
            throw new ArgumentException("Hedef sezon içinde geçerli bir tarih aralığı seçin.", nameof(request));
    }

    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Historical queue operations own their transaction.");
    }

    private static bool Retryable(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState is "23505" or "40001" or "40P01";
}
