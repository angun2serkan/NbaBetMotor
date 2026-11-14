namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

// Forecast records are stored before joining current-game targets.
public sealed record R05PlayerRow(long GameId, DateOnly GameDate, long PlayerId, string PlayerName, long TeamSeasonId,
    string? TeamName, int? H1Seconds, string Role, string? PrimaryPosition, bool? IsStarter, string Context,
    bool? LeaderH1Zero, int MissingAhead, bool IsTransfer, int TeamGameNumber, int PersonalMatches,
    int PeerMatches, int PeerPlayerGames, string PeerScope, double? PersonalWeight, double? RecentSeconds, double? TrendSeconds,
    double? ContextSeconds, double? PersonalSeconds, double? PeerSeconds, double? BlendedSeconds,
    double? R04Seconds);

public sealed record R05Window(int Size, int Games, int ValidH1, int ValidH2, double? MeanH1Seconds, double? MeanH2Seconds,
    double? H1SlopeSeconds, double? H2SlopeSeconds, double? StarterRate, double? H2PlayRate, double? PositiveH2MeanSeconds);
public sealed record R05Cohort(int Games, double? MeanH2Seconds, double? MedianH2Seconds);
public sealed record R05Contrast(R05Cohort Present, R05Cohort Absent, double? DifferenceSeconds);
public sealed record R05History(long GameId, DateOnly GameDate, long TeamSeasonId, string? TeamName, bool CurrentStint,
    int? H1Seconds, int? H2Seconds, bool? IsStarter, string Role, string Context, int MissingAhead);
public sealed record R05Ahead(long PlayerId, string? PlayerName, bool Present, int? H1Seconds, double? PriorMeanH2Seconds, int PriorGames);
public sealed record R05PlayerDetail(R05PlayerRow Player, int? ActualH2Seconds, R05Window[] Windows, R05Window Previous5,
    R05Contrast AllH1, R05Contrast SimilarH1, R05Ahead[] Ahead, R05History[] Timeline,
    double? H1ChangeSeconds, double? H2ChangeSeconds);
