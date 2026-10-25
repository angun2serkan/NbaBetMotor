namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps source_snapshots; primary key: SnapshotId.</summary>
public sealed class SourceSnapshot
{
    public long SnapshotId { get; set; }
    public string Provider { get; set; } = NbaBetMotor.Domain.Constants.SourceProviders.BasketballReference;
    public string ContentType { get; set; } = "text/html";
    public long RunId { get; set; }
    public required string Url { get; set; }
    // Database-generated timestamp; read and write in UTC.
    public DateTimeOffset FetchedAt { get; set; }
    public short? HttpStatus { get; set; }
    public string? BodySha256 { get; set; }
    public string? RawHtmlPath { get; set; }
    public required string ParserVersion { get; set; }
    public string? ErrorText { get; set; }
}
