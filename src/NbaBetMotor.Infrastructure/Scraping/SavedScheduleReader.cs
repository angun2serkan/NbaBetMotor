using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Infrastructure.Scraping;
public sealed class SavedScheduleReader(IScheduleHtmlParser parser, ScrapingOptions options) : ISavedScheduleReader
{
    public async Task<ParsedSchedulePage?> ReadAsync(SourceSnapshot snapshot, short year, CancellationToken cancellationToken = default)
    {
        if (snapshot.HttpStatus != 200 || snapshot.RawHtmlPath is null) return null;
        var path = Path.GetFullPath(snapshot.RawHtmlPath);
        var root = Path.GetFullPath(options.RawHtmlDirectory) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.Ordinal) || !File.Exists(path)) return null;
        try { return parser.Parse(await File.ReadAllTextAsync(path, cancellationToken), new Uri(snapshot.Url), year); }
        catch (InvalidDataException) { return null; }
        catch (ArgumentException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
