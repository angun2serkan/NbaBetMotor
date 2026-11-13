using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/depth-charts")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DepthChartsController(IDepthChartService charts, IDepthChartJobRunner jobs,
    IEspnDepthIdentityReviewService? identities = null) : ControllerBase
{
    [HttpGet("coverage")]
    public async Task<IActionResult> Coverage(CancellationToken cancellationToken) =>
        Ok(await charts.GetCoverageAsync(cancellationToken));

    [HttpGet]
    public async Task<IActionResult> Teams([FromQuery] short? seasonEndYear = null, [FromQuery] string? team = null,
        [FromQuery] string? state = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) =>
        Ok(await charts.GetTeamsAsync(seasonEndYear, team, state, page, pageSize, cancellationToken));

    [HttpGet("teams/{teamSeasonId:long}")]
    public async Task<IActionResult> Chart(long teamSeasonId, CancellationToken cancellationToken)
    {
        var result = await charts.GetChartAsync(teamSeasonId, cancellationToken: cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Depth chart not found") : Ok(result);
    }

    [HttpGet("teams/{teamSeasonId:long}/versions")]
    public async Task<IActionResult> Versions(long teamSeasonId, CancellationToken cancellationToken)
    {
        var result = await charts.GetVersionsAsync(teamSeasonId, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Team season not found") : Ok(result);
    }

    [HttpGet("teams/{teamSeasonId:long}/versions/{versionId:long}")]
    public async Task<IActionResult> Version(long teamSeasonId, long versionId, CancellationToken cancellationToken)
    {
        var result = await charts.GetChartAsync(teamSeasonId, versionId, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Depth chart version not found") : Ok(result);
    }

    [HttpPost("runs")]
    public async Task<IActionResult> Start(StartDepthChartRequest request, CancellationToken cancellationToken)
    {
        var result = await jobs.StartAsync(request, cancellationToken);
        return AcceptedAtAction(nameof(Run), new { runId = result.RunId }, result);
    }

    [HttpGet("runs")]
    public async Task<IActionResult> Runs([FromQuery] int limit = 25, CancellationToken cancellationToken = default) =>
        Ok((await charts.GetRunsAsync(limit, cancellationToken)).Select(Describe).ToArray());

    [HttpGet("runs/{runId:long}")]
    public async Task<IActionResult> Run(long runId, CancellationToken cancellationToken)
    {
        var result = await charts.GetRunAsync(runId, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Depth-chart run not found") : Ok(Describe(result));
    }

    [HttpGet("runs/summaries")]
    public async Task<IActionResult> RunSummaries([FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        var result = await charts.GetRunSummariesAsync(page, pageSize, cancellationToken);
        return Ok(result with { Items = result.Items.Select(Describe).ToArray() });
    }

    [HttpGet("runs/{runId:long}/status")]
    public async Task<IActionResult> RunStatus(long runId, CancellationToken cancellationToken)
    {
        var result = await charts.GetRunStatusAsync(runId, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Depth-chart run not found") : Ok(Describe(result));
    }

    [HttpGet("runs/{runId:long}/teams")]
    public async Task<IActionResult> RunTeams(long runId, [FromQuery] string group = "unsaved", [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var result = await charts.GetRunTeamsAsync(runId, group, page, pageSize, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Depth-chart run not found") : Ok(result);
    }

    [HttpPost("runs/{runId:long}/retry")]
    public async Task<IActionResult> Retry(long runId, RetryDepthChartRequest request, CancellationToken cancellationToken)
    {
        var result = await jobs.RetryAsync(runId, request, cancellationToken);
        return AcceptedAtAction(nameof(Run), new { runId = result.RunId }, result);
    }

    [HttpGet("runs/{runId:long}/identities")]
    public async Task<IActionResult> Identities(long runId, CancellationToken cancellationToken) =>
        Ok(await (identities ?? throw new InvalidOperationException("ESPN identity review is not configured.")).GetAsync(runId, cancellationToken));

    [HttpPost("runs/{runId:long}/teams/{teamSeasonId:long}/identities")]
    public async Task<IActionResult> BindIdentities(long runId, long teamSeasonId, BindEspnDepthIdentitiesRequest request,
        CancellationToken cancellationToken) =>
        Ok(await (identities ?? throw new InvalidOperationException("ESPN identity review is not configured.")).BindAsync(runId, teamSeasonId, request, cancellationToken));

    [HttpPost("runs/{runId:long}/cancel")]
    public async Task<IActionResult> Cancel(long runId, CancellationToken cancellationToken)
    {
        var run = await charts.GetRunAsync(runId, cancellationToken);
        if (run is null) return Problem(statusCode: 404, title: "Depth-chart run not found");
        if (!jobs.Cancel(runId)) return Problem(statusCode: 409, title: "This run cannot be cancelled",
            detail: "The run has finished or is already saving its final state.");
        return AcceptedAtAction(nameof(Run), new { runId }, Describe(run));
    }

    private DepthChartRunResponse Describe(DepthChartRunResponse run) => run with
    {
        Progress = run.Progress with { CanCancel = jobs.CanCancel(run.RunId), ExecutionState = jobs.GetExecutionState(run.RunId) }
    };
    private DepthChartRunSummaryResponse Describe(DepthChartRunSummaryResponse run) => run with
    {
        Progress = run.Progress with { CanCancel = jobs.CanCancel(run.RunId), ExecutionState = jobs.GetExecutionState(run.RunId) }
    };
}
