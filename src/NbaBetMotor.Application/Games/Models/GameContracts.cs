using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Games.Models;

public sealed record GameListResponse(
    long GameId, string? BrefGameId, DateOnly GameDate, string Status,
    string? AwayTeam, string? HomeTeam, int? AwayScore, int? HomeScore, int? OvertimeCount);

public sealed record TeamBoxScoreResponse(
    long TeamSeasonId, string Name, string? BrefCode, string Side, int? ReportedScore,
    TeamBoxScore? Basic, TeamBoxScoreAdvanced? Advanced);

public sealed record PlayerBoxScoreResponse(
    long PlayerId, string Name, string? BrefPlayerId, long TeamSeasonId,
    string ParticipationStatus, bool? IsStarter, PlayerBoxScore? Basic, PlayerBoxScoreAdvanced? Advanced);

public sealed record GameDetailResponse(
    Game Game, short ScopeNo, string ScopeLabel, IReadOnlyList<GameScope> Scopes,
    IReadOnlyList<TeamBoxScoreResponse> Teams, IReadOnlyList<PlayerBoxScoreResponse> Players,
    IReadOnlyList<LineScore> LineScores, IReadOnlyList<BoxScoreCoverage> Coverage,
    IReadOnlyList<BoxScoreWarning> Warnings, GameReviewStatus? Review = null, short? SeasonEndYear = null);

public sealed record GameReviewStatus(long ReviewId, string Status);

/// <summary>Keeps a missing game or period distinct without depending on HTTP response types.</summary>
public sealed record GameDetailQueryResult(GameDetailResponse? Detail, string? NotFoundReason = null);
