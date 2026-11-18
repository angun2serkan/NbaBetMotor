using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Tuning;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/tunings")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2TuningsController(H2TuningStore tunings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page = 1, int pageSize = 6, CancellationToken token = default) =>
        Ok(await tunings.ListAsync(page, pageSize, token));

    [HttpGet("progress")]
    public async Task<IActionResult> Progress(CancellationToken token) => Ok(await tunings.ProgressAsync(token));

    [HttpGet("{id:guid}/slice")]
    public async Task<IActionResult> Slice(Guid id, int season = 0, string group = "all", CancellationToken token = default) =>
        Ok(await tunings.SliceAsync(id, season, group, token));

    [HttpGet("{id:guid}/selections")]
    public async Task<IActionResult> Selections(Guid id, string? key = null, int season = 0, int page = 1, int pageSize = 25,
        CancellationToken token = default) => Ok(await tunings.SelectionsAsync(id, key, season, page, pageSize, token));
}
