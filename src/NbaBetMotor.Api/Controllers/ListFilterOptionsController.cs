using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Listing;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ListFilterOptionsController(IListFilterOptionsQueryService options) : ControllerBase
{
    [HttpGet("box-scores/filter-options")]
    public async Task<IActionResult> BoxScoreOptions([FromQuery] int? seasonEndYear = null, CancellationToken cancellationToken = default) =>
        Ok(await options.GetBoxScoreOptionsAsync(seasonEndYear, cancellationToken));

    [HttpGet("data-reviews/filter-options")]
    public async Task<IActionResult> ReviewOptions([FromQuery] int? seasonEndYear = null, CancellationToken cancellationToken = default) =>
        Ok(await options.GetReviewOptionsAsync(seasonEndYear, cancellationToken));
}
