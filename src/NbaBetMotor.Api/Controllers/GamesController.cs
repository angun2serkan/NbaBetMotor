using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/games")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class GamesController(IGameQueryService gameQueries) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<GameListResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] int seasonEndYear,
        [FromQuery] DateOnly? fromDate = null, [FromQuery] DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        if (seasonEndYear is < 1947 or > 9999 || fromDate > toDate)
            return Problem(statusCode: 400, title: "Invalid season or date range");
        var result = await gameQueries.GetBySeasonAsync(seasonEndYear, fromDate, toDate, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{gameId:long}")]
    [ProducesResponseType(typeof(GameDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(long gameId, [FromQuery] short scopeNo = 0,
        CancellationToken cancellationToken = default)
    {
        if (scopeNo < 0) return Problem(statusCode: 400, title: "Scope number must be nonnegative");
        var result = await gameQueries.GetByIdAsync(gameId, scopeNo, cancellationToken);
        return result.Detail is null
            ? Problem(statusCode: 404, title: result.NotFoundReason)
            : Ok(result.Detail);
    }
}
