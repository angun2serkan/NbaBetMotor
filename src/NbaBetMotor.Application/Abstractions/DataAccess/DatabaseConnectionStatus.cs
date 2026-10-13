namespace NbaBetMotor.Application.Abstractions.DataAccess;

public sealed record DatabaseConnectionStatus(
    bool IsHealthy,
    string? Database = null,
    string? Schema = null);

