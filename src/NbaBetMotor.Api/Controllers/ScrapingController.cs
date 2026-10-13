using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.Abstractions.DataAccess;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/scraping/runs")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ScrapingController(
    ScrapeJobCoordinator jobs, IScrapeRunRepository runs, ISourceSnapshotRepository snapshots) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(ScrapeAcceptedResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Start(StartScrapeRequest request, CancellationToken cancellationToken)
    {
        var result = await jobs.EnqueueAsync(request.ToScrapeRequest(), cancellationToken);
        return AcceptedAtAction(nameof(Get), new { runId = result.RunId }, result);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ScrapeRunResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] int limit = 25, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 200)
            return Problem(statusCode: 400, title: "Invalid limit", detail: "Limit must be between 1 and 200.");
        var result = await runs.GetRecentAsync(limit, cancellationToken);
        return Ok(result.Select(jobs.Describe).ToArray());
    }

    [HttpGet("{runId:long}")]
    [ProducesResponseType(typeof(ScrapeRunDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(long runId, CancellationToken cancellationToken)
    {
        var run = await runs.GetByIdAsync(runId, cancellationToken);
        if (run is null) return Problem(statusCode: 404, title: "Scrape run not found");
        var sources = await snapshots.GetByRunAsync(runId, cancellationToken);
        return Ok(new ScrapeRunDetailResponse(jobs.Describe(run), sources.Select(SourceSnapshotResponse.From).ToArray()));
    }

    [HttpPost("{runId:long}/cancel")]
    [ProducesResponseType(typeof(ScrapeRunResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(long runId, CancellationToken cancellationToken)
    {
        var run = await runs.GetByIdAsync(runId, cancellationToken);
        if (run is null) return Problem(statusCode: 404, title: "Scrape run not found");
        if (!jobs.RequestCancellation(runId))
            return Problem(statusCode: 409, title: "This run cannot be cancelled",
                detail: "The run has finished or is already saving its final state.");
        return AcceptedAtAction(nameof(Get), new { runId }, jobs.Describe(run));
    }
}
