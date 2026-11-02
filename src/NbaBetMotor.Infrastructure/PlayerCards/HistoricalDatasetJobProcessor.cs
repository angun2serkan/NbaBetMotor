using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Consumes explicit requests under the shared leader lease, optionally freezing the selected preview first.</summary>
public sealed class HistoricalDatasetJobProcessor(NbaDbContext db, IHistoricalPlayerDatasetStore datasets,
    IHistoricalCalculationInputReader inputs, IHistoricalCardSourceService sources, IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<HistoricalDatasetJobProcessor> logger) : IHistoricalDatasetJobProcessor
{
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AdmissionAsync(cancellationToken);
        var ids = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.Status == "running"
            || j.Status == "capturing" || j.Status == "cancel_requested").Select(j => j.JobId).ToArrayAsync(cancellationToken);
        foreach (var id in ids)
        {
            var job = await LockJobAsync(id, cancellationToken);
            if (job is null || job.Status is not ("running" or "capturing" or "cancel_requested")) continue;
            await StopCoreAsync(job, "interrupted", cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<long?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        EnsureOwnTransaction();
        HistoricalDatasetJobRecord? job;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await AdmissionAsync(cancellationToken);
            job = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.Status == "queued")
                .OrderBy(j => j.JobId).FirstOrDefaultAsync(cancellationToken);
            if (job is null) return null;
            var status = job.SourceSelectionMode == "capture_expected" && !job.DatasetId.HasValue ? "capturing" : "running";
            if (await db.HistoricalDatasetJobs.Where(j => j.JobId == job.JobId && j.Status == "queued")
                .ExecuteUpdateAsync(set => set.SetProperty(j => j.Status, status)
                    .SetProperty(j => j.StartedAt, clock.GetUtcNow()), cancellationToken) != 1)
                throw new InvalidOperationException("Historical request claim changed concurrently.");
            await transaction.CommitAsync(cancellationToken);
            job.Status = status;
        }
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var monitor = MonitorAsync(job.JobId, execution);
        try
        {
            if (job.Status == "capturing")
            {
                // Capture owns its atomic raw-source transaction, without holding admission or the job row lock.
                // A committed source can be reused by the exact hash after a crash before binding below.
                var captured = await sources.CaptureExpectedAsync(job.SeasonEndYear,
                    job.ExpectedSourceHash ?? throw new InvalidOperationException("Historical expected source hash is missing."), execution.Token);
                job = await BindCaptureAsync(job.JobId, captured.Source, execution.Token);
            }
            var dataset = await datasets.GetAsync(job.DatasetId ?? throw new InvalidOperationException("Historical dataset is missing."), execution.Token);
            ValidateEnvelope(job, dataset);
            var remaining = dataset.Days.Where(d => d.Status != "ready").OrderBy(d => d.AsOfDateExclusive).ToArray();
            if (remaining.Length > 0)
            {
                var input = await inputs.LoadAsync(dataset.SourceId, dataset.ReferencePublicationId, execution.Token);
                // A retry must keep the calculation policy pinned by its original profile.
                var profileVersion = await db.CardProfiles.AsNoTracking().Where(p => p.ProfileId == job.ProfileId)
                    .Select(p => p.Version).SingleAsync(execution.Token);
                var timeline = new HistoricalPlayerDayTimeline(input, profileVersion);
                foreach (var day in remaining)
                {
                    execution.Token.ThrowIfCancellationRequested();
                    var calculated = timeline.AdvanceTo(day.AsOfDateExclusive);
                    execution.Token.ThrowIfCancellationRequested();
                    await datasets.WriteJobDayAsync(job.JobId, calculated, execution.Token);
                }
            }
            await EndAsync(job.JobId, "interrupted");
        }
        catch (OperationCanceledException) { await EndAsync(job.JobId, "interrupted"); }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Historical preparation stopped. JobId={JobId}; ErrorType={ErrorType}; Code={Code}.",
                job.JobId, exception.GetType().Name, (exception as SameDateRosterAmbiguousException)?.Code);
            var ambiguity = exception as SameDateRosterAmbiguousException;
            await EndAsync(job.JobId, exception is ArgumentException or HistoricalSourceNotReadyException ? "failed" : "interrupted",
                ambiguity is not null ? "historical_same_date_roster_ambiguous" : (exception as HistoricalSourceNotReadyException)?.Code,
                ambiguity is not null ? AmbiguityMessage(ambiguity)
                    : exception is HistoricalSourceNotReadyException ? exception.Message : null);
        }
        finally { execution.Cancel(); await monitor; }
        return job.JobId;
    }

    private static string AmbiguityMessage(SameDateRosterAmbiguousException error) =>
        FormattableString.Invariant($"Oyuncu {error.PlayerId}, {error.GameDate:yyyy-MM-dd} tarihinde birden fazla kadro kaydına sahip (maçlar: {string.Join(", ", error.GameIds)}). Kayıtlar bu hesaplama sürümünde güvenle sıralanamıyor. Tamamlanan günler korunur; güncel hesaplama sürümüyle yeni üretim başlatın.");

    private async Task<HistoricalDatasetJobRecord> BindCaptureAsync(long jobId, StoredHistoricalCardSource source,
        CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AdmissionAsync(token);
        var job = await LockJobAsync(jobId, token);
        if (job is null || job.Status != "capturing")
            throw new OperationCanceledException("Historical capture ownership was revoked.", token);
        if (job.SourceSelectionMode != "capture_expected" || job.SourceId.HasValue || job.DatasetId.HasValue
            || job.ExpectedSourceHash != source.SourceHash || job.SeasonEndYear != source.SeasonEndYear)
            throw new HistoricalSourceNotReadyException("historical_source_dependency_mismatch",
                "Kaynak sürümü işin sabitlenmiş seçimiyle eşleşmiyor.");
        if (!source.Games.Any(game => game.GameDate >= job.FromDate && game.GameDate <= job.ToDate))
            throw new HistoricalSourceNotReadyException("historical_no_match_days",
                "Seçilen tarih aralığında dondurulmuş normal sezon maç günü bulunmuyor.");
        var prepared = await datasets.PrepareInCurrentTransactionAsync(source.SourceId, job.ReferencePublicationId,
            job.FromDate, job.ToDate, token);
        var dataset = prepared.Dataset;
        if (dataset.ProfileId != job.ProfileId || dataset.SeasonEndYear != job.SeasonEndYear
            || dataset.SourceId != source.SourceId || dataset.ReferencePublicationId != job.ReferencePublicationId
            || dataset.FromDate != job.FromDate || dataset.ToDate != job.ToDate)
            throw new HistoricalSourceNotReadyException("historical_source_dependency_mismatch",
                "Hazırlama profili veya veri seti kapsamı işin sabitlenmiş seçimiyle eşleşmiyor.");
        if (dataset.Status != "building" || await db.HistoricalDatasetJobs.AsNoTracking()
            .AnyAsync(j => j.DatasetId == dataset.DatasetId && j.JobId != jobId, token))
            throw new HistoricalSourceNotReadyException("historical_dataset_conflict",
                "Bu veri setinin hazırlama işi zaten var. Mevcut işi veya frozen yeniden deneme akışını kullanın.");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('nbm.historical_capture_job_id', {jobId.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)", token);
        if (await db.HistoricalDatasetJobs.Where(j => j.JobId == jobId && j.Status == "capturing")
            .ExecuteUpdateAsync(set => set.SetProperty(j => j.SourceId, source.SourceId)
                .SetProperty(j => j.DatasetId, dataset.DatasetId).SetProperty(j => j.Status, "running"), token) != 1)
            throw new OperationCanceledException("Historical capture ownership changed before binding.", token);
        await transaction.CommitAsync(token);
        job.SourceId = source.SourceId;
        job.DatasetId = dataset.DatasetId;
        job.Status = "running";
        return job;
    }

    private async Task EndAsync(long jobId, string fallback, string? errorCode = null, string? errorMessage = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
        await AdmissionAsync(timeout.Token);
        var job = await LockJobAsync(jobId, timeout.Token);
        // Recovery/cancel can revoke this parent. A late producer must never touch a retry child.
        if (job is null || job.Status is not ("running" or "capturing" or "cancel_requested")) return;
        await StopCoreAsync(job, fallback, timeout.Token, errorCode, errorMessage);
        await transaction.CommitAsync(timeout.Token);
    }

    private async Task StopCoreAsync(HistoricalDatasetJobRecord job, string fallback, CancellationToken token,
        string? errorCode = null, string? errorMessage = null)
    {
        if (!job.DatasetId.HasValue)
        {
            if (job.SourceSelectionMode != "capture_expected" || job.SourceId.HasValue)
                throw new InvalidOperationException("Historical dataset is missing.");
            var stopped = job.Status == "cancel_requested" ? "cancelled" : fallback;
            await db.HistoricalDatasetJobs.Where(j => j.JobId == job.JobId && (j.Status == "capturing"
                || j.Status == "running" || j.Status == "cancel_requested")).ExecuteUpdateAsync(set => set
                    .SetProperty(j => j.Status, stopped).SetProperty(j => j.CompletedAt, clock.GetUtcNow())
                    .SetProperty(j => j.LastCompletedDate, (DateOnly?)null)
                    .SetProperty(j => j.ErrorCode, stopped == "cancelled" ? "job_cancelled" : errorCode ?? "historical_" + stopped)
                    .SetProperty(j => j.Message, stopped == "cancelled" ? "Kullanıcı işlemi durdurdu."
                        : errorMessage ?? "Kaynak hazırlığı kesildi; aynı sabitlenmiş kaynak seçimiyle yeniden deneyebilirsiniz."), token);
            return;
        }
        var dataset = await datasets.GetInCurrentTransactionAsync(job.DatasetId.Value, token);
        ValidateEnvelope(job, dataset);
        DateOnly? checkpoint = null;
        foreach (var day in dataset.Days.OrderBy(d => d.AsOfDateExclusive))
        {
            if (day.Status != "ready") break;
            checkpoint = day.AsOfDateExclusive;
        }
        var complete = dataset.Days.Count > 0 && dataset.Days.All(d => d.Status == "ready");
        var status = complete ? "prepared" : job.Status == "cancel_requested" ? "cancelled" : fallback;
        var code = complete ? null : status == "cancelled" ? "job_cancelled" : errorCode ?? "historical_" + status;
        await db.HistoricalDatasetJobs.Where(j => j.JobId == job.JobId && (j.Status == "running"
            || j.Status == "capturing" || j.Status == "cancel_requested")).ExecuteUpdateAsync(set => set
                .SetProperty(j => j.Status, status).SetProperty(j => j.CompletedAt, clock.GetUtcNow())
                .SetProperty(j => j.LastCompletedDate, checkpoint).SetProperty(j => j.ErrorCode, code)
                .SetProperty(j => j.Message, complete ? null : status == "cancelled" ? "Kullanıcı işlemi durdurdu."
                    : errorMessage ?? "Hazırlama kesildi; tamamlanan günler korunur. Yeniden deneyebilirsiniz."), token);
    }

    private async Task MonitorAsync(long jobId, CancellationTokenSource execution)
    {
        try
        {
            while (!execution.IsCancellationRequested)
            {
                await Task.Delay(250, execution.Token);
                using var scope = scopes.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                var status = await context.HistoricalDatasetJobs.AsNoTracking().Where(j => j.JobId == jobId)
                    .Select(j => j.Status).SingleOrDefaultAsync(execution.Token);
                if (status is not ("running" or "capturing")) execution.Cancel();
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            logger.LogWarning("Historical cancellation monitor stopped. ErrorType={ErrorType}.", exception.GetType().Name);
            execution.Cancel();
        }
    }

    private static void ValidateEnvelope(HistoricalDatasetJobRecord job, HistoricalDatasetInfo dataset)
    {
        if (job.DatasetId != dataset.DatasetId || job.SourceId != dataset.SourceId || job.ProfileId != dataset.ProfileId
            || job.ReferencePublicationId != dataset.ReferencePublicationId || job.SeasonEndYear != dataset.SeasonEndYear
            || job.FromDate != dataset.FromDate || job.ToDate != dataset.ToDate || dataset.Status != "building")
            throw new InvalidOperationException("Historical job dependencies no longer match its building dataset.");
    }

    private Task AdmissionAsync(CancellationToken token) => db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(186872682, 2)", token);
    private Task<HistoricalDatasetJobRecord?> LockJobAsync(long id, CancellationToken token) =>
        db.HistoricalDatasetJobs.FromSqlInterpolated($"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={id} FOR UPDATE")
            .AsNoTracking().SingleOrDefaultAsync(token);
    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Historical processors own their transactions.");
    }
}
