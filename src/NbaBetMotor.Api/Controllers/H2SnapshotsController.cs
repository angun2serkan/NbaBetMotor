using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/snapshots")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2SnapshotsController(IH2SnapshotService snapshots) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(H2SnapshotRequest request, CancellationToken ct)
    {
        var job = await snapshots.StartAsync(request, ct);
        return AcceptedAtAction(nameof(Get), new { id = job.Id }, job);
    }

    [HttpGet("latest")]
    public async Task<IActionResult> Latest(CancellationToken ct) => Ok(await snapshots.LatestAsync(ct));
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await snapshots.GetAsync(id, ct));
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await snapshots.CancelAsync(id, ct));
    [HttpGet("{id:guid}/games")]
    public async Task<IActionResult> Games(Guid id, int? seasonEndYear = null, int page = 1, int pageSize = 25, CancellationToken ct = default)
        => Ok(await snapshots.GamesAsync(id, seasonEndYear, page, pageSize, ct));
    [HttpGet("{id:guid}/games/{gameId:long}")]
    public async Task<IActionResult> Game(Guid id, long gameId, CancellationToken ct)
        => Ok(await snapshots.DetailAsync(id, gameId, null, ct));
    [HttpGet("{id:guid}/games/{gameId:long}/players/{playerId:long}")]
    public async Task<IActionResult> Player(Guid id, long gameId, long playerId, CancellationToken ct)
        => Ok(await snapshots.DetailAsync(id, gameId, playerId, ct));
}
