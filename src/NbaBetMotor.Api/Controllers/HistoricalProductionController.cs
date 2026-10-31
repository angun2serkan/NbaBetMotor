using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HistoricalProductionController(IHistoricalDatasetQueue frozen,
    IHistoricalDatasetProductionQueue production, IHistoricalReadQueryService reads, DailyCardJobWorker worker) : ControllerBase
{
    [HttpPost("historical-jobs")]
    [ProducesResponseType(typeof(HistoricalJobReadInfo), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Start(EnqueueHistoricalDatasetRequest request, CancellationToken token)
    {
        RequireWorker();
        var job = await frozen.EnqueueAsync(request, token);
        return await AcceptedJobAsync(job.JobId, token);
    }

    [HttpPost("historical-jobs/refresh-source")]
    [ProducesResponseType(typeof(HistoricalJobReadInfo), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RefreshSource(RefreshHistoricalSourceRequest request, CancellationToken token)
    {
        RequireWorker();
        var id = await production.EnqueueCaptureAsync(request, token);
        return await AcceptedJobAsync(id, token);
    }

    [HttpPost("historical-jobs/{jobId:long}/cancel")]
    [ProducesResponseType(typeof(HistoricalJobReadInfo), StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(long jobId, CancellationToken token)
    {
        var id = await production.CancelRequestAsync(jobId, token);
        return Ok(await reads.GetJobAsync(id, token));
    }

    [HttpPost("historical-jobs/{jobId:long}/retry")]
    [ProducesResponseType(typeof(HistoricalJobReadInfo), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Retry(long jobId, RetryHistoricalDatasetRequest request, CancellationToken token)
    {
        RequireWorker();
        var id = await production.RetryRequestAsync(jobId, request, token);
        return await AcceptedJobAsync(id, token);
    }

    private void RequireWorker()
    {
        if (!worker.IsReady) throw new DailyCardWorkerUnavailableException();
    }

    private async Task<IActionResult> AcceptedJobAsync(long jobId, CancellationToken token) =>
        AcceptedAtAction(nameof(HistoricalPlayerCardsController.Job), "HistoricalPlayerCards", new { jobId },
            await reads.GetJobAsync(jobId, token));
}
