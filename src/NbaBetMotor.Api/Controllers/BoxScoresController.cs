using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/box-scores")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BoxScoresController(IBoxScoreListQueryService boxScores) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(BoxScoreListPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] BoxScoreListFilter filter, CancellationToken cancellationToken) =>
        Ok(await boxScores.ListAsync(filter, cancellationToken));
}
