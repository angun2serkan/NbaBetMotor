using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/scraping/runs")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ScrapingController(
    ScrapeJobCoordinator jobs, IScrapeRunRepository runs, ISourceSnapshotRepository snapshots,
    IScrapeRunGameRepository tracking, IScrapeTrackingService trackingService) : ControllerBase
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
        var responses = new List<ScrapeRunResponse>();
        foreach (var run in result) responses.Add(await jobs.DescribeAsync(run, tracking, cancellationToken));
        return Ok(responses);
    }

    [HttpGet("{runId:long}")]
    [ProducesResponseType(typeof(ScrapeRunDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(long runId, CancellationToken cancellationToken)
    {
        var run = await runs.GetByIdAsync(runId, cancellationToken);
        if (run is null || run.JobType != ScrapeJobTypes.BoxScores) return Problem(statusCode: 404, title: "Scrape run not found");
        var sources = await snapshots.GetByRunAsync(runId, cancellationToken);
        return Ok(new ScrapeRunDetailResponse(await jobs.DescribeAsync(run, tracking, cancellationToken), sources.Select(SourceSnapshotResponse.From).ToArray()));
    }

    [HttpGet("{runId:long}/games")]
    [ProducesResponseType(typeof(ScrapeGamePage), StatusCodes.Status200OK)]
    public async Task<IActionResult> Games(long runId, [FromQuery] string group = "saved",
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        if ((await runs.GetByIdAsync(runId, cancellationToken))?.JobType != ScrapeJobTypes.BoxScores)
            return Problem(statusCode: 404, title: "Scrape run not found");
        var result = await trackingService.GetGamesAsync(runId, group, page, pageSize, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Scrape run not found") : Ok(result);
    }

    [HttpPost("{runId:long}/retry")]
    [ProducesResponseType(typeof(ScrapeAcceptedResponse), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Retry(long runId, RetryScrapeRequest request, CancellationToken cancellationToken)
    {
        if ((await runs.GetByIdAsync(runId, cancellationToken))?.JobType != ScrapeJobTypes.BoxScores)
            return Problem(statusCode: 404, title: "Scrape run not found");
        var retry = await trackingService.CreateRetryAsync(runId, request.GameKey, cancellationToken);
        var result = await jobs.EnqueueAsync(retry, cancellationToken);
        return AcceptedAtAction(nameof(Get), new { runId = result.RunId }, result);
    }

    [HttpPost("{runId:long}/cancel")]
    [ProducesResponseType(typeof(ScrapeRunResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(long runId, CancellationToken cancellationToken)
    {
        var run = await runs.GetByIdAsync(runId, cancellationToken);
        if (run is null || run.JobType != ScrapeJobTypes.BoxScores) return Problem(statusCode: 404, title: "Scrape run not found");
        if (!jobs.RequestCancellation(runId))
            return Problem(statusCode: 409, title: "This run cannot be cancelled",
                detail: "The run has finished or is already saving its final state.");
        return AcceptedAtAction(nameof(Get), new { runId }, await jobs.DescribeAsync(run, tracking, cancellationToken));
    }
}
