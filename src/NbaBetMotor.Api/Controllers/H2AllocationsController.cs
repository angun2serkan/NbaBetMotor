using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Allocation;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/allocations")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2AllocationsController(H2AllocationStore allocations) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page = 1, int pageSize = 6, CancellationToken token = default) =>
        Ok(await allocations.ListAsync(page, pageSize, token));

    [HttpGet("{id:guid}/slice")]
    public async Task<IActionResult> Slice(Guid id, int season = 0, string group = "all", CancellationToken token = default) =>
        Ok(await allocations.SliceAsync(id, season, group, token));

    [HttpGet("{id:guid}/players")]
    public async Task<IActionResult> Players(Guid id, [FromQuery] AllocationPlayerFilter filter,
        int page = 1, int pageSize = 25, CancellationToken token = default) =>
        Ok(await allocations.PlayersAsync(id, filter, page, pageSize, token));

    [HttpGet("{id:guid}/players.csv")]
    public async Task PlayersCsv(Guid id, [FromQuery] AllocationPlayerFilter filter, CancellationToken token)
    {
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = $"attachment; filename=h2-r11-{id}.csv";
        await allocations.WriteCsvAsync(id, filter, Response.Body, token);
    }
}
