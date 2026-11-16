using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Infrastructure.H2Comparison;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/comparisons")]
[ResponseCache(Duration=0,Location=ResponseCacheLocation.None,NoStore=true)]
public sealed class H2ComparisonsController(ComparisonStore store) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(int page=1,int pageSize=25,string? scope=null,CancellationToken ct=default) =>
        Ok(await store.List(page,pageSize,ct,scope));
    [HttpPost]
    public async Task<IActionResult> Start(ComparisonRequest request,CancellationToken ct) => Accepted(await store.Start(request,ct));
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id,CancellationToken ct) => Ok(await store.Get(id,ct));
    [HttpPost("{id:guid}/resume")]
    public async Task<IActionResult> Resume(Guid id,CancellationToken ct) => Accepted(await store.Resume(id,ct));
    [HttpGet("{id:guid}/summary")]
    public async Task<IActionResult> Summary(Guid id,[FromQuery] ComparisonFilter filter,CancellationToken ct) => Ok(await store.Summary(id,filter,ct));
    [HttpGet("{id:guid}/breakdown")]
    public async Task<IActionResult> Breakdown(Guid id,[FromQuery] ComparisonFilter filter,CancellationToken ct) => Ok(await store.Breakdown(id,filter,ct));
    [HttpGet("{id:guid}/players")]
    public async Task<IActionResult> Players(Guid id,[FromQuery] ComparisonFilter filter,int page=1,int pageSize=20,string? search=null,string? underModel=null,CancellationToken ct=default) =>
        Ok(await store.Players(id,filter,page,pageSize,search,ct,underModel));
}
