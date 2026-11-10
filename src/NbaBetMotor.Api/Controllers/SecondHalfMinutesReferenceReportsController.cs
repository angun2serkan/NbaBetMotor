using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/second-half-minutes/reference-report")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SecondHalfMinutesReferenceReportsController(ISecondHalfMinutesReferenceReports reports) : ControllerBase
{
    [HttpGet]
    public SecondHalfMinutesReferenceReport Published([FromQuery] string? version) => reports.ReadPublished(version);

    [HttpGet("/api/models/second-half-minutes/runs/{runId:guid}/reference-report")]
    public Task<SecondHalfMinutesReferenceRunReport> Run(Guid runId, CancellationToken token) => reports.ReadRunAsync(runId, token);

    [HttpPost("weight-selection")]
    public Task<SecondHalfMinutesReferenceWeightSelection> Select(SelectSecondHalfMinutesReferenceWeight request, CancellationToken token) =>
        reports.SelectAsync(request, token);

    [HttpPost("preview")]
    public Task<SecondHalfMinutesReferenceReport> Preview(BuildSecondHalfMinutesReferenceReport request, CancellationToken token) =>
        reports.BuildAsync(request, token);
}
