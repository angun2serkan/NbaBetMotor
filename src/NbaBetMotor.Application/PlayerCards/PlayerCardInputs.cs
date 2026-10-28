namespace NbaBetMotor.Application.PlayerCards;

public enum CardScope { H1, H2 }

public enum CardParticipation { Played, DidNotPlay, DidNotDress, Inactive, Unknown }

/// <summary>Nullable counts in canonical units. Two-point fields are derived from the same quarter's field-goal counts.</summary>
public sealed record CardStats
{
    public int? SecondsPlayed { get; init; }
    public int? Fgm { get; init; }
    public int? Fga { get; init; }
    public int? Fg3m { get; init; }
    public int? Fg3a { get; init; }
    public int? Ftm { get; init; }
    public int? Fta { get; init; }
    public int? Fg2m { get; init; }
    public int? Fg2a { get; init; }
    public int? Orb { get; init; }
    public int? Drb { get; init; }
    public int? Trb { get; init; }
    public int? Ast { get; init; }
    public int? Stl { get; init; }
    public int? Blk { get; init; }
    public int? Tov { get; init; }
    public int? Pf { get; init; }
    public int? Pts { get; init; }
}

public sealed record CardIssue(string Code, string? MetricKey = null, long? GameId = null, short? ScopeNo = null);

public sealed record CardPeriodInput
{
    private IReadOnlyList<CardIssue> _issues = Array.AsReadOnly(Array.Empty<CardIssue>());

    public CardPeriodInput(short ScopeNo, bool HasCompleteCoverage, bool? Participated, CardStats Stats,
        CardStats? TeamStats = null, IReadOnlyList<CardIssue>? Issues = null)
    {
        this.ScopeNo = ScopeNo;
        this.HasCompleteCoverage = HasCompleteCoverage;
        this.Participated = Participated;
        this.Stats = Stats ?? throw new ArgumentNullException(nameof(Stats));
        this.TeamStats = TeamStats;
        this.Issues = Issues ?? Array.Empty<CardIssue>();
    }

    public short ScopeNo { get; init; }
    public bool HasCompleteCoverage { get; init; }
    public bool? Participated { get; init; }
    public CardStats Stats { get; init; }
    public CardStats? TeamStats { get; init; }
    public IReadOnlyList<CardIssue> Issues
    {
        get => _issues;
        init => _issues = CardInputCollections.Freeze(value);
    }
}

/// <summary>A frozen historical roster observation. Final-game participation does not establish a target game's halftime roster.</summary>
public sealed record CardGameInput
{
    private IReadOnlyList<CardPeriodInput> _periods = Array.AsReadOnly(Array.Empty<CardPeriodInput>());

    public CardGameInput(long GameId, long PlayerId, int SeasonEndYear, DateOnly GameDate,
        long FranchiseId, long TeamSeasonId, CardParticipation Participation, bool? IsStarter,
        IReadOnlyList<CardPeriodInput> Periods, bool IsFinal = true,
        bool CountsTowardRegularSeason = true, string GameType = "regular_season")
    {
        this.GameId = GameId;
        this.PlayerId = PlayerId;
        this.SeasonEndYear = SeasonEndYear;
        this.GameDate = GameDate;
        this.FranchiseId = FranchiseId;
        this.TeamSeasonId = TeamSeasonId;
        this.Participation = Participation;
        this.IsStarter = IsStarter;
        this.Periods = Periods;
        this.IsFinal = IsFinal;
        this.CountsTowardRegularSeason = CountsTowardRegularSeason;
        this.GameType = GameType;
    }

    public long GameId { get; init; }
    public long PlayerId { get; init; }
    public int SeasonEndYear { get; init; }
    public DateOnly GameDate { get; init; }
    public long FranchiseId { get; init; }
    public long TeamSeasonId { get; init; }
    public CardParticipation Participation { get; init; }
    public bool? IsStarter { get; init; }
    public IReadOnlyList<CardPeriodInput> Periods
    {
        get => _periods;
        init => _periods = CardInputCollections.Freeze(value);
    }
    public bool IsFinal { get; init; }
    public bool CountsTowardRegularSeason { get; init; }
    public string GameType { get; init; }
}

public sealed record ProjectedCardHalf
{
    private IReadOnlyList<CardIssue> _issues = Array.AsReadOnly(Array.Empty<CardIssue>());

    public ProjectedCardHalf(CardScope Scope, CardStats Stats, CardStats? TeamStats, bool? Participated,
        IReadOnlyList<CardIssue> Issues, int CoveredPeriods, int DerivedZeroPeriods)
    {
        this.Scope = Scope;
        this.Stats = Stats ?? throw new ArgumentNullException(nameof(Stats));
        this.TeamStats = TeamStats;
        this.Participated = Participated;
        this.Issues = Issues;
        this.CoveredPeriods = CoveredPeriods;
        this.DerivedZeroPeriods = DerivedZeroPeriods;
    }

    public CardScope Scope { get; init; }
    public CardStats Stats { get; init; }
    public CardStats? TeamStats { get; init; }
    public bool? Participated { get; init; }
    public IReadOnlyList<CardIssue> Issues
    {
        get => _issues;
        init => _issues = CardInputCollections.Freeze(value);
    }
    public int CoveredPeriods { get; init; }
    public int DerivedZeroPeriods { get; init; }
}

public sealed record ProjectedCardGame(CardGameInput Source, ProjectedCardHalf H1, ProjectedCardHalf H2);

internal static class CardInputCollections
{
    internal static IReadOnlyList<T> Freeze<T>(IEnumerable<T> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var copy = values.ToArray();
        if (copy.Any(value => value is null))
            throw new ArgumentException("Card input collections cannot contain null entries.", nameof(values));
        return Array.AsReadOnly(copy);
    }
}
