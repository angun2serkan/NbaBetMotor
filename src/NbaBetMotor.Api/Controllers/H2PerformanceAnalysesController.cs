using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/performance-analyses")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2PerformanceAnalysesController(IH2PerformanceAnalysisService analyses) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(H2PerformanceRequest request, CancellationToken ct)
    {
        var job = await analyses.StartAsync(request, ct);
        return AcceptedAtAction(nameof(Get), new { id = job.Id }, job);
    }

    [HttpGet("latest")]
    public async Task<IActionResult> Latest(CancellationToken ct) => Ok(await analyses.LatestAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await analyses.GetAsync(id, ct));

    [HttpGet("{id:guid}/players")]
    public async Task<IActionResult> Players(Guid id, int seasonEndYear, int page = 1, int pageSize = 20,
        string? search = null, CancellationToken ct = default) =>
        Ok(await analyses.PlayersAsync(id, seasonEndYear, page, pageSize, search, ct));

    [HttpGet("{id:guid}/seasons/{year:int}/games/{gameId:long}/players/{playerId:long}")]
    public async Task<IActionResult> Player(Guid id, int year, long gameId, long playerId, CancellationToken ct) =>
        Ok(await analyses.PlayerAsync(id, year, gameId, playerId, ct));

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await analyses.CancelAsync(id, ct));
}
