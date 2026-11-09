using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/models/second-half-minutes")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SecondHalfMinutesPreflightController(ISecondHalfMinutesPreflight preflight,
    ISecondHalfMinutesCardReader cards) : ControllerBase
{
    [HttpGet("preflight")]
    public Task<SecondHalfMinutesPreflightReport> Get(CancellationToken cancellationToken) =>
        preflight.ReadAsync(cancellationToken);

    [HttpGet("games/{gameId:long}/cards")]
    public Task<SecondHalfMinutesGameCards> Cards(long gameId, [FromQuery] long[] playerIds,
        [FromQuery, BindRequired] string expectedManifestHash, CancellationToken cancellationToken)
    {
        if (expectedManifestHash.Length != 64 || expectedManifestHash.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new ArgumentException("Geçersiz manifest hash'i.", nameof(expectedManifestHash));
        if (expectedManifestHash != SecondHalfMinutesPilot.ManifestHash)
            throw new HistoricalReadConflictException("historical_manifest_mismatch", "İstenen manifest pilot veri setiyle eşleşmiyor.");

        return cards.ReadAsync(gameId, SecondHalfMinutesPilot.DatasetId, expectedManifestHash, playerIds, cancellationToken);
    }
}
