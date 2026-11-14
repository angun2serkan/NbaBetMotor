using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/h2-minutes/deviation-analyses")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class H2DeviationAnalysesController(IH2DeviationAnalysisService analyses) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Start(H2DeviationRequest request, CancellationToken ct)
    {
        var job = await analyses.StartAsync(request, ct);
        return AcceptedAtAction(nameof(Get), new { id = job.Id }, job);
    }

    [HttpGet("latest")]
    public async Task<IActionResult> Latest(CancellationToken ct) => Ok(await analyses.LatestAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await analyses.GetAsync(id, ct));

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await analyses.CancelAsync(id, ct));
}
