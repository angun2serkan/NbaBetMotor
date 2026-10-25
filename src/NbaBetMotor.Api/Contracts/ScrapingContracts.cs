using System.ComponentModel.DataAnnotations;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Api.Contracts;

public sealed class StartScrapeRequest : IValidatableObject
{
    [Range(1947, 9999)]
    public int SeasonEndYear { get; init; }

    [Required, RegularExpression("^(historical|daily|manual)$")]
    public string Mode { get; init; } = "historical";
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    [RegularExpression("^(basketball_reference|nba)$")]
    public string Provider { get; init; } = SourceProviders.BasketballReference;
    [StringLength(300)]
    public string? SourceGameUrl { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FromDate > ToDate)
            yield return new ValidationResult("The start date must not be after the end date.",
                [nameof(FromDate), nameof(ToDate)]);
        if (Mode == "daily" && (FromDate is null || ToDate != FromDate))
            yield return new ValidationResult("Daily scraping requires the same explicit fromDate and toDate.",
                [nameof(FromDate), nameof(ToDate)]);
        if (Provider == SourceProviders.Nba)
        {
            string? error = null;
            try { NbaSourceAddress.Parse(SourceGameUrl); }
            catch (ArgumentException e) { error = e.Message; }
            if (error is not null) yield return new ValidationResult(error, [nameof(SourceGameUrl)]);
            if (Mode != "manual") yield return new ValidationResult("NBA için tek maç URL'siyle manuel çekimi seçin.", [nameof(Mode)]);
        }
        else if (!string.IsNullOrWhiteSpace(SourceGameUrl))
            yield return new ValidationResult("Maç URL'si NBA kaynağı içindir.", [nameof(SourceGameUrl)]);
    }

    public bool ForceRefresh { get; init; }

    public ScrapeRequest ToScrapeRequest() => new()
    {
        SeasonEndYear = checked((short)SeasonEndYear),
        Mode = Mode,
        FromDate = FromDate,
        ToDate = ToDate,
        Provider = Provider,
        SourceGameUrl = SourceGameUrl,
        ParserVersion = Provider == SourceProviders.Nba ? "nba-next-game-v1" : "bref-html-v1",
        ForceRefresh = ForceRefresh
    };
}

public sealed record ScrapeAcceptedResponse(long RunId, string Status);

public sealed record ScrapeRunResponse(
    long RunId, string Mode, string Status, string ParserVersion,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? ErrorText,
    short? SeasonEndYear, DateOnly? FromDate, DateOnly? ToDate,
    string? ExecutionState, bool CanCancel, ScrapeProgress? Progress, bool HistoryInferred = false, long? ParentRunId = null,
    string Provider = SourceProviders.BasketballReference, string? SourceGameUrl = null);

public sealed record RetryScrapeRequest(string? GameKey);

public sealed record SourceSnapshotResponse(
    long SnapshotId, string Url, DateTimeOffset FetchedAt, short? HttpStatus,
    string? BodySha256, string ParserVersion, string? ErrorText,
    string Provider = SourceProviders.BasketballReference, string? ContentType = null)
{
    public static SourceSnapshotResponse From(SourceSnapshot value) => new(
        value.SnapshotId, value.Url, value.FetchedAt, value.HttpStatus,
        value.BodySha256, value.ParserVersion, value.ErrorText, value.Provider, value.ContentType);
}

public sealed record ScrapeRunDetailResponse(
    ScrapeRunResponse Run, IReadOnlyList<SourceSnapshotResponse> SourceSnapshots);
