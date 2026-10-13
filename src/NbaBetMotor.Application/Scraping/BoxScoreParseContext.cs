using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Scraping;
public sealed record BoxScoreParseContext(Game Game, long SourceSnapshotId,
    long ScheduleSnapshotId, IReadOnlyDictionary<string, long> TeamSeasonIds,
    IReadOnlyDictionary<string, long> PlayerIds, string AwayBrefCode, string HomeBrefCode,
    int? AwayScore, int? HomeScore);
