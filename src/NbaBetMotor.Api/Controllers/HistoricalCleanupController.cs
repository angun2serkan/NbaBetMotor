using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards/historical-jobs")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HistoricalCleanupController(IHistoricalDatasetCleanupService cleanup) : ControllerBase
{
    [HttpGet("{jobId:long}/cleanup-preview")]
    public async Task<IActionResult> Preview(long jobId, CancellationToken token) =>
        Ok(await cleanup.PreviewAsync(jobId, token));

    [HttpPost("{jobId:long}/cleanup")]
    public async Task<IActionResult> Delete(long jobId, DeleteHistoricalDatasetRequest request, CancellationToken token)
    {
        try
        {
            var accepted = await cleanup.EnqueueAsync(jobId, request, token);
            return accepted.Job is { } job
                ? Accepted($"/api/player-cards/historical-cleanups/{job.CleanupId}", job)
                : Ok(accepted.Receipt);
        }
        catch (HistoricalCleanupConflictException exception)
        { return Conflict(new ProblemDetails { Title = "Tarihsel temizleme kapsamı değişti", Detail = exception.Message, Status = 409 }); }
    }
}

[ApiController]
[Route("api/player-cards/historical-cleanups")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HistoricalCleanupJobsController(IHistoricalDatasetCleanupService cleanup) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int? seasonEndYear, long? datasetId, string? status, int limit = 100,
        CancellationToken token = default) => Ok(await cleanup.ListAsync(seasonEndYear, datasetId, status, limit, token));

    [HttpGet("{cleanupId:guid}")]
    public async Task<IActionResult> Get(Guid cleanupId, CancellationToken token) => Ok(await cleanup.GetAsync(cleanupId, token));

    [HttpGet("by-request-key")]
    public async Task<IActionResult> Find([FromQuery] string key, CancellationToken token)
    {
        var result = await cleanup.FindByRequestKeyAsync(key, token);
        return result.Job is { } job ? Ok(job) : Ok(result.Receipt);
    }

    [HttpPost("{cleanupId:guid}/pause")]
    public async Task<IActionResult> Pause(Guid cleanupId, CancellationToken token) => Ok(await cleanup.ControlAsync(cleanupId, "pause", token));

    [HttpPost("{cleanupId:guid}/resume")]
    public async Task<IActionResult> Resume(Guid cleanupId, CancellationToken token) => Ok(await cleanup.ControlAsync(cleanupId, "resume", token));

    [HttpPost("{cleanupId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid cleanupId, CancellationToken token) => Ok(await cleanup.ControlAsync(cleanupId, "cancel", token));
}
