namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps nba.game_scopes; primary key: (GameId, ScopeNo).</summary>
public sealed class GameScope
{
    public long GameId { get; set; }
    public short ScopeNo { get; set; }

    /// <summary>
    /// Mirrors the database-generated label: scope 0 is the source full-game total,
    /// scopes 1–4 are Q1–Q4, and scopes 5 onward are OT1 onward.
    /// </summary>
    public string? Label => ScopeNo switch
    {
        0 => "GAME",
        <= 4 => $"Q{ScopeNo}",
        _ => $"OT{ScopeNo - 4}"
    };

    public int? DurationSeconds { get; set; }
}
