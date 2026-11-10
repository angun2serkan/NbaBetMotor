using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/second-half-minutes")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SecondHalfMinutesPreflightController(ISecondHalfMinutesPreflight preflight,
    ISecondHalfMinutesCardReader cards, ISecondHalfMinutesHalftimeReader halftime,
    ISecondHalfMinutesActualsReader actuals, ISecondHalfMinutesReplay replay, ISecondHalfMinutesBaselines baselines) : ControllerBase
{
    [HttpGet("preflight")]
    public Task<SecondHalfMinutesPreflightReport> Get(CancellationToken cancellationToken,
        [FromQuery] int seasonEndYear = SecondHalfMinutesPilot.SeasonEndYear) => preflight.ReadAsync(seasonEndYear, cancellationToken);

    [HttpGet("games/{gameId:long}/cards")]
    public Task<SecondHalfMinutesGameCards> Cards(long gameId, [FromQuery] long[] playerIds,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        ValidatePilotManifest(expectedManifestHash);
        return cards.ReadAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, playerIds, cancellationToken);
    }

    [HttpGet("games/{gameId:long}/halftime-input")]
    public Task<SecondHalfMinutesHalftimeInput> HalftimeInput(long gameId,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        ValidatePilotManifest(expectedManifestHash);
        return halftime.ReadAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, cancellationToken);
    }

    [HttpGet("games/{gameId:long}/actuals")]
    public Task<SecondHalfMinutesActuals> Actuals(long gameId,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        ValidatePilotManifest(expectedManifestHash);
        return actuals.ReadAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, cancellationToken);
    }

    [HttpGet("games/{gameId:long}/replay/prediction")]
    public Task<SecondHalfMinutesReplayPrediction> ReplayPrediction(long gameId,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        ValidatePilotManifest(expectedManifestHash);
        return replay.CaptureAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, cancellationToken);
    }

    [HttpGet("games/{gameId:long}/replay")]
    public Task<SecondHalfMinutesReplayResult> Replay(long gameId,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        ValidatePilotManifest(expectedManifestHash);
        return replay.RunAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, cancellationToken);
    }

    [HttpGet("games/{gameId:long}/baselines")]
    public Task<SecondHalfMinutesBaselinesResult> Baselines(long gameId,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken,
        [FromQuery] decimal b2FirstHalfWeight = ISecondHalfMinutesBaselines.DefaultB2FirstHalfWeight)
    {
        ValidatePilotManifest(expectedManifestHash);
        return baselines.RunAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, b2FirstHalfWeight, cancellationToken);
    }

    private static void ValidatePilotManifest(string expectedManifestHash)
    {
        if (expectedManifestHash.Length != 64 || expectedManifestHash.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new ArgumentException("Geçersiz manifest hash'i.", nameof(expectedManifestHash));
        if (expectedManifestHash != SecondHalfMinutesPilot.ManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "İstenen manifest pilot veri setiyle eşleşmiyor.");
    }
}
