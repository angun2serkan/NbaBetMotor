namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_boxscore_validation.</summary>
public sealed class BoxscoreValidationView
{
    public long? GameId { get; set; }
    public long? TeamSeasonId { get; set; }
    public long? PlayerId { get; set; }
    public short? ScopeNo { get; set; }
    public string? IssueCode { get; set; }
    public decimal? ExpectedValue { get; set; }
    public decimal? ObservedValue { get; set; }
    public string? Details { get; set; }
}
