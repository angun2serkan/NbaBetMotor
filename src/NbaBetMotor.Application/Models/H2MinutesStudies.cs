namespace NbaBetMotor.Application.Models;

public sealed record H2MinutesModelOption(string Id, string Name);
public sealed record H2MinutesCardWindowOption(int Value, string Label);
public sealed record H2MinutesProtocol(string Version, DateOnly ScoredFromDate, IReadOnlyList<int> SeasonEndYears,
    string TrainingHistory, string RefitFrequency, string HistoryCutoff, string SourceGameDay, string ReviewPolicy,
    bool PreviousSeasonAnnualCardAllowed, string FirstGameDayPolicy, string Target, string EvaluationType);

/// <summary>Pure chronology rules shared by R01 validation and the future execution engine.</summary>
public static class H2MinutesStudyProtocol
{
    public const string Version = "h2-daily-current-season-v1";
    public static H2MinutesProtocol Current { get; } = new(Version, new(2023, 1, 1),
        Array.AsReadOnly(new[] { 2023, 2024, 2025, 2026 }), "current_season_before_game_day", "daily_after_game_day",
        "game_date_exclusive", "source_game_date", "exclude_review_games", true,
        "reference_only_when_no_current_season_training", "q3_seconds_plus_q4_seconds", "chronological_development_comparison");

    public static IReadOnlyList<H2MinutesModelOption> Models { get; } = Array.AsReadOnly(new[]
    {
        new H2MinutesModelOption("ridge", "Ridge"), new("random_forest", "Random Forest"),
        new("catboost", "CatBoost"), new("ebm", "EBM")
    });
    public static IReadOnlyList<H2MinutesCardWindowOption> CardWindows { get; } = Array.AsReadOnly(new[]
    {
        new H2MinutesCardWindowOption(5, "Son 5 maç"), new(10, "Son 10 maç"),
        new(20, "Son 20 maç"), new(0, "Sezon içi")
    });

    // Season membership is supplied by the canonical source; calendar dates are not used to guess a season.
    public static bool IsScoredGame(int seasonEndYear, DateOnly sourceGameDate, bool requiresReview = false) =>
        Current.SeasonEndYears.Contains(seasonEndYear) && sourceGameDate >= Current.ScoredFromDate && !requiresReview;

    public static bool CanUseTrainingGame(int targetSeasonEndYear, DateOnly targetGameDate,
        int trainingSeasonEndYear, DateOnly trainingGameDate, bool requiresReview = false) =>
        IsScoredGame(targetSeasonEndYear, targetGameDate) && trainingSeasonEndYear == targetSeasonEndYear
        && trainingGameDate < targetGameDate && !requiresReview;
}

public sealed record H2MinutesStudyOptions(IReadOnlyList<H2MinutesModelOption> Models,
    IReadOnlyList<H2MinutesCardWindowOption> CardWindows, H2MinutesProtocol Protocol, bool ExecutionAvailable);
public sealed record H2MinutesCreateDefinition(string IdempotencyKey, string Title, string Purpose, string Model, int CardWindow);
public sealed record H2MinutesTestDefinition(Guid Id, string Title, string Purpose, string Model, string ModelName,
    int CardWindow, DateTimeOffset CreatedAt, string Status, H2MinutesProtocol Protocol);
public sealed record H2MinutesPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
public sealed record H2MinutesReportListItem(Guid Id, string Title);

/// <summary>Null numeric fields mean not measured, never an invented zero result.</summary>
public sealed record H2MinutesReportMetrics(int Games, int PlayerGames, int ExcludedGames,
    double? MaeSeconds, double? RmseSeconds, double? BiasSeconds, double? ReferenceMaeSeconds,
    double? ImprovementPercent, long? TrainingMilliseconds, double? Within120SecondsRate = null,
    int? ModelPredictions = null, int? ReferencePredictions = null);
public sealed record H2MinutesSeasonReport(int SeasonEndYear, H2MinutesReportMetrics Metrics);
public sealed record H2MinutesReport(Guid Id, string Title, string Purpose, DateTimeOffset CreatedAt,
    string Status, H2MinutesTestDefinition TestDefinition, H2MinutesProtocol Protocol,
    H2MinutesReportMetrics? Metrics, IReadOnlyList<H2MinutesSeasonReport> SeasonResults, IReadOnlyList<string> Notes);

public interface IH2MinutesStudyService
{
    H2MinutesStudyOptions Options();
    Task<H2MinutesTestDefinition> CreateDefinitionAsync(H2MinutesCreateDefinition request, CancellationToken token);
    Task<H2MinutesPage<H2MinutesTestDefinition>> ListDefinitionsAsync(int page, int pageSize, CancellationToken token);
    Task<H2MinutesTestDefinition> GetDefinitionAsync(Guid id, CancellationToken token);
    Task<H2MinutesPage<H2MinutesReportListItem>> ListReportsAsync(int page, int pageSize, CancellationToken token);
    Task<H2MinutesReport> GetReportAsync(Guid id, CancellationToken token);
}

public sealed class H2MinutesStudyValidationException(string message) : ArgumentException(message);
public sealed class H2MinutesStudyConflictException(string message) : InvalidOperationException(message);
