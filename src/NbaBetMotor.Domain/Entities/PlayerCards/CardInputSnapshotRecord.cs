namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Persistence state for the versioned player-card data layer; immutable lifecycle rules are enforced by PostgreSQL.</summary>
public sealed class CardInputSnapshotRecord
{
    public long SnapshotId { get; set; }
    public string Kind { get; set; } = "annual";
    public short SeasonEndYear { get; set; }
    public DateOnly? AsOfDateExclusive { get; set; }
    public required string InputHash { get; set; }
    public long[] PlayerIds { get; set; } = [];
    public long[]? ExpectedPlayerIds { get; set; }
    public string? PlayerUniverseVersion { get; set; }
    public long[] GameIds { get; set; } = [];
    public long[]? ExpectedGameIds { get; set; }
    public DateTimeOffset SourceCapturedAt { get; set; }
    public string SourceCoverage { get; set; } = "unknown";
    public string QualityStatus { get; set; } = "unknown";
    public string ReviewPolicy { get; set; } = "block";
    public string ExcludedGamesJson { get; set; } = "[]";
    public bool IsSeasonClosed { get; set; }
    public string EvidenceJson { get; set; } = "{}";
    public string Status { get; set; } = "capturing";
}
