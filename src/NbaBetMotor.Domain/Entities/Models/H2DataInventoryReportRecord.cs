namespace NbaBetMotor.Domain.Entities.Models;

public sealed class H2DataInventoryReportRecord
{
    public Guid Id { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
