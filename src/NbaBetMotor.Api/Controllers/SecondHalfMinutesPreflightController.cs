using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/second-half-minutes/preflight")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SecondHalfMinutesPreflightController(ISecondHalfMinutesPreflight preflight) : ControllerBase
{
    [HttpGet]
    public Task<SecondHalfMinutesPreflightReport> Get(CancellationToken cancellationToken) =>
        preflight.ReadAsync(cancellationToken);
}
