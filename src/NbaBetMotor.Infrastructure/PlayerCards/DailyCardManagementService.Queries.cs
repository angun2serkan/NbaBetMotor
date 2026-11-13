using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class DailyCardManagementService(NbaDbContext db, ICardPersistenceStore store,
    IDailyCardManifestBuilder manifests, IDailyStateGenerationService generation, TimeProvider clock,
    IServiceScopeFactory scopes, ILogger<DailyCardManagementService> logger)
    : IDailyCardManagementService, IDailyCardJobProcessor
{
    private static bool IsActive(string status) => status is "queued" or "running" or "cancel_requested";
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(),
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York")).DateTime);

    public async Task<DailyCardManagementOptions> GetOptionsAsync(CancellationToken token = default)
    {
        var today = Today;
        var years = await db.Seasons.AsNoTracking().OrderByDescending(s => s.EndYear).Select(s => s.EndYear).ToArrayAsync(token);
        var publications = await (from p in db.CardPublications.AsNoTracking()
                                  join profile in db.CardProfiles.AsNoTracking() on p.ProfileId equals profile.ProfileId
                                  where p.Kind == "annual" && p.Status == "published" && p.PublicationScope == "full"
                                  orderby p.PublicationId descending
                                  select new DailyCardReferenceOption(p.PublicationId, p.SeasonEndYear,
                                      p.ExpectedPlayerIds.Length, profile.Version, p.PublishedAt)).ToArrayAsync(token);
        var firstGames = await (from game in db.Games.AsNoTracking()
                                join season in db.Seasons on game.SeasonId equals season.SeasonId
                                where game.GameType == "regular_season" && game.CountsTowardRegularSeason
                                group game by season.EndYear into games
                                select new { Year = games.Key, First = games.Min(game => game.GameDate) })
            .ToDictionaryAsync(row => row.Year, row => row.First, token);
        var result = new List<DailyCardSeasonOption>();
        foreach (var year in years.Where(y => y >= 1947 && y <= 9998))
        {
            var min = new DateOnly(year - 1, 10, 1);
            if (min > today) continue;
            var max = new DateOnly(year, 10, 1);
            if (max > today) max = today;
            DateOnly? firstGame = firstGames.TryGetValue(year, out var first) ? first : null;
            result.Add(new(year, $"{year - 1}–{year % 100:00}", min, max,
                firstGame.HasValue && firstGame.Value >= min && firstGame.Value <= max ? firstGame.Value : min,
                publications.Where(p => p.SeasonEndYear == year - 1).ToArray()));
        }
        return new(today, 366, result);
    }

    public async Task<DailyCardJobPreview> PreviewAsync(int targetSeasonEndYear, DateOnly fromDate, DateOnly toDate,
        long annualPublicationId, CancellationToken token = default)
    {
        await ValidateSelectionAsync(targetSeasonEndYear, fromDate, toDate, annualPublicationId, token);
        var warnings = new List<string>
        {
            "Maç ve oyuncu sayıları son seçili günün kapsamıdır; her gün kendi geçmişiyle hesaplanır.",
            "İnceleme bekleyen maçlar bütün hesap ve paydalardan dışlanır.",
            "Tarihsel kayıtlar bugün saklanan kaynaklarla geçmişin yeniden kurulmasıdır."
        };
        try
        {
            var report = await manifests.BuildAsync(targetSeasonEndYear, toDate, annualPublicationId, token);
            return new(targetSeasonEndYear, fromDate, toDate, annualPublicationId, toDate.DayNumber - fromDate.DayNumber + 1,
                "ready", true, report.GameCount, report.PlayerCount, report.ExcludedGameCount,
                "Kaynak kapsamı doğrulandı. Başlat ile seçili günler için üretim isteği oluşturabilirsiniz.", warnings);
        }
        catch (DailyCardSourceNotReadyException exception)
        {
            return new(targetSeasonEndYear, fromDate, toDate, annualPublicationId, toDate.DayNumber - fromDate.DayNumber + 1,
                "waiting_source", false, null, null, null, SourceMessage(exception.Code), warnings);
        }
    }

    public async Task<IReadOnlyList<DailyCardJobInfo>> GetJobsAsync(int limit = 25, CancellationToken token = default)
    {
        if (limit is < 1 or > 100) throw new ArgumentException("Limit must be between 1 and 100.");
        var jobs = await db.DailyCardJobs.AsNoTracking().OrderByDescending(j => j.JobId).Take(limit).ToArrayAsync(token);
        if (jobs.Length == 0) return [];
        var ids = jobs.Select(job => job.JobId).ToArray();
        var counts = await db.DailyCardJobDays.AsNoTracking().Where(day => ids.Contains(day.JobId)).GroupBy(day => day.JobId)
            .Select(days => new { JobId = days.Key, Total = days.Count(), Succeeded = days.Count(day => day.Status == "succeeded"),
                Failed = days.Count(day => day.Status != "queued" && day.Status != "capturing" && day.Status != "running" && day.Status != "succeeded") })
            .ToDictionaryAsync(row => row.JobId, token);
        return jobs.Select(job =>
        {
            var count = counts.GetValueOrDefault(job.JobId);
            return Describe(job, count?.Total ?? 0, count?.Succeeded ?? 0, count?.Failed ?? 0, []);
        }).ToArray();
    }

    public async Task<DailyCardJobInfo> GetJobAsync(long jobId, CancellationToken token = default)
    {
        var job = await db.DailyCardJobs.AsNoTracking().SingleOrDefaultAsync(j => j.JobId == jobId, token)
            ?? throw new KeyNotFoundException("Daily card job was not found.");
        return await DescribeAsync(job, true, token);
    }

    private async Task<DailyCardJobInfo> DescribeAsync(DailyCardJobRecord job, bool includeDays, CancellationToken token)
    {
        var days = await db.DailyCardJobDays.AsNoTracking().Where(d => d.JobId == job.JobId).OrderBy(d => d.AsOfDateExclusive).ToArrayAsync(token);
        var details = new List<DailyCardJobDayInfo>();
        if (includeDays)
        {
            var prefix = $"daily-job:{job.JobId}:";
            var runs = await db.CardGenerationRuns.AsNoTracking().Where(r => r.IdempotencyKey.StartsWith(prefix)).ToArrayAsync(token);
            var runIds = days.Where(d => d.RunId.HasValue).Select(d => d.RunId!.Value).Concat(runs.Select(r => r.RunId)).Distinct().ToArray();
            var counts = await db.CardRunItems.AsNoTracking().Where(i => runIds.Contains(i.RunId)).GroupBy(i => i.RunId)
                .Select(g => new { RunId = g.Key, Succeeded = g.Count(i => i.Status == "succeeded"), Failed = g.Count(i => i.Status == "failed") })
                .ToDictionaryAsync(g => g.RunId, token);
            foreach (var day in days)
            {
                var runId = runs.SingleOrDefault(r => r.AsOfDateExclusive == day.AsOfDateExclusive)?.RunId ?? day.RunId;
                var count = runId.HasValue ? counts.GetValueOrDefault(runId.Value) : null;
                details.Add(new(day.AsOfDateExclusive, day.Status, day.SnapshotId, runId, day.PublicationId,
                    day.GameCount, day.PlayerCount, day.ExcludedGameCount, count?.Succeeded ?? 0, count?.Failed ?? 0,
                    day.ErrorCode, day.Message));
            }
        }
        return Describe(job, days.Length, days.Count(d => d.Status == "succeeded"),
            days.Count(d => d.Status is not ("queued" or "capturing" or "running" or "succeeded")), details);
    }

    private static DailyCardJobInfo Describe(DailyCardJobRecord job, int total, int succeeded, int failed,
        IReadOnlyList<DailyCardJobDayInfo> details) =>
        new(job.JobId, job.SeasonEndYear, job.FromDate, job.ToDate, job.ReferencePublicationId, job.ParentJobId,
            job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt, total, succeeded, failed,
            job.Status is "queued" or "running", !IsActive(job.Status) && job.Status != "succeeded", details);

    public async Task<IReadOnlyList<DailyCardBatchInfo>> GetBatchesAsync(int targetSeasonEndYear, DateOnly? asOfDateExclusive = null,
        int limit = 50, CancellationToken token = default)
    {
        if (targetSeasonEndYear is < 1947 or > 9998 || limit is < 1 or > 100) throw new ArgumentException("Invalid season or limit.");
        return await ReadBatchesAsync(targetSeasonEndYear, asOfDateExclusive, 0, limit, token);
    }

    public async Task<PlayerCardArchivePage<DailyCardBatchInfo>> GetPublicationsAsync(int targetSeasonEndYear,
        DateOnly? asOfDateExclusive = null, int page = 1, int pageSize = 25, CancellationToken token = default)
    {
        if (targetSeasonEndYear is < 1947 or > 9998 || page is < 1 or > 1000000 || pageSize is < 1 or > 100)
            throw new ArgumentException("Invalid season or page.");
        var total = await db.CardPublications.CountAsync(p => p.Kind == "daily" && p.Status == "published"
            && p.PublicationScope == "full" && p.SeasonEndYear == targetSeasonEndYear
            && (!asOfDateExclusive.HasValue || p.AsOfDateExclusive == asOfDateExclusive), token);
        var items = await ReadBatchesAsync(targetSeasonEndYear, asOfDateExclusive, checked((page - 1) * pageSize), pageSize, token);
        return new(items, page, pageSize, total);
    }

    private async Task<IReadOnlyList<DailyCardBatchInfo>> ReadBatchesAsync(int targetSeasonEndYear,
        DateOnly? asOfDateExclusive, int offset, int limit, CancellationToken token)
    {
        var rows = await (from p in db.CardPublications.AsNoTracking()
                          join snapshot in db.CardInputSnapshots.AsNoTracking() on p.SnapshotId equals snapshot.SnapshotId
                          join profile in db.CardProfiles.AsNoTracking() on p.ProfileId equals profile.ProfileId
                          where p.Kind == "daily" && p.Status == "published" && p.PublicationScope == "full"
                              && p.SeasonEndYear == targetSeasonEndYear && (!asOfDateExclusive.HasValue || p.AsOfDateExclusive == asOfDateExclusive)
                          orderby p.AsOfDateExclusive descending, p.PublicationId descending
                          select new { p.PublicationId, p.SeasonEndYear, p.AsOfDateExclusive, p.ReferencePublicationId,
                              PlayerCount = p.ExpectedPlayerIds.Length, snapshot.ExcludedGamesJson, p.PublishedAt, profile.Version })
            .Skip(offset).Take(limit).ToArrayAsync(token);
        var ids = rows.Select(r => r.PublicationId).ToArray();
        var heads = await db.CardPublicationHeads.AsNoTracking().Where(h => !h.IsCurrent && ids.Contains(h.PublicationId))
            .Select(h => h.PublicationId).ToArrayAsync(token);
        return rows.Select(r => new DailyCardBatchInfo(r.PublicationId, r.SeasonEndYear, r.AsOfDateExclusive!.Value,
            r.ReferencePublicationId, r.PlayerCount, CardStorageJson.Read<CardGameExclusion[]>(r.ExcludedGamesJson).Length,
            r.PublishedAt, r.Version, heads.Contains(r.PublicationId))).ToArray();
    }

    public async Task<DailyCardBatchPlayers> GetBatchPlayersAsync(long publicationId, int page = 1, int pageSize = 25,
        CancellationToken token = default)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 100) throw new ArgumentException("Invalid page.");
        var publication = await db.CardPublications.AsNoTracking().Where(p => p.PublicationId == publicationId && p.Status == "published")
            .Select(p => new { p.Kind, p.PublicationScope, p.SeasonEndYear, p.AsOfDateExclusive, p.ReferencePublicationId })
            .SingleOrDefaultAsync(token) ?? throw new KeyNotFoundException("Published card manifest was not found.");
        if (publication.Kind != "daily" || publication.PublicationScope != "full") throw new ArgumentException("Select a published daily batch.");
        var total = await db.CardPublicationItems.CountAsync(item => item.PublicationId == publicationId, token);
        var query = from item in db.CardPublicationItems.AsNoTracking()
                    join state in db.PlayerDailyStates.AsNoTracking() on item.DailyStateId equals state.StateId
                    join player in db.Players.AsNoTracking() on item.PlayerId equals player.PlayerId
                    where item.PublicationId == publicationId
                    orderby player.FullName, player.PlayerId
                    select new { player.PlayerId, player.FullName, state.StateId, state.AnnualCardId, state.PayloadJson };
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        var items = rows.Select(r =>
        {
            var value = CardStorageJson.Read<DailyStateResult>(r.PayloadJson);
            return new DailyCardPlayerRow(r.PlayerId, r.FullName, r.StateId, r.AnnualCardId, value.Status, value.ReferenceStatus,
                value.SeasonToDate.GamesObserved, value.SeasonToDate.GamesPlayed, value.Issues.Count);
        }).ToArray();
        return new(publicationId, publication.SeasonEndYear, publication.AsOfDateExclusive!.Value,
            publication.ReferencePublicationId, page, pageSize, total, items);
    }

    public async Task<DailyCardStateView> GetStateAsync(long stateId, CancellationToken token = default, long? publicationId = null)
    {
        if (publicationId is <= 0) throw new ArgumentException("Invalid publication id.");
        if (!await (from item in db.CardPublicationItems.AsNoTracking()
                    join publication in db.CardPublications.AsNoTracking() on item.PublicationId equals publication.PublicationId
                    where item.DailyStateId == stateId && publication.Status == "published"
                        && (!publicationId.HasValue || publication.PublicationId == publicationId
                            && publication.PublicationScope == "full" && publication.Kind == "daily")
                    select item).AnyAsync(token)) throw new KeyNotFoundException("Published daily state was not found.");
        var state = await store.GetDailyAsync(stateId, token);
        var name = await db.Players.AsNoTracking().Where(p => p.PlayerId == state.Value.PlayerId).Select(p => p.FullName).SingleAsync(token);
        var annual = state.AnnualCardId.HasValue ? await store.GetSeasonAsync(state.AnnualCardId.Value, token) : null;
        return new(state.StateId, state.AnnualCardId, state.SnapshotId, state.CalculatedAt, name, state.Value, annual?.Value);
    }

    private async Task ValidateSelectionAsync(int year, DateOnly from, DateOnly to, long referenceId, CancellationToken token)
    {
        if (year is < 1947 or > 9998 || from > to || to.DayNumber - from.DayNumber >= 366
            || from < new DateOnly(year - 1, 10, 1) || to > new DateOnly(year, 10, 1) || to > Today)
            throw new ArgumentException("Choose at most 366 source dates within one season and no later than today.");
        if (!await db.Seasons.AsNoTracking().AnyAsync(s => s.EndYear == year, token)) throw new ArgumentException("Unknown target season.");
        var reference = await store.GetPublicationAsync(referenceId, token);
        if (reference.Kind != "annual" || reference.SeasonEndYear != year - 1 || reference.PublicationScope != "full")
            throw new ArgumentException("Select the full annual publication from the previous season.");
    }

    private static string SourceMessage(string code) => code switch
    {
        "daily_source_catalogue_missing" => "Bu sezonun saklanan takvim kaynağı yok. Önce sezon takvimini içeri alın.",
        "daily_source_months_missing" => "Sezon takviminin aylık kaynakları eksik. Takvim içeri alımını tamamlayın.",
        "daily_source_fixture_pending" => "Seçili günden önce tamamlanması beklenen bazı maçların sonuçları kaynakta henüz hazır değil.",
        "daily_source_canonical_fixture_missing" => "Takvimdeki bazı tamamlanmış maçlar veritabanında eksik veya durumları uyuşmuyor.",
        "daily_source_participants_mismatch" => "Kaynak ile veritabanındaki maç takımları uyuşmuyor.",
        "daily_source_catalogue_mismatch" => "Kaynak takvimi ile veritabanındaki maç kapsamı uyuşmuyor.",
        "daily_source_boundary_missing" or "daily_source_boundary_conflict" => "Normal sezonun bitiş sınırı kaynaklardan doğrulanamadı.",
        "daily_source_cup_document_missing" or "daily_source_cup_classification_conflict" => "NBA Cup maçlarının normal sezon kapsamı kaynaklardan doğrulanamadı.",
        "daily_source_body_missing" or "daily_source_path_invalid" or "daily_source_hash_mismatch" => "Saklanan kaynak dosyası eksik veya dosya doğrulaması başarısız. İlgili kaynağı yeniden içeri alın.",
        "daily_source_fixture_conflict" or "daily_source_identity_ambiguous" => "Kaynak takviminde çelişen veya belirsiz maç kimlikleri var.",
        _ => "Seçili kesim için saklanan takvim ve maç kapsamı doğrulanamadı. Kaynakları tamamlayıp yeniden deneyin."
    };
}
