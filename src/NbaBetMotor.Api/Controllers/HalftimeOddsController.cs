using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/halftime/games")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HalftimeOddsController(
    IHalftimeOddsService odds, IHalftimeTrackingStore tracking, IBilyonerBrowserCaptureStore browserCaptures, TimeProvider clock) : ControllerBase
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    [HttpGet]
    public async Task<IActionResult> GetGames([FromQuery] DateOnly night, CancellationToken ct)
    {
        if (night.Year is < 1900 or > 9998)
            return Invalid("Gece için geçerli bir tarih gir.");

        var games = await odds.GetGamesAsync(LocalNoon(night), LocalNoon(night.AddDays(1)), ct);
        var summaries = await tracking.GetSummariesAsync(games.Select(game => game.NbaGameId).ToArray(), ct);
        return Ok(games.Select(game => summaries.TryGetValue(game.NbaGameId, out var summary)
            ? game with { NbaTrackingStatus = summary.Status, NbaLastCheckedAtUtc = summary.LastCheckedAtUtc }
            : game).ToArray());
    }

    [HttpGet("{nbaGameId}/nba-observation")]
    public async Task<IActionResult> GetNbaObservation(string nbaGameId, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");

        var detail = await tracking.GetDetailAsync(nbaGameId, ct);
        return detail is null ? UnknownGame() : Ok(detail);
    }

    [HttpGet("{nbaGameId}/bilyoner-observations")]
    public async Task<IActionResult> GetBilyonerObservations(string nbaGameId, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");

        var captures = await browserCaptures.GetAsync(nbaGameId, ct);
        return captures is null ? UnknownGame() : Ok(captures);
    }

    [HttpPut("{nbaGameId}")]
    public async Task<IActionResult> RegisterGame(string nbaGameId, RegisterHalftimeGameRequest request, CancellationToken ct)
    {
        var home = request.HomeTeam?.Trim();
        var away = request.AwayTeam?.Trim();
        if (GameValidationError(nbaGameId, home, away, request.ScheduledStartAtUtc) is { } error)
            return Invalid(error);

        var game = await odds.RegisterGameAsync(nbaGameId, home!, away!, ToDatabaseUtc(request.ScheduledStartAtUtc!.Value), ct);
        return game is not null ? Ok(game) : Problem(statusCode: 409,
            title: "NBA maçı zaten kayıtlı", detail: "Bu NBA kimliği farklı maç bilgileriyle kayıtlı. NBA bağlantısını veya gece listesini kontrol et.");
    }

    [HttpPatch("{nbaGameId}")]
    public async Task<IActionResult> UpdateGame(string nbaGameId, UpdateHalftimeGameRequest request, CancellationToken ct)
    {
        var correctedId = request.NbaGameId?.Trim();
        var home = request.HomeTeam?.Trim();
        var away = request.AwayTeam?.Trim();
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");
        if (GameValidationError(correctedId, home, away, request.ScheduledStartAtUtc) is { } error)
            return Invalid(error);

        var (status, game) = await odds.UpdateGameAsync(nbaGameId, correctedId!, home!, away!,
            ToDatabaseUtc(request.ScheduledStartAtUtc!.Value), ct);
        return status == HalftimeGameChangeStatus.Changed ? Ok(game) : GameChangeError(status);
    }

    [HttpDelete("{nbaGameId}")]
    public async Task<IActionResult> DeleteGame(string nbaGameId, [FromQuery] int? expectedOddsObservationCount, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");
        if (expectedOddsObservationCount is not { } expectedCount || expectedCount < 0)
            return Invalid("Silmeden önce maçtaki oran gözlemi sayısını doğrula.");

        var status = await odds.DeleteGameAsync(nbaGameId, expectedCount, ct);
        return status == HalftimeGameChangeStatus.Changed ? NoContent() : GameChangeError(status);
    }

    [HttpGet("{nbaGameId}/odds")]
    public async Task<IActionResult> GetOdds(string nbaGameId, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");

        var observations = await odds.GetOddsAsync(nbaGameId, ct);
        return observations is not null ? Ok(observations) : UnknownGame();
    }

    [HttpPost("{nbaGameId}/odds")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> SaveOdds(string nbaGameId, SaveHalftimeOddsRequest request, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");

        var (submission, error) = ValidateOdds(request);
        if (submission is null)
            return Invalid(error!);

        var (status, observation) = await odds.SaveOddsAsync(nbaGameId, submission, ct);
        return status == HalftimeOddsSaveStatus.Saved ? Ok(observation) : OddsChangeError(status);
    }

    [HttpPut("{nbaGameId}/odds/{submissionId:guid}")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> UpdateOdds(string nbaGameId, Guid submissionId, SaveHalftimeOddsRequest request,
        [FromQuery] DateTimeOffset? expectedRecordedAtUtc, CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");
        if (submissionId == Guid.Empty || request.SubmissionId != submissionId)
            return Invalid("Gönderim kimliği, düzenlenen oran kaydıyla eşleşmeli.");
        if (expectedRecordedAtUtc is not { } expected || expected.UtcTicks % 10 != 0)
            return Invalid("Düzenlenen oran kaydının kayıt zamanı eksik veya geçersiz.");

        var (submission, error) = ValidateOdds(request);
        if (submission is null)
            return Invalid(error!);

        var (status, observation) = await odds.UpdateOddsAsync(nbaGameId, submission, expected.ToUniversalTime(), ct);
        return status == HalftimeOddsSaveStatus.Saved ? Ok(observation) : OddsChangeError(status);
    }

    [HttpDelete("{nbaGameId}/odds/{submissionId:guid}")]
    public async Task<IActionResult> DeleteOdds(string nbaGameId, Guid submissionId, [FromQuery] DateTimeOffset? expectedRecordedAtUtc,
        CancellationToken ct)
    {
        if (!IsGameId(nbaGameId))
            return Invalid("NBA maç kimliği 10 rakam olmalı.");
        if (submissionId == Guid.Empty)
            return Invalid("Gönderim kimliği eksik.");
        if (expectedRecordedAtUtc is not { } expected || expected.UtcTicks % 10 != 0)
            return Invalid("Silinecek oran kaydının kayıt zamanı eksik veya geçersiz.");

        var status = await odds.DeleteOddsAsync(nbaGameId, submissionId, expected.ToUniversalTime(), ct);
        return status == HalftimeOddsSaveStatus.Saved ? NoContent() : OddsChangeError(status);
    }

    private (HalftimeOddsSubmission? Submission, string? Error) ValidateOdds(SaveHalftimeOddsRequest request)
    {
        if (request.SubmissionId == Guid.Empty)
            return (null, "Gönderim kimliği eksik.");
        if (request.ObservedAtUtc is not { } observedAt || observedAt.UtcDateTime.Year < 1900 || observedAt > clock.GetUtcNow())
            return (null, "Oranların görüldüğü saati gir. Bu saat gelecekte olamaz.");

        var totals = request.Totals ?? [];
        var handicaps = request.Handicaps ?? [];
        if (totals.Count == 0 && handicaps.Count == 0)
            return (null, "En az bir oran satırı gir.");
        if (totals.Count > 50 || handicaps.Count > 50)
            return (null, "Bir markete en fazla 50 satır girebilirsin.");
        if (totals.Any(row => row is null || !ValidNumber(row.Line, 0.01m) || !ValidPair(row.UnderOdds, row.OverOdds)))
            return (null, "Toplam sayı satırlarında pozitif çizgi ve en az bir geçerli oran gerekli.");
        if (handicaps.Any(row => row is null || !ValidNumber(row.Line, 0)
            || row.Side is not ("team1" or "team2") || !ValidPair(row.Hms1Odds, row.Hms2Odds)))
            return (null, "Handikap satırlarında çizgiyi, çizginin ekrandaki tarafını ve en az bir geçerli oranı gir.");
        if (handicaps.Count > 0 && request.Team1IsHome is null)
            return (null, "Bilyoner’de HMS 1 olan takımı seç.");
        if (totals.DistinctBy(row => row!.Line).Count() != totals.Count
            || handicaps.DistinctBy(row => (row!.Line, row.Side)).Count() != handicaps.Count)
            return (null, "Aynı markette aynı çizgiyi ve tarafı bir kez gir.");

        return (new HalftimeOddsSubmission(request.SubmissionId, ToDatabaseUtc(observedAt),
            handicaps.Count > 0 ? request.Team1IsHome : null,
            totals.Select(row => row!).ToArray(), handicaps.Select(row => row!).ToArray()), null);
    }

    private ObjectResult GameChangeError(HalftimeGameChangeStatus status) => status switch
    {
        HalftimeGameChangeStatus.UnknownGame => UnknownGame(),
        HalftimeGameChangeStatus.LiveObservation => Problem(statusCode: 409, title: "Otomatik devre gözlemi korunuyor",
            detail: "Bu maçta NBA veya otomatik Bilyoner devre gözlemi olduğu için maç bilgileri düzenlenemez veya maç silinemez."),
        HalftimeGameChangeStatus.IdentityConflict => Problem(statusCode: 409, title: "NBA maçı zaten kayıtlı",
            detail: "Bu NBA kimliği veya bağlı maç başka bir kayıtta kullanılıyor."),
        HalftimeGameChangeStatus.OddsCountChanged => Problem(statusCode: 409, title: "Oran sayısı değişti",
            detail: "Maçın oran gözlemleri değişti. Listeyi yenileyip silmeyi yeniden onayla."),
        HalftimeGameChangeStatus.AfterObservedOdds => Problem(statusCode: 409, title: "Başlangıç saati oran kaydıyla çelişiyor",
            detail: "Maçın başlangıcı mevcut bir oranın görülme saatinden sonra olamaz."),
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    private ObjectResult OddsChangeError(HalftimeOddsSaveStatus status) => status switch
    {
        HalftimeOddsSaveStatus.UnknownGame => UnknownGame(),
        HalftimeOddsSaveStatus.UnknownObservation => Problem(statusCode: 404, title: "Oran kaydı bulunamadı"),
        HalftimeOddsSaveStatus.BeforeTipoff => Invalid("Görülme saati maçın başlangıcından önce olamaz."),
        HalftimeOddsSaveStatus.StaleObservation => Problem(statusCode: 409, title: "Oran kaydı değişti",
            detail: "Oran kaydını yenileyip işlemi yeniden dene."),
        HalftimeOddsSaveStatus.SubmissionConflict => Problem(statusCode: 409, title: "Gönderim kimliği zaten kullanıldı",
            detail: "Bu gönderim kimliği başka bir oran kaydına ait."),
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    private static string? GameValidationError(string? nbaGameId, string? home, string? away, DateTimeOffset? scheduledStartAtUtc)
    {
        if (!IsGameId(nbaGameId))
            return "NBA maç kimliği 10 rakam olmalı.";
        if (home is not { Length: > 0 and <= 120 } || away is not { Length: > 0 and <= 120 }
            || string.Equals(home, away, StringComparison.OrdinalIgnoreCase))
            return "Ev sahibi ve deplasman takımlarını ayrı ayrı gir.";
        return scheduledStartAtUtc is not { } scheduled || scheduled.UtcDateTime.Year is < 1900 or > 9998
            ? "Maçın başlangıç tarihini ve saatini gir." : null;
    }

    private static bool IsGameId(string? value) => value is { Length: 10 } && value.All(char.IsAsciiDigit);
    private static bool ValidNumber(decimal value, decimal minimum) =>
        value >= minimum && value <= 999.99m && decimal.Round(value, 2) == value;
    private static bool ValidPair(decimal? first, decimal? second) =>
        (first is not null || second is not null)
        && (first is null || ValidNumber(first.Value, 1)) && (second is null || ValidNumber(second.Value, 1));
    private static DateTimeOffset LocalNoon(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(12, 0)), Istanbul);
    private static DateTimeOffset ToDatabaseUtc(DateTimeOffset timestamp) =>
        new(timestamp.UtcTicks - timestamp.UtcTicks % 10, TimeSpan.Zero);
    private ObjectResult Invalid(string detail) => Problem(statusCode: 400, title: "Geçersiz kayıt", detail: detail);
    private ObjectResult UnknownGame() => Problem(statusCode: 404, title: "Maç bulunamadı", detail: "Önce NBA maçını ekle.");
}
