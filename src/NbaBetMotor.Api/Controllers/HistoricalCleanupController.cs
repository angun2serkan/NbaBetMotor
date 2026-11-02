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
        try { return Ok(await cleanup.DeleteAsync(jobId, request, token)); }
        catch (HistoricalCleanupConflictException exception)
        { return Conflict(new ProblemDetails { Title = "Tarihsel temizleme kapsamı değişti", Detail = exception.Message, Status = 409 }); }
    }
}
