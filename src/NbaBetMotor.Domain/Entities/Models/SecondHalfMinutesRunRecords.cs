namespace NbaBetMotor.Domain.Entities.Models;

public sealed class SecondHalfMinutesRunRecord
{
    public Guid RunId { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string RequestHash { get; set; }
    public long DatasetId { get; set; }
    public required string ManifestHash { get; set; }
    public int SeasonEndYear { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public required string SettingsJson { get; set; }
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public string? ErrorCode { get; set; }
}

public sealed class SecondHalfMinutesRunGameRecord
{
    public Guid RunId { get; set; }
    public long GameId { get; set; }
    public DateOnly GameDate { get; set; }
    public string Status { get; set; } = "pending";
    public string? PredictionJson { get; set; }
    public string? ErrorCode { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SecondHalfMinutesRunScoreRecord
{
    public Guid RunId { get; set; }
    public long GameId { get; set; }
    public int Revision { get; set; }
    public required string TruthHash { get; set; }
    public required string LabelStatus { get; set; }
    public required string ScoreJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
