using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Read-only operational browsing, separate from preparation, publication and model feature production.</summary>
public sealed partial class HistoricalReadQueryService(NbaDbContext db, TimeProvider clock) : IHistoricalReadQueryService
{
    public Task<HistoricalReadOptions> GetOptionsAsync(int? seasonEndYear = null, int page = 1, int pageSize = 25,
        CancellationToken token = default)
    {
        ValidatePage(page, pageSize);
        ValidateYear(seasonEndYear);
        return ReadAsync(async () =>
        {
            var current = NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow());
            var seasons = await db.Seasons.AsNoTracking().Where(s => s.EndYear >= 1947 && s.EndYear <= 9998 && s.EndYear <= current)
                .OrderByDescending(s => s.EndYear).Select(s => new { s.EndYear, s.Label }).ToArrayAsync(token);
            if (seasonEndYear.HasValue && !seasons.Any(s => s.EndYear == seasonEndYear.Value))
                throw new ArgumentException("Select an existing historical season.", nameof(seasonEndYear));
            var references = ReferenceQuery();
            var referenceCounts = await references.GroupBy(p => p.Publication.SeasonEndYear)
                .Select(g => new { Year = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Year, g => g.Count, token);
            var sourceCounts = await db.HistoricalCardSources.AsNoTracking().Where(s => s.Status == "ready")
                .GroupBy(s => s.SeasonEndYear).Select(g => new { Year = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => (int)g.Year, g => g.Count, token);
            var datasetCounts = await db.HistoricalPlayerDatasets.AsNoTracking().GroupBy(d => d.SeasonEndYear)
                .Select(g => new { Year = g.Key, Count = g.Count() }).ToDictionaryAsync(g => (int)g.Year, g => g.Count, token);
            HistoricalReadPage<HistoricalReferenceReadOption>? selected = null;
            if (seasonEndYear.HasValue)
            {
                var query = references.Where(p => p.Publication.SeasonEndYear == seasonEndYear.Value - 1);
                var total = await query.LongCountAsync(token);
                var items = await query.OrderByDescending(p => p.Publication.PublicationId).Skip(Offset(page, pageSize))
                    .Take(pageSize).Select(ReferenceProjection).ToArrayAsync(token);
                selected = new(page, pageSize, total, Array.AsReadOnly(items));
            }
            var choices = seasons.Select(s => new HistoricalSeasonReadOption(s.EndYear, s.Label, s.EndYear < current,
                referenceCounts.GetValueOrDefault(checked((short)(s.EndYear - 1))), sourceCounts.GetValueOrDefault(s.EndYear),
                datasetCounts.GetValueOrDefault(s.EndYear))).ToArray();
            return new HistoricalReadOptions(current, seasonEndYear, Array.AsReadOnly(choices), selected);
        }, token);
    }

    public Task<HistoricalReadPage<HistoricalDatasetReadInfo>> GetDatasetsAsync(HistoricalDatasetListRequest request,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidatePage(request.Page, request.PageSize);
        ValidateYear(request.SeasonEndYear);
        if (request.Status is not null and not ("building" or "published" or "failed" or "deleting"))
            throw new ArgumentException("Invalid historical dataset status.", nameof(request));
        return ReadAsync(async () =>
        {
            var query = DatasetRows();
            if (request.SeasonEndYear.HasValue) query = query.Where(d => d.Dataset.SeasonEndYear == request.SeasonEndYear.Value);
            if (request.Status is not null) query = query.Where(d => d.Dataset.Status == request.Status);
            var total = await query.LongCountAsync(token);
            var items = await query.OrderByDescending(d => d.Dataset.DatasetId).Skip(Offset(request.Page, request.PageSize))
                .Take(request.PageSize).Select(DatasetProjection).ToArrayAsync(token);
            return new HistoricalReadPage<HistoricalDatasetReadInfo>(request.Page, request.PageSize, total, Array.AsReadOnly(items));
        }, token);
    }

    public Task<HistoricalDatasetReadInfo> GetDatasetAsync(long datasetId, CancellationToken token = default)
    {
        ValidateId(datasetId);
        return ReadAsync(async () => await DatasetRows().Where(d => d.Dataset.DatasetId == datasetId)
                .Select(DatasetProjection).SingleOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("Historical dataset was not found."), token);
    }

    public Task<HistoricalReadPage<HistoricalJobReadInfo>> GetJobsAsync(HistoricalJobListRequest request,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidatePage(request.Page, request.PageSize);
        ValidateYear(request.SeasonEndYear);
        if (request.DatasetId.HasValue) ValidateId(request.DatasetId.Value);
        if (request.Status is not null and not ("queued" or "capturing" or "running" or "cancel_requested" or "prepared"
            or "succeeded" or "partial" or "failed" or "cancelled" or "interrupted"))
            throw new ArgumentException("Invalid historical preparation job status.", nameof(request));
        return ReadAsync(async () =>
        {
            var query = JobRows();
            if (request.SeasonEndYear.HasValue) query = query.Where(j => j.Job.SeasonEndYear == request.SeasonEndYear.Value);
            if (request.DatasetId.HasValue) query = query.Where(j => j.Job.DatasetId == request.DatasetId.Value);
            if (request.Status is not null) query = query.Where(j => j.Job.Status == request.Status);
            var total = await query.LongCountAsync(token);
            var items = await query.OrderByDescending(j => j.Job.JobId).Skip(Offset(request.Page, request.PageSize))
                .Take(request.PageSize).Select(JobProjection).ToArrayAsync(token);
            return new HistoricalReadPage<HistoricalJobReadInfo>(request.Page, request.PageSize, total, Array.AsReadOnly(items));
        }, token);
    }

    public Task<HistoricalJobReadInfo> GetJobAsync(long jobId, CancellationToken token = default)
    {
        ValidateId(jobId);
        return ReadAsync(async () => await JobRows().Where(j => j.Job.JobId == jobId).Select(JobProjection).SingleOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("Historical preparation job was not found."), token);
    }

    public Task<HistoricalDatasetDaysReadPage> GetDaysAsync(long datasetId, int page = 1, int pageSize = 25,
        CancellationToken token = default)
    {
        ValidateId(datasetId);
        ValidatePage(page, pageSize);
        return ReadAsync(async () =>
        {
            var scope = await ScopeAsync(datasetId, token);
            var query = DayRows(scope);
            var total = await query.LongCountAsync(token);
            var items = await query.OrderBy(d => d.Date).Skip(Offset(page, pageSize)).Take(pageSize).Select(DayProjection).ToArrayAsync(token);
            return new HistoricalDatasetDaysReadPage(datasetId, scope.DatasetHash, scope.ManifestHash,
                new(page, pageSize, total, Array.AsReadOnly(items)));
        }, token);
    }

    public Task<HistoricalDatasetDayReadInfo> GetDayAsync(long datasetId, DateOnly asOfDateExclusive,
        CancellationToken token = default)
    {
        ValidateId(datasetId);
        return ReadAsync(async () => await DayAsync(await ScopeAsync(datasetId, token), asOfDateExclusive, token), token);
    }

    public Task<HistoricalDayPlayersReadPage> GetPlayersAsync(long datasetId, DateOnly asOfDateExclusive,
        long? playerId = null, int page = 1, int pageSize = 25, CancellationToken token = default)
    {
        ValidateId(datasetId);
        if (playerId.HasValue) ValidateId(playerId.Value);
        ValidatePage(page, pageSize);
        return ReadAsync(async () =>
        {
            var scope = await ScopeAsync(datasetId, token);
            var day = await DayAsync(scope, asOfDateExclusive, token);
            var query = from p in db.HistoricalPlayerDays.AsNoTracking()
                        join player in db.Players.AsNoTracking() on p.PlayerId equals player.PlayerId
                        where p.DatasetId == datasetId && p.AsOfDateExclusive == asOfDateExclusive
                        select new { State = p, Name = player.FullName };
            if (playerId.HasValue) query = query.Where(p => p.State.PlayerId == playerId.Value);
            var total = await query.LongCountAsync(token);
            var items = await query.OrderBy(p => p.State.PlayerId).Skip(Offset(page, pageSize)).Take(pageSize)
                .Select(row => new HistoricalPlayerDayReadRow(row.State.PlayerDayId, row.State.PlayerId, row.Name, row.State.AnnualCardId,
                    row.State.Status, row.State.CoverageStatus, row.State.IncludedPlayerGames,
                    scope.ContractVersion == HistoricalExclusionPolicy.FullContract && row.State.CoverageStatus == "review_games_excluded"
                        ? (int?)null : row.State.ExcludedPlayerGames,
                    row.State.DaysSinceLastObservation, row.State.DaysSinceLastParticipation,
                    row.State.InputHash, row.State.ResultHash, row.State.CalculatedAt)).ToArrayAsync(token);
            return new HistoricalDayPlayersReadPage(datasetId, scope.DatasetHash, scope.ManifestHash, day,
                new(page, pageSize, total, Array.AsReadOnly(items)));
        }, token);
    }

    private IQueryable<ReferenceRow> ReferenceQuery() =>
        from publication in db.CardPublications.AsNoTracking()
        join profile in db.CardProfiles.AsNoTracking() on publication.ProfileId equals profile.ProfileId
        where publication.Kind == "annual" && publication.Status == "published" && publication.PublicationScope == "full"
            && profile.Kind == "annual" && (profile.Version == "season-card-v1" || profile.Version == "season-card-v2"
                || profile.Version == CardCalculationProfile.SeasonVersion)
            && profile.CalculatorVersion == CardCalculationProfile.CalculatorVersion
        select new ReferenceRow { Publication = publication, Profile = profile };

    private sealed record DatasetScope(long DatasetId, long SourceId, DateOnly FromDate, DateOnly ToDate,
        string DatasetHash, string? ManifestHash, string ContractVersion);

    private async Task<DatasetScope> ScopeAsync(long datasetId, CancellationToken token)
    {
        var dataset = await db.HistoricalPlayerDatasets.AsNoTracking().SingleOrDefaultAsync(d => d.DatasetId == datasetId, token)
            ?? throw new KeyNotFoundException("Historical dataset was not found.");
        if (dataset.Status == "deleting")
            throw new HistoricalReadConflictException("historical_dataset_deleting",
                "Bu veri seti temizleniyor. Kısmi sonuçlar görüntülenemez; ilerlemeyi temizleme işinden takip edin.");
        return new(dataset.DatasetId, dataset.SourceId, dataset.FromDate, dataset.ToDate, dataset.DatasetHash,
            dataset.ManifestHash, dataset.ContractVersion);
    }

    private async Task<HistoricalDatasetDayReadInfo> DayAsync(DatasetScope scope, DateOnly date, CancellationToken token)
    {
        if (date < scope.FromDate || date > scope.ToDate)
            throw new ArgumentException("Select a day within the dataset range.", nameof(date));
        return await DayRows(scope).Where(d => d.Date == date).Select(DayProjection).SingleOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("The selected date is not in the dataset's frozen game calendar.");
    }

    private async Task<T> ReadAsync<T>(Func<Task<T>> action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Historical browsing owns its read-only transaction.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var result = await action();
        await transaction.CommitAsync(token);
        return result;
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page is < 1 or > 1_000_000 || pageSize is < 1 or > 100)
            throw new ArgumentException("Page must be 1–1000000 and page size 1–100.");
    }

    private static void ValidateYear(int? year)
    {
        if (year is < 1947 or > 9998) throw new ArgumentException("Select a valid NBA season.");
    }

    private static void ValidateId(long id)
    {
        if (id <= 0) throw new ArgumentException("Select a positive record ID.");
    }

    private static int Offset(int page, int pageSize) => checked((page - 1) * pageSize);
}
