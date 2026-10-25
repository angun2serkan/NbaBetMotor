using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/depth-charts/teams/{teamSeasonId:long}/layout")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DepthChartLayoutsController(IDepthChartLayoutService layouts) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(long teamSeasonId, CancellationToken cancellationToken) =>
        Ok(await layouts.GetAsync(teamSeasonId, cancellationToken));

    [HttpPut]
    public async Task<IActionResult> Save(long teamSeasonId, SaveDepthChartLayoutRequest request, CancellationToken cancellationToken) =>
        Ok(await layouts.SaveAsync(teamSeasonId, request, cancellationToken));

    [HttpPost("reset")]
    public async Task<IActionResult> Reset(long teamSeasonId, ResetDepthChartLayoutRequest request, CancellationToken cancellationToken) =>
        Ok(await layouts.ResetAsync(teamSeasonId, request, cancellationToken));
}
