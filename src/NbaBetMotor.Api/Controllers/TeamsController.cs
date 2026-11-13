using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Teams;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/teams")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class TeamsController(ITeamQueryService teams) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TeamListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        Ok(await teams.ListAsync(cancellationToken));

    [HttpGet("{franchiseId:long}/seasons/{seasonEndYear:int}")]
    [ProducesResponseType(typeof(TeamSeasonResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSeason(long franchiseId, int seasonEndYear,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 5, CancellationToken cancellationToken = default)
    {
        if (franchiseId <= 0 || seasonEndYear is < 1947 or > 9999
            || page is < 1 or > 1000000 || pageSize is < 1 or > 100)
            return Problem(statusCode: 400, title: "Invalid team season or pagination",
                detail: "Geçerli takım, sezon, sayfa ve sayfa büyüklüğü değerleri gönderin.");
        return Ok(await teams.GetSeasonAsync(franchiseId, seasonEndYear, new(page, pageSize), cancellationToken));
    }

    [HttpGet("{franchiseId:long}/seasons/{seasonEndYear:int}/summary")]
    [ProducesResponseType(typeof(TeamSeasonSummaryResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSeasonSummary(long franchiseId, int seasonEndYear, CancellationToken cancellationToken) =>
        Ok(await teams.GetSeasonSummaryAsync(franchiseId, seasonEndYear, cancellationToken));

    [HttpGet("{franchiseId:long}/seasons/{seasonEndYear:int}/games")]
    [ProducesResponseType(typeof(TeamGameListPage), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSeasonGames(long franchiseId, int seasonEndYear,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 5, CancellationToken cancellationToken = default) =>
        Ok(await teams.GetSeasonGamesAsync(franchiseId, seasonEndYear, new(page, pageSize), cancellationToken));
}
