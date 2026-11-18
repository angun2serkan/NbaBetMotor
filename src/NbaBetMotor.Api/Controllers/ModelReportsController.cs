using Microsoft.AspNetCore.Mvc;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Controllers;

[ApiController]
[Route("api/reports")]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ModelReportsController(IH2MinutesStudyService studies, IH2DataInventoryService inventory, IH2SnapshotService snapshots, IH2RoleAnalysisService roles, IH2TrendAnalysisService trends, IH2DeviationAnalysisService deviations, IH2FoulAnalysisService fouls, IH2PerformanceAnalysisService performance, NbaBetMotor.Infrastructure.H2Comparison.ComparisonStore comparisons, NbaBetMotor.Infrastructure.H2Research.H2ResearchStore research,
    NbaBetMotor.Infrastructure.H2Allocation.H2AllocationStore allocations,
    NbaBetMotor.Infrastructure.H2Ablation.H2AblationStore ablations,
    NbaBetMotor.Infrastructure.H2Tuning.H2TuningStore tunings,
    NbaBetMotor.Infrastructure.H2Usage.H2UsageStore usage,
    NbaBetMotor.Infrastructure.H2Hurdle.H2HurdleStore hurdles) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken token = default) =>
        Ok(await studies.ListReportsAsync(page, pageSize, token));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken token)
    {
        if (await hurdles.FindAsync(id,token) is { } hurdle) return Ok(hurdle);
        if (await usage.FindAsync(id, token) is { } usageReport) return Ok(usageReport);
        if (await tunings.FindAsync(id, token) is { } tuning) return Ok(tuning);
        if (await ablations.FindAsync(id, token) is { } ablation) return Ok(ablation);
        if (await allocations.FindAsync(id, token) is { } allocation) return Ok(allocation);
        if (await research.FindReportAsync(id, token) is { } synthesis) return Ok(synthesis);
        if (await comparisons.Report(id, token) is { } comparison) return Ok(comparison);
        if (await performance.FindReportAsync(id, token) is { } r08) return Ok(r08);
        if (await fouls.FindReportAsync(id, token) is { } foul) return Ok(foul);
        if (await deviations.FindReportAsync(id, token) is { } deviation) return Ok(deviation);
        if (await trends.FindReportAsync(id, token) is { } trend) return Ok(trend);
        if (await roles.FindReportAsync(id, token) is { } analysis) return Ok(analysis);
        if (await snapshots.FindReportAsync(id, token) is { } snapshot) return Ok(snapshot);
        var sourceReport = await inventory.FindAsync(id, token);
        return sourceReport is not null ? Ok(sourceReport) : Ok(await studies.GetReportAsync(id, token));
    }
}
