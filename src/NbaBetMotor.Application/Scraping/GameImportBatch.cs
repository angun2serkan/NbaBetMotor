using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

/// <summary>
/// One parsed final box score. Resolve season, team, player and game identities before
/// building it. Coverage explicitly identifies datasets absent from the source.
/// </summary>
public sealed class GameImportBatch
{
    public string Provider { get; init; } = NbaBetMotor.Domain.Constants.SourceProviders.BasketballReference;
    public string? SourceGameId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NbaBetMotor.Application.Reviews.ReviewApproval? ReviewApproval { get; set; }
    public required Game Game { get; init; }
    public long SourceSnapshotId { get; init; }
    public long? TrackingRunId { get; set; }
    public string? TrackingGameKey { get; set; }
    public IReadOnlyList<GameTeam> GameTeams { get; init; } = [];
    public IReadOnlyList<GameScope> GameScopes { get; init; } = [];
    public IReadOnlyList<GamePlayer> GamePlayers { get; init; } = [];
    public IReadOnlyList<TeamBoxScore> TeamBoxScores { get; init; } = [];
    public IReadOnlyList<PlayerBoxScore> PlayerBoxScores { get; init; } = [];
    public IReadOnlyList<TeamBoxScoreAdvanced> TeamAdvanced { get; init; } = [];
    public IReadOnlyList<PlayerBoxScoreAdvanced> PlayerAdvanced { get; init; } = [];
    public IReadOnlyList<LineScore> LineScores { get; init; } = [];
    public IReadOnlyList<BoxScoreWarning> Warnings { get; set; } = [];
    public IReadOnlyList<BoxScoreCoverage> Coverage { get; init; } = [];
}

public sealed record GameImportResult(bool Imported, long GameId, string? SkipReason = null);
