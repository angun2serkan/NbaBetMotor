namespace NbaBetMotor.Domain.Entities;

public sealed class DataReviewChange
{
    public long ChangeId { get; set; }
    public long ReviewId { get; set; }
    public int Version { get; set; }
    public string ChangesJson { get; set; } = "[]";
    public string ConfirmedChecksJson { get; set; } = "[]";
    public string Reason { get; set; } = "";
    public string Reviewer { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; set; }
}
