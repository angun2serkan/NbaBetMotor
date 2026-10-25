namespace NbaBetMotor.Application.Scraping.Nba;

public sealed class SourceImportConflictException(string message) : Exception(message);
public sealed class SourceImportValidationException(string message) : ArgumentException(message);
