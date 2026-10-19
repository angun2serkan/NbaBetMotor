namespace NbaBetMotor.Domain.Entities;

/// <summary>Immutable source evidence and a versioned draft; only one current review per game.</summary>
public sealed class DataReviewCase
{
    public long ReviewId { get; set; }
    public long GameId { get; set; }
    public long SourceSnapshotId { get; set; }
    public string SourceFingerprint { get; set; } = "";
    public string SourceJson { get; set; } = "";
    public string DraftJson { get; set; } = "[]";
    public string IssuesJson { get; set; } = "[]";
    public string Status { get; set; } = "pending";
    public bool KeepsApprovedData { get; set; }
    public bool IsCurrent { get; set; } = true;
    public int Version { get; set; } = 1;
    public string ConfirmedChecksJson { get; set; } = "[]";
    public string Reason { get; set; } = "";
    public string Reviewer { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
}
