using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Ablation;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/ablations")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2AblationsController(H2AblationStore ablations) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page = 1, int pageSize = 6, CancellationToken token = default) =>
        Ok(await ablations.ListAsync(page, pageSize, token));

    [HttpGet("progress")]
    public async Task<IActionResult> Progress(CancellationToken token) => Ok(await ablations.ProgressAsync(token));

    [HttpGet("{id:guid}/slice")]
    public async Task<IActionResult> Slice(Guid id, int season = 0, string group = "all", CancellationToken token = default) =>
        Ok(await ablations.SliceAsync(id, season, group, token));
}
