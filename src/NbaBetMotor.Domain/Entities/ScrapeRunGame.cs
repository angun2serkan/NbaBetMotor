using NbaBetMotor.Domain.Constants;
namespace NbaBetMotor.Domain.Entities;
public sealed class ScrapeRunGame
{
    public long RunId { get; set; }
    public required string GameKey { get; set; }
    public string? BrefGameId { get; set; }
    public long? GameId { get; set; }
    public DateOnly GameDate { get; set; }
    public required string AwayTeam { get; set; }
    public required string HomeTeam { get; set; }
    public required string AwayBrefCode { get; set; }
    public required string HomeBrefCode { get; set; }
    public string? SourceUrl { get; set; }
    public int? AwayScore { get; set; }
    public int? HomeScore { get; set; }
    public string Status { get; set; } = ScrapeGameStatuses.Pending;
    public int Attempts { get; set; }
    public long? SourceSnapshotId { get; set; }
    public string? ErrorText { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}
