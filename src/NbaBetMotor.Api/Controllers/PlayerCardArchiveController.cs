using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.PlayerCards.Generation;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/player-cards")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PlayerCardArchiveController(IPlayerCardArchiveService archive) : ControllerBase
{
    [HttpGet("archive-options")]
    public async Task<IActionResult> Options(CancellationToken token) => Ok(await archive.GetOptionsAsync(token));
}
