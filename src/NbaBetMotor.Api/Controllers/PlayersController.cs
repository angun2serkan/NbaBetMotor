using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Players;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/players")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PlayersController(IPlayerQueryService players) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PlayerListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] string? search = null, [FromQuery] int? seasonEndYear = null,
        [FromQuery] long? teamSeasonId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) =>
        Ok(await players.ListAsync(new(search, seasonEndYear, teamSeasonId, page, pageSize), cancellationToken));

    [HttpGet("{playerId:long}/seasons/{seasonEndYear:int}")]
    [ProducesResponseType(typeof(PlayerSeasonResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSeason(long playerId, int seasonEndYear, [FromQuery] long? teamSeasonId = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 10, CancellationToken cancellationToken = default) =>
        Ok(await players.GetSeasonAsync(playerId, seasonEndYear, new(teamSeasonId, page, pageSize), cancellationToken));
}
