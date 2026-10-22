namespace NbaBetMotor.Application.Scraping;

/// <summary>Source provenance shared by game and team-season workflows.</summary>
public sealed record SourceCaptureContext(long RunId, string ParserVersion, string JobType);
