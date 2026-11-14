namespace NbaBetMotor.Domain.Entities.Models;

public sealed class H2SnapshotRun
{
    public Guid Id { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public string Scope { get; set; } = "";
    public long? GameId { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int TotalGames { get; set; }
    public int ProcessedGames { get; set; }
    public string? Error { get; set; }
    public string? ReportJson { get; set; }
}

public sealed class H2SnapshotGame
{
    public Guid RunId { get; set; }
    public long GameId { get; set; }
    public int SeasonEndYear { get; set; }
    public DateOnly GameDate { get; set; }
    public string? HomeTeam { get; set; }
    public string? AwayTeam { get; set; }
    public string? ExclusionReason { get; set; }
    public int PlayerCount { get; set; }
    public int ZeroH1Count { get; set; }
    public int ValidTargetCount { get; set; }
    public string? InputHash { get; set; }
    public string? TargetHash { get; set; }
    public string CoverageJson { get; set; } = "[]";
}

public sealed class H2SnapshotInput
{
    public string Hash { get; set; } = "";
    public string Payload { get; set; } = "";
}

public sealed class H2SnapshotTarget
{
    public string Hash { get; set; } = "";
    public string Payload { get; set; } = "";
}
