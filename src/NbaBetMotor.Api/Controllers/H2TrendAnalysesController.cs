using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/trend-analyses")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2TrendAnalysesController(IH2TrendAnalysisService analyses) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(H2TrendRequest request, CancellationToken ct)
    {
        var job = await analyses.StartAsync(request, ct);
        return AcceptedAtAction(nameof(Get), new { id = job.Id }, job);
    }

    [HttpGet("latest")]
    public async Task<IActionResult> Latest(CancellationToken ct) => Ok(await analyses.LatestAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await analyses.GetAsync(id, ct));

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await analyses.CancelAsync(id, ct));

    [HttpGet("{id:guid}/teams")]
    public async Task<IActionResult> Teams(Guid id, int seasonEndYear, CancellationToken ct) =>
        Ok(await analyses.TeamsAsync(id, seasonEndYear, ct));

    [HttpGet("{id:guid}/games")]
    public async Task<IActionResult> Games(Guid id, int seasonEndYear, long? teamSeasonId, int page = 1, int pageSize = 25, CancellationToken ct = default) =>
        Ok(await analyses.GamesAsync(id, seasonEndYear, teamSeasonId, page, pageSize, ct));

    [HttpGet("{id:guid}/games/{gameId:long}")]
    public async Task<IActionResult> Game(Guid id, long gameId, CancellationToken ct) =>
        Ok(await analyses.DetailAsync(id, gameId, null, ct));

    [HttpGet("{id:guid}/games/{gameId:long}/players/{playerId:long}")]
    public async Task<IActionResult> Player(Guid id, long gameId, long playerId, CancellationToken ct) =>
        Ok(await analyses.DetailAsync(id, gameId, playerId, ct));
}
