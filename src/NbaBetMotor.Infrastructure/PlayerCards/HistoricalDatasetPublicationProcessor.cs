using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Retries atomic publication of the oldest prepared result without recalculating its features.</summary>
public sealed class HistoricalDatasetPublicationProcessor(NbaDbContext db, IHistoricalDatasetPublicationService publication)
    : IHistoricalDatasetPublicationProcessor
{
    public async Task<long?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var jobId = await db.HistoricalDatasetJobs.AsNoTracking().Where(j => j.Status == "prepared")
            .OrderBy(j => j.JobId).Select(j => (long?)j.JobId).FirstOrDefaultAsync(cancellationToken);
        if (!jobId.HasValue) return null;
        // The service locks the owner and dataset and makes concurrent/repeated finalization idempotent.
        await publication.PublishAsync(jobId.Value, cancellationToken);
        return jobId;
    }
}
