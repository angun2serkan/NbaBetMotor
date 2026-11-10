using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/second-half-minutes/runs")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SecondHalfMinutesRunsController(ISecondHalfMinutesRuns runs) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(SecondHalfMinutesRunSummary), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Create(CreateSecondHalfMinutesRunRequest request, CancellationToken cancellationToken)
    {
        if (request.SeasonEndYear != SecondHalfMinutesPilot.SeasonEndYear || request.DatasetId != SecondHalfMinutesPilot.DatasetId)
            throw new ArgumentException("Süre modeli koşuları yalnız sabit 2023–24 pilot veri setini kullanabilir.", nameof(request));
        if (request.ExpectedManifestHash != SecondHalfMinutesPilot.ManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "İstenen manifest pilot veri setiyle eşleşmiyor.");

        var result = await runs.CreateAsync(request, cancellationToken);
        return AcceptedAtAction(nameof(Run), new { runId = result.RunId }, result);
    }

    [HttpGet]
    public Task<SecondHalfMinutesRunPage> List([FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) => runs.ListAsync(page, pageSize, cancellationToken);

    [HttpGet("{runId:guid}")]
    public Task<SecondHalfMinutesRunSummary> Run(Guid runId, CancellationToken cancellationToken) =>
        runs.ReadAsync(runId, cancellationToken);

    [HttpGet("{runId:guid}/games")]
    public Task<SecondHalfMinutesRunGamePage> Games(Guid runId, [FromQuery] int page = 1, [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default) => runs.ListGamesAsync(runId, page, pageSize, cancellationToken);

    [HttpGet("{runId:guid}/games/{gameId:long}")]
    public Task<SecondHalfMinutesRunGameDetail> Game(Guid runId, long gameId, CancellationToken cancellationToken,
        [FromQuery] int? scoreRevision = null) => runs.ReadGameAsync(runId, gameId, scoreRevision, cancellationToken);

    [HttpPost("{runId:guid}/cancel")]
    public Task<SecondHalfMinutesRunSummary> Cancel(Guid runId, CancellationToken cancellationToken) =>
        runs.CancelAsync(runId, cancellationToken);

    [HttpPost("{runId:guid}/retry")]
    [ProducesResponseType(typeof(SecondHalfMinutesRunSummary), StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Retry(Guid runId, CancellationToken cancellationToken)
    {
        var result = await runs.RetryAsync(runId, cancellationToken);
        return AcceptedAtAction(nameof(Run), new { runId = result.RunId }, result);
    }

    [HttpPost("{runId:guid}/games/{gameId:long}/rescore")]
    public Task<SecondHalfMinutesRunGameDetail> Rescore(Guid runId, long gameId, CancellationToken cancellationToken) =>
        runs.RescoreAsync(runId, gameId, cancellationToken);
}
