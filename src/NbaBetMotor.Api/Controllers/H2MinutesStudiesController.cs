using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2MinutesStudiesController(IH2MinutesStudyService studies, IH2DataInventoryService inventory) : ControllerBase
{
    [HttpGet("data-inventory")]
    public async Task<IActionResult> LatestInventory(CancellationToken token) => Ok(await inventory.LatestAsync(token));

    [HttpPost("data-inventory")]
    public async Task<IActionResult> CreateInventory(H2DataInventoryRequest request, CancellationToken token)
    {
        var report = await inventory.CreateAsync(request, token);
        return Created($"/api/reports/{report.Id}", report);
    }

    [HttpGet("options")]
    public IActionResult Options() => Ok(studies.Options());

    [HttpPost("test-definitions")]
    public async Task<IActionResult> Create(H2MinutesCreateDefinition request, CancellationToken token)
    {
        var definition = await studies.CreateDefinitionAsync(request, token);
        return CreatedAtAction(nameof(GetDefinition), new { id = definition.Id }, definition);
    }

    [HttpGet("test-definitions")]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await studies.ListDefinitionsAsync(page, pageSize, token));

    [HttpGet("test-definitions/{id:guid}")]
    public async Task<IActionResult> GetDefinition(Guid id, CancellationToken token) => Ok(await studies.GetDefinitionAsync(id, token));
}
