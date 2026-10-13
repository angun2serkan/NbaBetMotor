namespace NbaBetMotor.Domain.Entities;

/// <summary>
/// Maps nba.game_players; primary key: (GameId, PlayerId).
/// TeamSeasonId records the player's team for this specific game.
/// </summary>
public sealed class GamePlayer
{
    public long GameId { get; set; }
    public long PlayerId { get; set; }
    public long TeamSeasonId { get; set; }
    public required string ParticipationStatus { get; set; }
    public string? StatusRaw { get; set; }
    public bool? IsStarter { get; set; }
}
