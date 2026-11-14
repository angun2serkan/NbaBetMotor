using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed record R03Game(long GameId, int SeasonEndYear, DateOnly GameDate, long? HomeTeamSeasonId,
    long? AwayTeamSeasonId, string? HomeTeam, string? AwayTeam, string? ExclusionReason, long? ReviewId, int? ReviewVersion)
{
    public bool IsScored => ExclusionReason == null && H2MinutesStudyProtocol.IsScoredGame(SeasonEndYear, GameDate);
}

public sealed record R03TeamScore(long TeamSeasonId, string Side, int? Q1Points, int? Q2Points,
    long? Q1SourceSnapshotId, long? Q2SourceSnapshotId, int? OpponentH1Points)
{
    public int? H1Points => Q1Points + Q2Points;
    public int? ScoreDifference => H1Points - OpponentH1Points;
}

public sealed record R03Quarter(long SourceSnapshotId, bool? Participated, CardStats Stats, int? PlusMinus);
public sealed record R03HalftimePlayer(long GameId, long TeamSeasonId, long PlayerId, string PlayerName, bool? IsStarter,
    R03Quarter? Q1, R03Quarter? Q2, CardStats H1, int? H1PlusMinus, IReadOnlyList<string> Quality);
public sealed record R03UnlistedPlayer(long TeamSeasonId, long PlayerId, string PlayerName, string Reason);
public sealed record R03QuarterSource(long TeamSeasonId, short ScopeNo, long SourceSnapshotId, string TableId, string RowsHash);
public sealed record R03HalftimeGame(long GameId, IReadOnlyList<R03HalftimePlayer> Players,
    IReadOnlyList<R03TeamScore> TeamScores, IReadOnlyList<R03UnlistedPlayer> UnlistedRoster)
{
    public IReadOnlyList<R03QuarterSource> QuarterSources { get; init; } = [];
}
public sealed record R03Target(long GameId, long TeamSeasonId, long PlayerId, int? Q3Seconds, int? Q4Seconds,
    long? Q3SourceSnapshotId, long? Q4SourceSnapshotId, IReadOnlyList<string> Quality)
{
    public int? H2Seconds => Q3Seconds + Q4Seconds;
}
