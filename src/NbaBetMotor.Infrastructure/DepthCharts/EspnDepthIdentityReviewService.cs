using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.DepthCharts.Espn;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>Resolve identities only from immutable, hash-checked documents captured by a completed ESPN run.</summary>
public sealed class EspnDepthIdentityReviewService(NbaDbContext db, IEspnDepthChartParser parser,
    IEspnIdentityService identities) : IEspnDepthIdentityReviewService
{
    public async Task<EspnDepthIdentityReviewPage> GetAsync(long runId, CancellationToken cancellationToken = default)
    {
        await RequireRunAsync(runId, cancellationToken);
        var targets = await db.ScrapeRunTeamSeasons.Where(t => t.RunId == runId && t.SourceSnapshotId != null)
            .OrderBy(t => t.TeamSeasonId).ToArrayAsync(cancellationToken);
        var result = new List<EspnDepthIdentityReview>();
        foreach (var target in targets)
        {
            var snapshot = await db.SourceSnapshots.SingleAsync(s => s.SnapshotId == target.SourceSnapshotId, cancellationToken);
            if (snapshot.HttpStatus != 200 || snapshot.ErrorText is not null) continue;
            // Malformed pages remain failed targets, rather than making every other team's review unavailable.
            try
            {
                var input = await InputAsync(target, cancellationToken);
                result.Add(new(target.TeamSeasonId, input.TeamName, snapshot.SnapshotId,
                    await identities.InspectAsync(2027, input.Team, input.Players, cancellationToken)));
            }
            catch (InvalidDataException) { }
        }
        return new(runId, result);
    }

    public async Task<EspnDepthIdentityReview> BindAsync(long runId, long teamSeasonId, BindEspnDepthIdentitiesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExpectedSnapshotId <= 0 || request.Bindings is null)
            throw new EspnIdentityValidationException("Güncel ESPN kaynak kimliği ve eşleştirmeler gereklidir.");
        await RequireRunAsync(runId, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var target = (await db.ScrapeRunTeamSeasons.FromSqlInterpolated($"SELECT * FROM nba.scrape_run_team_seasons WHERE run_id={runId} AND team_season_id={teamSeasonId} FOR UPDATE")
                .AsTracking().ToArrayAsync(cancellationToken)).SingleOrDefault()
                ?? throw new KeyNotFoundException("ESPN takım hedefi bulunamadı.");
            await db.Entry(target).ReloadAsync(cancellationToken);
            if (target.SourceSnapshotId != request.ExpectedSnapshotId)
                throw new EspnIdentityConflictException("ESPN kaynağı değişti. Güncel eşleştirmeleri yükleyin.");
            if (request.Bindings.TeamSeasonId is { } selectedTeam && selectedTeam != teamSeasonId)
                throw new EspnIdentityValidationException("Takım eşleştirmesi çalışma hedefiyle aynı olmalıdır.");
            var input = await InputAsync(target, cancellationToken);
            var report = await identities.BindAsync(2027, input.Team, input.Players, request.Bindings, cancellationToken);
            if (report.TeamSeasonId != teamSeasonId)
                throw new EspnIdentityConflictException("ESPN kaynak takımı çalışma hedefiyle eşleşmiyor.");
            if (target.Status == DepthChartTargetStatuses.Failed && target.ErrorCode is "identity_unresolved" or "identity_resolved")
            {
                target.ErrorCode = report.IsResolved ? "identity_resolved" : "identity_unresolved";
                target.ErrorText = "ESPN kimlik doğrulaması: " + request.Bindings.Reason.Trim();
                await db.SaveChangesAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            return new(teamSeasonId, input.TeamName, request.ExpectedSnapshotId, report);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None); db.ChangeTracker.Clear(); throw;
        }
    }

    private async Task RequireRunAsync(long runId, CancellationToken ct)
    {
        var run = await db.ScrapeRuns.SingleOrDefaultAsync(r => r.RunId == runId && r.JobType == ScrapeJobTypes.DepthCharts
            && r.Provider == SourceProviders.Espn, ct) ?? throw new KeyNotFoundException("ESPN depth-chart çalışması bulunamadı.");
        if (run.Status == ScrapeRunStatuses.Running)
            throw new EspnIdentityConflictException("ESPN çalışması sürüyor. Kimlik eşleştirmeleri çalışma tamamlanınca düzenlenebilir.");
    }

    private async Task<(string TeamName, EspnTeamIdentity Team, IReadOnlyList<EspnPlayerIdentity> Players)> InputAsync(ScrapeRunTeamSeason target, CancellationToken ct)
    {
        var team = await db.TeamSeasons.SingleAsync(t => t.TeamSeasonId == target.TeamSeasonId, ct);
        if (!await db.Seasons.AnyAsync(s => s.SeasonId == team.SeasonId && s.EndYear == 2027, ct))
            throw new EspnIdentityValidationException("ESPN yalnız 2026–27 sezonu için kullanılabilir.");
        var discovery = await db.ScrapeRunSeasons.SingleAsync(s => s.RunId == target.RunId && s.SeasonId == team.SeasonId, ct);
        var catalogSnapshot = await db.SourceSnapshots.SingleAsync(s => s.SnapshotId == discovery.DiscoverySnapshotId, ct);
        var catalogBytes = await DepthChartService.ReadEspnEvidenceAsync(catalogSnapshot, ct);
        var catalog = parser.ParseCatalog(System.Text.Encoding.UTF8.GetString(catalogBytes), new Uri(catalogSnapshot.Url), 2027);
        var alias = await db.TeamSeasonExternalIds.SingleAsync(x => x.Provider == SourceProviders.Espn
            && x.SeasonId == team.SeasonId && x.TeamSeasonId == team.TeamSeasonId, ct);
        var sourceTeam = catalog.Teams.Single(t => t.EspnTeamId == alias.ExternalId);
        var snapshot = await db.SourceSnapshots.SingleAsync(s => s.SnapshotId == target.SourceSnapshotId, ct);
        if (snapshot.RunId != target.RunId || snapshot.ParserVersion != parser.ParserVersion
            || new Uri(snapshot.Url) != new Uri(sourceTeam.SourceUrl))
            throw new EspnIdentityValidationException("ESPN kaynağı seçili çalışma ve takımla eşleşmiyor.");
        var body = await DepthChartService.ReadEspnEvidenceAsync(snapshot, ct);
        var parsed = parser.Parse(System.Text.Encoding.UTF8.GetString(body), new Uri(snapshot.Url), 2027, sourceTeam.EspnTeamId, sourceTeam.Name);
        return (team.Name, DepthChartService.Identity(sourceTeam), DepthChartService.Players(parsed));
    }
}
