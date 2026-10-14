using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface ISavedScheduleReader
{
    Task<ParsedSchedulePage?> ReadAsync(SourceSnapshot snapshot, short seasonEndYear, CancellationToken cancellationToken = default);
}
