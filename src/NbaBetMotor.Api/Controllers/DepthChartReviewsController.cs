using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/depth-charts")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DepthChartReviewsController(IDepthChartReviewService reviews) : ControllerBase
{
    [HttpGet("reviews")]
    public async Task<IActionResult> List([FromQuery] short? seasonEndYear, CancellationToken cancellationToken) =>
        Ok(await reviews.GetSeasonAsync(seasonEndYear, cancellationToken));

    [HttpGet("teams/{teamSeasonId:long}/review")]
    public async Task<IActionResult> Get(long teamSeasonId, CancellationToken cancellationToken) =>
        Ok(await reviews.GetAsync(teamSeasonId, cancellationToken));

    [HttpPut("teams/{teamSeasonId:long}/review")]
    public async Task<IActionResult> Save(long teamSeasonId, SaveDepthChartReviewRequest request, CancellationToken cancellationToken) =>
        Ok(await reviews.SaveAsync(teamSeasonId, request, cancellationToken));
}
