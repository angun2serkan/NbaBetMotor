using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalPlayerDatasetStore
{
    public Task<HistoricalDayWriteReceipt> WriteJobDayAsync(long jobId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken = default)
    {
        if (jobId <= 0) throw new ArgumentOutOfRangeException(nameof(jobId));
        ArgumentNullException.ThrowIfNull(day);
        return WriteAsync(async () =>
        {
            // Revocation, retry and writes all take this job lock before any dataset/day lock.
            var owner = await db.HistoricalDatasetJobs.FromSqlInterpolated(
                    $"SELECT * FROM ml.historical_dataset_jobs WHERE job_id={jobId} FOR UPDATE")
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                ?? throw new KeyNotFoundException("Historical preparation job was not found.");
            if (owner.Status != "running" || !owner.DatasetId.HasValue)
                throw new OperationCanceledException("The historical job no longer owns execution permission.", cancellationToken);
            if (owner.SourceId != day.SourceId || owner.ReferencePublicationId != day.ReferencePublicationId
                || day.AsOfDateExclusive < owner.FromDate || day.AsOfDateExclusive > owner.ToDate)
                throw new ArgumentException("Calculated day does not belong to the owning historical request.", nameof(day));
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('nbm.historical_job_id', {jobId.ToString(System.Globalization.CultureInfo.InvariantCulture)}, true)", cancellationToken);
            var receipt = await WriteDayCoreAsync(owner.DatasetId.Value, day, cancellationToken);
            var changed = await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE ml.historical_dataset_jobs SET last_completed_date=ml.historical_contiguous_checkpoint(dataset_id) WHERE job_id={jobId} AND status='running'", cancellationToken);
            if (changed != 1) throw new OperationCanceledException("Historical checkpoint permission was revoked.", cancellationToken);
            return receipt;
        }, cancellationToken);
    }
}
