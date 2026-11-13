using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.PlayerCards.Generation;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PlayerCardsController(IDailyCardManagementService cards, DailyCardJobWorker worker) : ControllerBase
{
    [HttpGet("daily-options")]
    public async Task<IActionResult> Options(CancellationToken token) => Ok(await cards.GetOptionsAsync(token));

    [HttpGet("daily-jobs/preview")]
    public async Task<IActionResult> Preview([FromQuery] int targetSeasonEndYear, [FromQuery] DateOnly fromDate,
        [FromQuery] DateOnly toDate, [FromQuery] long annualPublicationId, CancellationToken token) =>
        Ok(await cards.PreviewAsync(targetSeasonEndYear, fromDate, toDate, annualPublicationId, token));

    [HttpPost("daily-jobs")]
    public async Task<IActionResult> Start(StartDailyCardJobRequest request, CancellationToken token)
    {
        if (!worker.IsReady) throw new DailyCardWorkerUnavailableException();
        var result = await cards.StartAsync(request, token);
        return AcceptedAtAction(nameof(Job), new { jobId = result.JobId }, result);
    }

    [HttpGet("daily-jobs")]
    public async Task<IActionResult> Jobs([FromQuery] int limit = 25, CancellationToken token = default) =>
        Ok(await cards.GetJobsAsync(limit, token));

    [HttpGet("daily-jobs/{jobId:long}")]
    public async Task<IActionResult> Job(long jobId, CancellationToken token) => Ok(await cards.GetJobAsync(jobId, token));

    [HttpPost("daily-jobs/{jobId:long}/cancel")]
    public async Task<IActionResult> Cancel(long jobId, CancellationToken token) => Ok(await cards.CancelAsync(jobId, token));

    [HttpPost("daily-jobs/{jobId:long}/retry")]
    public async Task<IActionResult> Retry(long jobId, RetryDailyCardJobRequest request, CancellationToken token)
    {
        if (!worker.IsReady) throw new DailyCardWorkerUnavailableException();
        var result = await cards.RetryAsync(jobId, request, token);
        return AcceptedAtAction(nameof(Job), new { jobId = result.JobId }, result);
    }

    [HttpGet("daily-batches")]
    public async Task<IActionResult> Batches([FromQuery] int targetSeasonEndYear, [FromQuery] DateOnly? asOfDateExclusive = null,
        [FromQuery] int limit = 50, CancellationToken token = default) =>
        Ok(await cards.GetBatchesAsync(targetSeasonEndYear, asOfDateExclusive, limit, token));

    [HttpGet("daily-batches/{publicationId:long}/players")]
    public async Task<IActionResult> Players(long publicationId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default) => Ok(await cards.GetBatchPlayersAsync(publicationId, page, pageSize, token));

    [HttpGet("daily-publications")]
    public async Task<IActionResult> Publications([FromQuery] int targetSeasonEndYear,
        [FromQuery] DateOnly? asOfDateExclusive = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default) =>
        Ok(await cards.GetPublicationsAsync(targetSeasonEndYear, asOfDateExclusive, page, pageSize, token));

    [HttpGet("daily-states/{stateId:long}")]
    public async Task<IActionResult> State(long stateId, CancellationToken token, [FromQuery] long? publicationId = null)
        => Ok(await cards.GetStateAsync(stateId, token, publicationId));
}
