namespace NbaBetMotor.Application.Models;

public sealed record H2DataInventoryRequest(string IdempotencyKey);
public sealed record H2InventoryMetric(string Key, string Label, long Value, string Unit, string Note);
public sealed record H2InventoryCheck(string Id, string Title, string Status, string Source, string Detail,
    long? ObservedCount = null, long? ExpectedCount = null);
public sealed record H2InventoryField(string Id, string Question, string Title, string Status, string Source, string Detail);
public sealed record H2InventorySeason(int SeasonEndYear, IReadOnlyList<H2InventoryMetric> Metrics, IReadOnlyList<H2InventoryCheck> Checks);
/// <summary>A source audit is a report in its own right; it never impersonates a trained-model result.</summary>
public sealed record H2DataInventoryReport(Guid Id, string Title, string Purpose, DateTimeOffset CreatedAt,
    string Status, string ReportType, string Version, H2MinutesProtocol Protocol,
    IReadOnlyList<H2InventorySeason> Seasons, IReadOnlyList<H2InventoryField> Fields,
    IReadOnlyList<H2InventoryCheck> Findings, IReadOnlyList<string> Notes);
public interface IH2DataInventoryService
{
    Task<H2DataInventoryReport> CreateAsync(H2DataInventoryRequest request, CancellationToken token);
    Task<H2DataInventoryReport> LatestAsync(CancellationToken token);
    Task<H2DataInventoryReport?> FindAsync(Guid id, CancellationToken token);
}
