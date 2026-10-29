namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Typed values mirror the approved calculator without lossy fixed-scale rounding.</summary>
public sealed class HistoricalMetricValues
{
    public decimal? Total { get; set; }
    public decimal? PerGame { get; set; }
    public int ValidGames { get; set; }
    public int MissingGames { get; set; }
    public decimal? WeightedTotal { get; set; }
    public decimal? WeightedPerGame { get; set; }
    public decimal WeightSum { get; set; }
    public decimal? EffectiveGames { get; set; }
}

public sealed class HistoricalRatioValues
{
    public decimal? Value { get; set; }
    public decimal? WeightedValue { get; set; }
    public decimal? Numerator { get; set; }
    public decimal? Denominator { get; set; }
    public decimal? WeightedNumerator { get; set; }
    public decimal? WeightedDenominator { get; set; }
    public int ValidGames { get; set; }
    public int MissingGames { get; set; }
}

public sealed class HistoricalShootingValues
{
    public HistoricalRatioValues Raw { get; set; } = new();
    public decimal? SmoothedValue { get; set; }
    public decimal? AnnualReference { get; set; }
    public bool AnnualOnly { get; set; }
    public string? MissingReason { get; set; }
    public decimal PriorAttempts { get; set; } = 20m;
}

/// <summary>Window zero denotes season-to-date. Its unbounded game IDs are derived from the shared source.</summary>
public sealed class HistoricalPlayerWindowRecord
{
    public long PlayerDayId { get; set; }
    public short WindowSize { get; set; }
    public short? HalfLife { get; set; }
    public int GamesObserved { get; set; }
    public int GamesPlayed { get; set; }
    public int GamesParticipationKnown { get; set; }
    public DateOnly? FirstObservedDate { get; set; }
    public DateOnly? LatestObservedDate { get; set; }
    public DateOnly? LatestPlayedDate { get; set; }
    public long[]? PlayedGameIds { get; set; }
    public long[]? RosterGameIds { get; set; }
    public HistoricalRatioValues Participation { get; set; } = new();
    public HistoricalRatioValues StarterFrequency { get; set; } = new();
    public HistoricalRatioValues H2TimeShare { get; set; } = new();
}

/// <summary>One wide row per half/window avoids an EAV row for each individual metric.</summary>
public sealed class HistoricalPlayerWindowHalfRecord
{
    public long PlayerDayId { get; set; }
    public short WindowSize { get; set; }
    public string Scope { get; set; } = "H1";
    public HistoricalMetricValues SecondsPlayed { get; set; } = new();
    public HistoricalMetricValues MinutesPlayed { get; set; } = new();
    public HistoricalMetricValues Fgm { get; set; } = new();
    public HistoricalMetricValues Fga { get; set; } = new();
    public HistoricalMetricValues Fg2m { get; set; } = new();
    public HistoricalMetricValues Fg2a { get; set; } = new();
    public HistoricalMetricValues Fg3m { get; set; } = new();
    public HistoricalMetricValues Fg3a { get; set; } = new();
    public HistoricalMetricValues Ftm { get; set; } = new();
    public HistoricalMetricValues Fta { get; set; } = new();
    public HistoricalMetricValues Orb { get; set; } = new();
    public HistoricalMetricValues Drb { get; set; } = new();
    public HistoricalMetricValues Trb { get; set; } = new();
    public HistoricalMetricValues Ast { get; set; } = new();
    public HistoricalMetricValues Stl { get; set; } = new();
    public HistoricalMetricValues Blk { get; set; } = new();
    public HistoricalMetricValues Tov { get; set; } = new();
    public HistoricalMetricValues Pf { get; set; } = new();
    public HistoricalMetricValues Pts { get; set; } = new();
    public HistoricalMetricValues RosterMinutesPlayed { get; set; } = new();
    public HistoricalShootingValues Ft { get; set; } = new();
    public HistoricalShootingValues Fg2 { get; set; } = new();
    public HistoricalShootingValues Fg3 { get; set; } = new();
    public HistoricalRatioValues Fg2AttemptShare { get; set; } = new();
    public HistoricalRatioValues Fg3AttemptShare { get; set; } = new();
    public HistoricalRatioValues FtAttemptRatio { get; set; } = new();
    public HistoricalRatioValues Efg { get; set; } = new();
    public HistoricalRatioValues AstTov { get; set; } = new();
    public HistoricalRatioValues CourtTimeShare { get; set; } = new();
    public HistoricalRatioValues TeamFgaShare { get; set; } = new();
    public HistoricalRatioValues TeamFtaShare { get; set; } = new();
    public HistoricalRatioValues TeamFg3aShare { get; set; } = new();
    public string IssuesJson { get; set; } = "[]";
}
