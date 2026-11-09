using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/halftime/bilyoner")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BilyonerBrowserPilotController(
    IHalftimeOddsService games, IBilyonerBrowserCaptureStore captures, IBilyonerAutomationStore automation,
    HalftimeScheduleHealth scheduleHealth, IConfiguration configuration, TimeProvider clock) : ControllerBase
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private static readonly HashSet<string> BrowserStatuses = new(StringComparer.Ordinal)
    {
        "waiting", "not-listed", "ambiguous", "league-unknown", "opening", "blocked", "detail-loading",
        "identity-mismatch", "watching", "second-half", "markets-unavailable", "halftime", "expired", "completed"
    };
    private bool Managed => configuration.GetValue<bool>("Bilyoner:Managed") && configuration["BilyonerPilot:Key"] is { Length: >= 32 };

    [HttpGet("control")]
    public async Task<IActionResult> GetControl([FromQuery] DateOnly? night, CancellationToken ct)
    {
        if (Managed && !IsLocal()) return ForbidLocal();
        if (night is { Year: < 1900 or > 9998 }) return BadRequest();
        return Ok(await ReadControlAsync(night ?? CurrentNight(), ct));
    }

    [HttpPut("control")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> SetControl(BilyonerControlRequest request, CancellationToken ct)
    {
        if (!IsLocal()) return ForbidLocal();
        if (!Managed) return Problem(statusCode: 409, detail: "Otomatik Bilyoner takibi bu API’de yapılandırılmamış.");
        if (request.Enabled is not { } enabled) return BadRequest();
        await automation.SetEnabledAsync(enabled, ct);
        return Ok(await ReadControlAsync(CurrentNight(), ct));
    }

    [HttpGet("work")]
    public async Task<IActionResult> GetWork(CancellationToken ct)
    {
        if (!IsAuthorized()) return Unauthorized();
        if (!Managed || !IsLocal()) return NotFound();
        var enabled = await automation.GetEnabledAsync(ct);
        return Ok(new { enabled, fixtures = enabled ? await automation.GetWorkAsync(clock.GetUtcNow(), ct) : [] });
    }

    [HttpPost("status")]
    [RequestSizeLimit(48 * 1024)]
    public async Task<IActionResult> ReportStatus(BilyonerStatusRequest request, CancellationToken ct)
    {
        if (!IsAuthorized()) return Unauthorized();
        if (!Managed || !IsLocal()) return NotFound();
        if (request.Jobs is not { Count: <= 60 } jobs) return BadRequest();

        var now = clock.GetUtcNow();
        var reports = new List<BilyonerBrowserJobReport>(jobs.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            if (job is null || !IsGameId(job.NbaGameId) || job.Status is not { } status || !BrowserStatuses.Contains(status)
                || !ids.Add(job.NbaGameId!) || job.Error is { Length: > 250 }
                || job.LastSnapshotAtUtc > now.AddMinutes(1) || job.LastSnapshotAtUtc < now.AddHours(-12))
                return BadRequest(new { message = "Tarayıcı maç durumu geçersiz." });
            reports.Add(job with { LastSnapshotAtUtc = job.LastSnapshotAtUtc?.ToUniversalTime() });
        }
        await automation.RecordHeartbeatAsync(reports, now, ct);
        return NoContent();
    }

    [HttpGet("fixtures")]
    public async Task<IActionResult> GetFixtures([FromQuery] DateOnly night, CancellationToken ct)
    {
        if (!IsAuthorized()) return Unauthorized();
        if (night.Year is < 1900 or > 9998) return BadRequest();

        var ids = BilyonerBrowserPilot.GetGameIds(configuration["BilyonerPilot:GameIds"]);
        var fixtures = await games.GetGamesAsync(LocalNoon(night), LocalNoon(night.AddDays(1)), ct);
        return Ok(fixtures.Where(game => ids.Contains(game.NbaGameId)).Select(game => new
        {
            game.NbaGameId, game.HomeTeam, game.AwayTeam, game.ScheduledStartAtUtc
        }));
    }

    [HttpPost("games/{nbaGameId}/observations")]
    [RequestSizeLimit(128 * 1024)]
    public async Task<IActionResult> Record(string nbaGameId, BilyonerBrowserBatch request, CancellationToken ct)
    {
        if (!IsAuthorized()) return Unauthorized();
        if (!IsGameId(nbaGameId) || (Managed ? !IsLocal()
            : !BilyonerBrowserPilot.GetGameIds(configuration["BilyonerPilot:GameIds"]).Contains(nbaGameId))) return NotFound();
        if (request.Observations is not { Count: > 0 and <= 20 } observations)
            return BadRequest(new { message = "Bir gönderimde 1–20 gözlem gerekli." });

        var now = clock.GetUtcNow();
        var results = new BilyonerBrowserObservationResult[observations.Count];
        var valid = new List<BilyonerBrowserObservation>();
        var validIndices = new List<int>();
        for (var index = 0; index < observations.Count; index++)
        {
            var observation = observations[index];
            if (Validate(observation, now) is { } error)
            {
                results[index] = new(observation?.ObservedAtUtc ?? default, "rejected", error);
                continue;
            }

            valid.Add(observation! with { ObservedAtUtc = observation!.ObservedAtUtc.ToUniversalTime() });
            validIndices.Add(index);
        }

        if (valid.Count > 0)
        {
            var recorded = await captures.RecordAsync(nbaGameId, valid, ct);
            for (var index = 0; index < recorded.Count; index++) results[validIndices[index]] = recorded[index];
        }
        return Ok(new { results });
    }

    private static string? Validate(BilyonerBrowserObservation? observation, DateTimeOffset now)
    {
        if (observation?.EventId is not { Length: > 0 and <= 20 } eventId || !eventId.All(char.IsAsciiDigit)
            || observation.SourceUrl is not { Length: > 0 and <= 500 }
            || !Uri.TryCreate(observation.SourceUrl, UriKind.Absolute, out var url) || url.Scheme != "https"
            || url.Host is not ("www.bilyoner.com" or "bilyoner.com") || !url.IsDefaultPort || url.UserInfo.Length != 0
            || url.Query.Length != 0 || url.Fragment.Length != 0
            || url.AbsolutePath.TrimEnd('/') != $"/mac-karti/basketbol/{eventId}/oranlar/1")
            return "Bilyoner maç adresi veya kimliği geçersiz.";
        if (observation.Teams is not { Count: 2 } || observation.Teams.Any(team => team is not { Length: > 0 and <= 120 }))
            return "İki Bilyoner takımı gerekli.";
        if (observation.Clock is not ("2ÇS'" or "2ÇS" or "2ÇS’" or "Devre Arası" or "Devre arası" or "İlk Yarı Sonu"))
            return "Bilyoner devre etiketi doğrulanamadı.";
        if (observation.ObservedAtUtc.UtcTicks % 10 != 0 || observation.ObservedAtUtc > now || observation.ObservedAtUtc < now.AddHours(-12))
            return "Gözlem zamanı geçersiz.";

        var totals = observation.Markets?.Totals ?? [];
        var handicaps = observation.Markets?.Handicaps ?? [];
        if (totals.Count > 50 || handicaps.Count > 50
            || totals.Any(row => row is null || !Number(row.Line, 0.01m) || !Selection(row.Under) || !Selection(row.Over))
            || handicaps.Any(row => row is null || !Number(row.Line, 0) || row.Side is not ("team1" or "team2")
                || !Selection(row.Hms1) || !Selection(row.Hms2))
            || totals.DistinctBy(row => row!.Line).Count() != totals.Count
            || handicaps.DistinctBy(row => (row!.Line, row.Side)).Count() != handicaps.Count)
            return "Oran satırları geçersiz veya tekrarlı.";
        return totals.Any(row => Open(row!.Under) || Open(row.Over)) || handicaps.Any(row => Open(row!.Hms1) || Open(row.Hms2))
            ? null : "Hedef marketlerde açık oran görülmedi.";
    }

    private bool IsAuthorized()
    {
        var key = configuration["BilyonerPilot:Key"];
        return key is { Length: >= 32 } && Request.Headers.TryGetValue("X-Bilyoner-Pilot-Key", out var supplied)
            && supplied.Count == 1 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(supplied.ToString()));
    }

    private async Task<BilyonerControlResponse> ReadControlAsync(DateOnly night, CancellationToken ct)
    {
        if (!Managed) return new(false, false, null, null, null, []);
        var settings = await automation.GetSettingsAsync(ct);
        var schedule = scheduleHealth.Read();
        var jobs = await automation.GetJobsAsync(LocalNoon(night), LocalNoon(night.AddDays(1)), ct);
        return new(true, settings.Enabled, settings.LastBrowserSeenAtUtc, schedule.LastSuccessfulSyncAtUtc, schedule.LastError, jobs);
    }

    private DateOnly CurrentNight()
    {
        var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Istanbul);
        return DateOnly.FromDateTime(local.Hour < 12 ? local.Date.AddDays(-1) : local.Date);
    }

    private bool IsLocal() => HttpContext.Connection.RemoteIpAddress is { } address
        && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
    private StatusCodeResult ForbidLocal() => StatusCode(StatusCodes.Status403Forbidden);
    private static bool IsGameId(string? id) => id is { Length: 10 } && id.All(char.IsAsciiDigit);

    private static bool Open(BilyonerBrowserSelection? value) => value?.Status == "open";
    private static bool Selection(BilyonerBrowserSelection? value) => value is null
        || value is { Status: "closed", Odds: null } || (Open(value) && Number(value!.Odds, 1));
    private static bool Number(decimal? value, decimal min) => value is { } number && number >= min && number <= 999.99m
        && decimal.Round(number, 2) == number;
    private static DateTimeOffset LocalNoon(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(12, 0)), Istanbul);
}

public sealed record BilyonerBrowserBatch(IReadOnlyList<BilyonerBrowserObservation?>? Observations);
public sealed record BilyonerControlRequest(bool? Enabled);
public sealed record BilyonerStatusRequest(IReadOnlyList<BilyonerBrowserJobReport?>? Jobs);
public sealed record BilyonerControlResponse(
    bool Configured, bool Enabled, DateTimeOffset? LastBrowserSeenAtUtc, DateTimeOffset? LastScheduleSyncAtUtc,
    string? ScheduleError, IReadOnlyList<BilyonerBrowserJobStatus> Jobs);
