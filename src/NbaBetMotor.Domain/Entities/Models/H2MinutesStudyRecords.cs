namespace NbaBetMotor.Domain.Entities.Models;

public sealed class H2MinutesTestDefinitionRecord
{
    public Guid Id { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string Title { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string Model { get; set; } = "";
    public int CardWindow { get; set; }
    public string ProtocolJson { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class H2MinutesReportRecord
{
    public Guid Id { get; set; }
    public Guid TestDefinitionId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    public string PayloadHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
