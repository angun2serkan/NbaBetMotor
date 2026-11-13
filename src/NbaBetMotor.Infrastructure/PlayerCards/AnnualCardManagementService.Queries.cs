using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class AnnualCardManagementService(NbaDbContext db, ICardPersistenceStore store,
    ISeasonCardManifestBuilder manifests, ICardInputReader inputReader, ISeasonCardGenerationService generation,
    TimeProvider clock, IServiceScopeFactory scopes, ILogger<AnnualCardManagementService> logger)
    : IAnnualCardManagementService, IAnnualCardJobProcessor
{
    private static bool IsActive(string status) => status is "queued" or "capturing" or "running" or "cancel_requested";

    public async Task<AnnualCardManagementOptions> GetOptionsAsync(CancellationToken token = default)
    {
        var current = NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow());
        var seasons = await db.Seasons.AsNoTracking().Where(s => s.EndYear >= 1947 && s.EndYear <= current)
            .OrderByDescending(s => s.EndYear).Select(s => new { s.EndYear, s.Label }).ToArrayAsync(token);
        var heads = await (from head in db.CardPublicationHeads.AsNoTracking()
                           join publication in db.CardPublications.AsNoTracking() on head.PublicationId equals publication.PublicationId
                           join profile in db.CardProfiles.AsNoTracking() on head.ProfileId equals profile.ProfileId
                           where head.Kind == "annual" && head.PublicationScope == "full" && !head.IsCurrent
                               && profile.Version == CardCalculationProfile.SeasonVersion && publication.Status == "published"
                           select new { head.SeasonEndYear, publication.PublicationId, Count = publication.ExpectedPlayerIds.Length })
            .ToDictionaryAsync(row => row.SeasonEndYear, token);
        return new(current, seasons.Select(season => new AnnualCardSeasonOption(season.EndYear, season.Label,
            season.EndYear < current, heads.TryGetValue(season.EndYear, out var head) ? head.PublicationId : null,
            heads.TryGetValue(season.EndYear, out var count) ? count.Count : 0)).ToArray());
    }

    public async Task<AnnualCardJobPreview> PreviewAsync(int seasonEndYear, CancellationToken token = default)
    {
        await ValidateSeasonAsync(seasonEndYear, requirePast: false, token);
        var existing = await store.GetHeadAsync("annual", seasonEndYear, cancellationToken: token);
        var warnings = new[]
        {
            "Sabit kart yalnız seçili sezonun verileriyle hazırlanır; önceki sezon kartı gerekmez.",
            "İnceleme bekleyen maçlar bütün hesap ve paydalardan dışlanır.",
            "Sezonun geçmişte olması kapanış ve veri kapsamının doğrulandığı anlamına gelmez."
        };
        if (seasonEndYear >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
            return new(seasonEndYear, "waiting_source", false, null, null, null, null, existing?.PublicationId,
                "Devam eden sezon için sabit sezon kartı üretilemez. Sezon tamamlandığında kapsam doğrulanmalıdır.", warnings);
        try
        {
            var report = await manifests.BuildAsync(seasonEndYear, token);
            var capture = await inputReader.ReadAsync(report.Request, token);
            var readiness = Readiness(capture);
            return new(seasonEndYear, readiness, readiness == "ready", capture.GameIds.Count,
                capture.PlayerIds.Count, capture.ExcludedGames?.Count ?? 0, report.PostseasonStartsOn,
                existing?.PublicationId, readiness == "ready"
                    ? "Sezon kapsamı ve kapanış kanıtı doğrulandı. Başlat ile sabit oyuncu kartlarını üretebilirsiniz."
                    : readiness == "blocked_quality" ? "Kaynak kalite koşulları sağlanmadığı için üretim hazır değil."
                    : "Kaynak kapsamı veya kalite kabulü henüz tamamlanmadı; kaynakları kontrol edip yeniden deneyin.", warnings);
        }
        catch (SeasonCardSourceNotReadyException exception)
        {
            return new(seasonEndYear, "waiting_source", false, null, null, null, null, existing?.PublicationId,
                SourceMessage(exception.Code), warnings);
        }
        catch (ArgumentException)
        {
            // The user selection was already validated. A new canonical roster revision can invalidate preview evidence.
            return new(seasonEndYear, "waiting_source", false, null, null, null, null, existing?.PublicationId,
                "Kaynak kapsamı doğrulama sırasında değişti. Kaynakları kontrol edip önizlemeyi yeniden çalıştırın.", warnings);
        }
    }

    public async Task<IReadOnlyList<AnnualCardJobInfo>> GetJobsAsync(int limit = 25, CancellationToken token = default)
    {
        if (limit is < 1 or > 100) throw new ArgumentException("Limit must be between 1 and 100.");
        var jobs = await db.AnnualCardJobs.AsNoTracking().OrderByDescending(job => job.JobId).Take(limit).ToArrayAsync(token);
        if (jobs.Length == 0) return [];
        var ids = jobs.Where(job => job.RunId.HasValue).Select(job => job.RunId!.Value).Distinct().ToArray();
        var counts = await db.CardRunItems.AsNoTracking().Where(item => ids.Contains(item.RunId)).GroupBy(item => item.RunId)
            .Select(items => new { RunId = items.Key, Succeeded = items.Count(item => item.Status == "succeeded"),
                Failed = items.Count(item => item.Status == "failed") }).ToDictionaryAsync(item => item.RunId, token);
        return jobs.Select(job => Describe(job, job.RunId.HasValue ? counts.GetValueOrDefault(job.RunId.Value)?.Succeeded ?? 0 : 0,
            job.RunId.HasValue ? counts.GetValueOrDefault(job.RunId.Value)?.Failed ?? 0 : 0)).ToArray();
    }

    public async Task<AnnualCardJobInfo> GetJobAsync(long jobId, CancellationToken token = default)
    {
        var job = await db.AnnualCardJobs.AsNoTracking().SingleOrDefaultAsync(job => job.JobId == jobId, token)
            ?? throw new KeyNotFoundException("Annual card job was not found.");
        return await DescribeAsync(job, token);
    }

    private async Task<AnnualCardJobInfo> DescribeAsync(AnnualCardJobRecord job, CancellationToken token)
    {
        var counts = job.RunId.HasValue
            ? await db.CardRunItems.AsNoTracking().Where(item => item.RunId == job.RunId.Value).GroupBy(_ => 1)
                .Select(items => new { Succeeded = items.Count(item => item.Status == "succeeded"), Failed = items.Count(item => item.Status == "failed") })
                .SingleOrDefaultAsync(token) : null;
        return Describe(job, counts?.Succeeded ?? 0, counts?.Failed ?? 0);
    }

    private static AnnualCardJobInfo Describe(AnnualCardJobRecord job, int succeeded, int failed) =>
        new(job.JobId, job.SeasonEndYear, job.ParentJobId, job.Status, job.ReadinessStatus,
            job.SnapshotId, job.RunId, job.PublicationId, job.GameCount, job.PlayerCount, job.ExcludedGameCount,
            succeeded, failed, job.CreatedAt, job.StartedAt, job.CompletedAt,
            job.ErrorCode, job.Message, job.Status is "queued" or "capturing" or "running", !IsActive(job.Status) && job.Status != "succeeded");

    public async Task<IReadOnlyList<AnnualCardBatchInfo>> GetBatchesAsync(int seasonEndYear, int limit = 50,
        CancellationToken token = default)
    {
        if (seasonEndYear is < 1947 or > 9998 || limit is < 1 or > 100) throw new ArgumentException("Invalid season or limit.");
        return await ReadBatchesAsync(seasonEndYear, 0, limit, token);
    }

    public async Task<PlayerCardArchivePage<AnnualCardBatchInfo>> GetPublicationsAsync(int seasonEndYear,
        int page = 1, int pageSize = 25, CancellationToken token = default)
    {
        if (seasonEndYear is < 1947 or > 9998 || page is < 1 or > 1000000 || pageSize is < 1 or > 100)
            throw new ArgumentException("Invalid season or page.");
        var total = await db.CardPublications.CountAsync(p => p.Kind == "annual" && p.Status == "published"
            && p.PublicationScope == "full" && p.SeasonEndYear == seasonEndYear, token);
        var items = await ReadBatchesAsync(seasonEndYear, checked((page - 1) * pageSize), pageSize, token);
        return new(items, page, pageSize, total);
    }

    private async Task<IReadOnlyList<AnnualCardBatchInfo>> ReadBatchesAsync(int seasonEndYear, int offset,
        int limit, CancellationToken token)
    {
        var rows = await (from publication in db.CardPublications.AsNoTracking()
                          join snapshot in db.CardInputSnapshots.AsNoTracking() on publication.SnapshotId equals snapshot.SnapshotId
                          join profile in db.CardProfiles.AsNoTracking() on publication.ProfileId equals profile.ProfileId
                          where publication.Kind == "annual" && publication.Status == "published" && publication.PublicationScope == "full"
                              && publication.SeasonEndYear == seasonEndYear
                          orderby publication.PublicationId descending
                          select new { publication.PublicationId, publication.SeasonEndYear, Count = publication.ExpectedPlayerIds.Length,
                              snapshot.ExcludedGamesJson, profile.Version, publication.PublishedAt }).Skip(offset).Take(limit).ToArrayAsync(token);
        var ids = rows.Select(row => row.PublicationId).ToArray();
        var heads = await db.CardPublicationHeads.AsNoTracking().Where(head => !head.IsCurrent && ids.Contains(head.PublicationId))
            .Select(head => head.PublicationId).ToArrayAsync(token);
        return rows.Select(row => new AnnualCardBatchInfo(row.PublicationId, row.SeasonEndYear, row.Count,
            CardStorageJson.Read<CardGameExclusion[]>(row.ExcludedGamesJson).Length, row.Version, row.PublishedAt,
            heads.Contains(row.PublicationId))).ToArray();
    }

    public async Task<AnnualCardBatchPlayers> GetBatchPlayersAsync(long publicationId, int page = 1, int pageSize = 25,
        CancellationToken token = default)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 100) throw new ArgumentException("Invalid page.");
        var publication = await db.CardPublications.AsNoTracking().Where(p => p.PublicationId == publicationId && p.Status == "published")
            .Select(p => new { p.Kind, p.PublicationScope, p.SeasonEndYear }).SingleOrDefaultAsync(token)
            ?? throw new KeyNotFoundException("Published card manifest was not found.");
        if (publication.Kind != "annual" || publication.PublicationScope != "full") throw new ArgumentException("Select a published full annual batch.");
        var total = await db.CardPublicationItems.CountAsync(item => item.PublicationId == publicationId, token);
        var query = from item in db.CardPublicationItems.AsNoTracking()
                    join card in db.PlayerSeasonCards.AsNoTracking() on item.AnnualCardId equals card.CardId
                    join player in db.Players.AsNoTracking() on item.PlayerId equals player.PlayerId
                    where item.PublicationId == publicationId
                    orderby player.FullName, player.PlayerId
                    select new { player.PlayerId, player.FullName, card.CardId, card.PayloadJson };
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        var items = rows.Select(row =>
        {
            var value = CardStorageJson.Read<SeasonCardResult>(row.PayloadJson);
            return new AnnualCardPlayerRow(row.PlayerId, row.FullName, row.CardId, value.Status,
                value.Summary.GamesObserved, value.Summary.GamesPlayed, value.Issues.Count);
        }).ToArray();
        return new(publicationId, publication.SeasonEndYear, page, pageSize, total, items);
    }

    public async Task<AnnualCardView> GetCardAsync(long cardId, CancellationToken token = default, long? publicationId = null)
    {
        if (publicationId is <= 0) throw new ArgumentException("Invalid publication id.");
        if (!await (from item in db.CardPublicationItems.AsNoTracking()
                    join publication in db.CardPublications.AsNoTracking() on item.PublicationId equals publication.PublicationId
                    where item.AnnualCardId == cardId && publication.Kind == "annual" && publication.Status == "published"
                        && (!publicationId.HasValue || publication.PublicationId == publicationId
                            && publication.PublicationScope == "full")
                    select item).AnyAsync(token)) throw new KeyNotFoundException("Published annual card was not found.");
        var card = await store.GetSeasonAsync(cardId, token);
        var name = await db.Players.AsNoTracking().Where(player => player.PlayerId == card.Value.PlayerId)
            .Select(player => player.FullName).SingleAsync(token);
        return new(card.CardId, card.SnapshotId, card.CalculatedAt, name, card.Value);
    }

    private async Task ValidateSeasonAsync(int year, bool requirePast, CancellationToken token)
    {
        if (year is < 1947 or > 9998 || year > NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow())
            || requirePast && year >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
            throw new ArgumentException("Choose a completed previous NBA season.");
        if (!await db.Seasons.AsNoTracking().AnyAsync(season => season.EndYear == year, token))
            throw new ArgumentException("Unknown season.");
    }

    private static string Readiness(CardInputCapture capture) => capture.QualityStatus == "blocked" ? "blocked_quality"
        : capture.SourceCoverage != "complete" || !capture.IsSeasonClosed ? "waiting_source"
        : capture.QualityStatus != "accepted" ? "unknown" : "ready";

    private static string SourceMessage(string code) => code switch
    {
        "annual_source_catalogue_missing" => "Bu sezon için saklanmış başarılı takvim kaynağı bulunamadı. Önce sezon verilerini içeri alın.",
        "annual_source_months_missing" => "Sezon takviminin bağlı ay sayfaları eksik. Eksik takvim kaynaklarını tamamlayın.",
        "annual_source_boundary_missing" or "annual_source_boundary_conflict" => "Normal sezonun tamamlandığını gösteren kapanış kanıtı doğrulanamadı.",
        "annual_source_fixture_pending" => "Takvimde tamamlanmış ve kimliği doğrulanmış maç bilgisi bekleyen karşılaşmalar var.",
        "annual_source_fixture_conflict" or "annual_source_identity_ambiguous" => "Takvim kayıtları veya maç kimlikleri birbiriyle çelişiyor. Kaynak eşleşmelerini inceleyin.",
        "annual_source_cup_document_missing" or "annual_source_cup_classification_conflict" => "NBA Cup maçlarının normal sezon kapsamı için gerekli kaynak doğrulaması tamamlanmadı.",
        "annual_source_canonical_fixture_missing" or "annual_source_participants_mismatch" or "annual_source_catalogue_mismatch" => "Takvim ile veritabanındaki maç ve takım kapsamı eşleşmiyor. Sezon verilerini kontrol edin.",
        "annual_source_roster_missing" => "Bu sezonda oyuncu katılım kayıtları bulunamadı. Maç verilerini tamamlayın.",
        "annual_source_body_missing" or "annual_source_path_invalid" or "annual_source_hash_mismatch" => "Saklanan kaynak dosyası eksik veya bütünlük doğrulamasını geçemedi. Kaynağı yeniden içeri alın.",
        "annual_source_root_invalid" => "Sunucunun saklanan kaynak dosyası dizini yapılandırılmalı.",
        "annual_source_changed" => "Kaynak kapsamı doğrulama sırasında değişti. Kaynakları kontrol edip yeniden deneyin.",
        _ => "Sezonun saklanan kaynakları ve kapanış kapsamı doğrulanamadı. Kaynakları tamamlayıp yeniden deneyin."
    };
}
