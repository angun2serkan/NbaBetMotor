using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Api.Services;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/scraping/active-run")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ScrapeActivityController(ScrapeJobCoordinator jobs) : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        if (!jobs.IsReady) return Problem(statusCode: 503, title: "Scrape worker unavailable",
            detail: "The backend is initializing or stopping. Try again shortly.");
        return Ok(new { Run = jobs.GetActiveRun() });
    }
}
