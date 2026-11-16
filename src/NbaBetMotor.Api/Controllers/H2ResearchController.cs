using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Research;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/research")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2ResearchController(H2ResearchStore research) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page = 1, int pageSize = 6, CancellationToken token = default) =>
        Ok(await research.ListAsync(page, pageSize, token));

    [HttpGet("{id:guid}/slice")]
    public async Task<IActionResult> Slice(Guid id, string model = "ridge", int season = 0,
        string group = "all", CancellationToken token = default) =>
        Ok(await research.SliceAsync(id, model, season, group, token));
}
