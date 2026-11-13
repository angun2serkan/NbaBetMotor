using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.PlayerCards.Generation;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AnnualPlayerCardsController(IAnnualCardManagementService cards, DailyCardJobWorker worker) : ControllerBase
{
    [HttpGet("annual-options")]
    public async Task<IActionResult> Options(CancellationToken token) => Ok(await cards.GetOptionsAsync(token));

    [HttpGet("annual-jobs/preview")]
    public async Task<IActionResult> Preview([FromQuery] int seasonEndYear, CancellationToken token) =>
        Ok(await cards.PreviewAsync(seasonEndYear, token));

    [HttpPost("annual-jobs")]
    public async Task<IActionResult> Start(StartAnnualCardJobRequest request, CancellationToken token)
    {
        if (!worker.IsReady) throw new DailyCardWorkerUnavailableException();
        var result = await cards.StartAsync(request, token);
        return AcceptedAtAction(nameof(Job), new { jobId = result.JobId }, result);
    }

    [HttpGet("annual-jobs")]
    public async Task<IActionResult> Jobs([FromQuery] int limit = 25, CancellationToken token = default) =>
        Ok(await cards.GetJobsAsync(limit, token));

    [HttpGet("annual-jobs/{jobId:long}")]
    public async Task<IActionResult> Job(long jobId, CancellationToken token) => Ok(await cards.GetJobAsync(jobId, token));

    [HttpPost("annual-jobs/{jobId:long}/cancel")]
    public async Task<IActionResult> Cancel(long jobId, CancellationToken token) => Ok(await cards.CancelAsync(jobId, token));

    [HttpPost("annual-jobs/{jobId:long}/retry")]
    public async Task<IActionResult> Retry(long jobId, RetryAnnualCardJobRequest request, CancellationToken token)
    {
        if (!worker.IsReady) throw new DailyCardWorkerUnavailableException();
        var result = await cards.RetryAsync(jobId, request, token);
        return AcceptedAtAction(nameof(Job), new { jobId = result.JobId }, result);
    }

    [HttpGet("annual-batches")]
    public async Task<IActionResult> Batches([FromQuery] int seasonEndYear, [FromQuery] int limit = 50,
        CancellationToken token = default) => Ok(await cards.GetBatchesAsync(seasonEndYear, limit, token));

    [HttpGet("annual-batches/{publicationId:long}/players")]
    public async Task<IActionResult> Players(long publicationId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken token = default) => Ok(await cards.GetBatchPlayersAsync(publicationId, page, pageSize, token));

    [HttpGet("annual-publications")]
    public async Task<IActionResult> Publications([FromQuery] int seasonEndYear, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await cards.GetPublicationsAsync(seasonEndYear, page, pageSize, token));

    [HttpGet("annual-cards/{cardId:long}")]
    public async Task<IActionResult> Card(long cardId, CancellationToken token, [FromQuery] long? publicationId = null)
        => Ok(await cards.GetCardAsync(cardId, token, publicationId));
}
