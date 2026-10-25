using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/source-imports")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SourceImportsController(INbaSourceImportService imports) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] SourceImportFilter filter, CancellationToken cancellationToken) =>
        Ok(await imports.ListAsync(filter, cancellationToken));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken)
    {
        var result = await imports.GetAsync(id, cancellationToken);
        return result is null ? Problem(statusCode: 404, title: "Source import not found") : Ok(result);
    }

    [HttpPost("{id:long}/resolve")]
    public async Task<IActionResult> Resolve(long id, ResolveSourceImportRequest request, CancellationToken cancellationToken) =>
        Ok(await imports.ResolveAsync(id, request, cancellationToken));

    [HttpGet("/api/games/{gameId:long}/sources")]
    public async Task<IActionResult> GameSources(long gameId, CancellationToken cancellationToken) =>
        Ok(await imports.GetByGameAsync(gameId, cancellationToken));
}
