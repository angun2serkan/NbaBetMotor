using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Reviews;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/data-reviews")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DataReviewsController(IDataReviewService reviews) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ReviewFilter filter, CancellationToken ct) => Ok(await reviews.ListAsync(filter, ct));
    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct) => Ok(await reviews.GetAsync(id, ct));
    [HttpPut("{id:long}/draft")]
    public async Task<IActionResult> Draft(long id, [FromBody] ReviewRequest request, CancellationToken ct)
    { await reviews.SaveDraftAsync(id, request, ct); return Ok(await reviews.GetAsync(id, ct)); }
    [HttpPost("{id:long}/reset")]
    public async Task<IActionResult> Reset(long id, [FromBody] ResetReviewRequest request, CancellationToken ct)
    { await reviews.ResetDraftAsync(id, request.Version, ct); return Ok(await reviews.GetAsync(id, ct)); }
    [HttpPost("{id:long}/approve")]
    public async Task<IActionResult> Approve(long id, [FromBody] ReviewRequest request, CancellationToken ct)
    { await reviews.ApproveAsync(id, request, ct); return Ok(await reviews.GetAsync(id, ct)); }
    [HttpPost("{id:long}/reopen")]
    public async Task<IActionResult> Reopen(long id, [FromBody] ReopenReviewRequest request, CancellationToken ct)
    { var next = await reviews.ReopenAsync(id, request.Version, ct); return Ok(await reviews.GetAsync(next, ct)); }
}
public sealed record ReopenReviewRequest(int Version);

public sealed record ResetReviewRequest(int Version);
