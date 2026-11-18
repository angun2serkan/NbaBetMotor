using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Usage;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/usage")]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class H2UsageController(H2UsageStore usage) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page=1,int pageSize=6,CancellationToken token=default) =>
        Ok(await usage.ListAsync(page,pageSize,token));

    [HttpGet("progress")]
    public async Task<IActionResult> Progress(CancellationToken token) => Ok(await usage.ProgressAsync(token));

    [HttpGet("{id:guid}/options")]
    public async Task<IActionResult> Options(Guid id,CancellationToken token) => Ok(await usage.OptionsAsync(id,token));

    [HttpGet("{id:guid}/metrics")]
    public async Task<IActionResult> Metrics(Guid id,[FromQuery] UsageFilter filter,CancellationToken token) =>
        Ok(await usage.MetricsAsync(id,filter,token));

    [HttpGet("{id:guid}/players")]
    public async Task<IActionResult> Players(Guid id,[FromQuery] UsageFilter filter,int page=1,int pageSize=25,
        CancellationToken token=default) => Ok(await usage.PlayersAsync(id,filter,page,pageSize,token));
}
