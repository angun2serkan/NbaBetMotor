using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Application.Seasons;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Verifies one season consistently and seals its shared raw source; does not calculate player-day values.</summary>
public sealed partial class HistoricalCardSourceService(NbaDbContext db, ISeasonCardManifestBuilder manifests,
    ICardInputReader reader, ICardPersistenceStore store, TimeProvider clock,
    string exclusionPolicy = HistoricalExclusionPolicy.Full) : IHistoricalCardSourceService
{
    public async Task<HistoricalSourcePreview> PreviewAsync(HistoricalSourceSelection selection, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!HistoricalExclusionPolicy.IsSupported(exclusionPolicy)) throw new InvalidOperationException("Unsupported historical source exclusion policy.");
        var scope = Normalize(selection);
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        await ValidateSeasonAsync(scope.SeasonEndYear, token);
        HistoricalSourcePreview result;
        try
        {
            var referencePlayers = await ReferencePlayersAsync(scope, token);
            var report = await manifests.BuildInCurrentTransactionAsync(scope.SeasonEndYear, token);
            ValidateReport(report, scope.SeasonEndYear);
            if (exclusionPolicy == HistoricalExclusionPolicy.Full)
                report = report with { Request = FullExclusionRequest(report.Request) };
            var capture = await reader.ReadAsync(report.Request, token);
            RequireReady(capture, scope.SeasonEndYear);
            var games = await CatalogueAsync(report, capture, token);
            var coverage = Coverage(scope, games, capture.Rows.Count, referencePlayers);
            if (coverage.MatchDayCount == 0) throw NotReady("historical_no_match_days");
            var hash = CardPersistenceStore.GetCaptureInputHash(capture);
            var existingSnapshot = await db.CardInputSnapshots.AsNoTracking().Where(s => s.InputHash == hash && s.Status == "ready")
                .Select(s => (long?)s.SnapshotId).SingleOrDefaultAsync(token);
            var existingSource = await db.HistoricalCardSources.AsNoTracking().Where(s => s.SourceHash == hash && s.Status == "ready")
                .Select(s => (long?)s.SourceId).SingleOrDefaultAsync(token);
            var warnings = new List<string>
            {
                "Oyuncu-gün kapsamı yalnız seçili önceki yayın ve o günden önceki kadro gözlemlerinden kurulur.",
                "Bu önizleme ham kaynağın hazırlığını gösterir; oyuncu-gün sonuçları henüz hesaplanmaz.",
                "Tarihsel kapsam bugün saklanan kaynaklarla yeniden kurulur; geçmiş yayın zamanı kanıtı değildir."
            };
            if (capture.ExcludedGames?.Count > 0) warnings.Add(exclusionPolicy == HistoricalExclusionPolicy.Full
                ? "İnceleme bekleyen maçların istatistikleri ve kadro kimlikleri tamamen dışlanır. Maç kimliği, tarihi ve dışlama kaydı denetim için korunur; bu maçlar eğitim/backtest örneği olarak kullanılmamalıdır. Oyuncu bazındaki dışlanan maç sayısı bilinmiyor."
                : "Eski kaynak politikası: inceleme bekleyen maçların sayımları dışlanır, roster kimlikleri korunur.");
            if (capture.Rows.GroupBy(r => (r.Game.PlayerId, r.Game.GameDate)).Any(group => group.Count() > 1))
                warnings.Add("Aynı oyuncunun aynı kaynak gününde birden fazla gözlemi var. Günlük hesapta belirsiz sıra kuralı ayrıca uygulanacaktır.");
            result = new(scope, "ready", true, coverage, existingSource, existingSnapshot, hash, null,
                "Sezon kapsamı doğrulandı. Ortak ham kaynak açık bir üretim isteğiyle dondurulabilir.", Array.AsReadOnly(warnings.ToArray()));
        }
        catch (SeasonCardSourceNotReadyException exception)
        {
            result = Blocked(scope, exception.Code);
        }
        catch (HistoricalSourceNotReadyException exception)
        {
            result = Blocked(scope, exception.Code);
        }
        await transaction.CommitAsync(token);
        return result;
    }

    public Task<HistoricalSourceCaptureResult> CaptureAsync(int seasonEndYear, CancellationToken token = default) =>
        CaptureCoreAsync(seasonEndYear, null, token);

    public Task<HistoricalSourceCaptureResult> CaptureExpectedAsync(int seasonEndYear, string expectedSourceHash,
        CancellationToken token = default)
    {
        if (expectedSourceHash is null || expectedSourceHash.Length != 64
            || expectedSourceHash.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new ArgumentException("Expected source hash must be a lowercase SHA-256 hash.", nameof(expectedSourceHash));
        return CaptureCoreAsync(seasonEndYear, expectedSourceHash, token);
    }

    private async Task<HistoricalSourceCaptureResult> CaptureCoreAsync(int seasonEndYear, string? expectedSourceHash, CancellationToken token)
    {
        ValidateYear(seasonEndYear);
        if (!HistoricalExclusionPolicy.IsSupported(exclusionPolicy)) throw new InvalidOperationException("Unsupported historical source exclusion policy.");
        EnsureOwnTransaction();
        for (var attempt = 0; ; attempt++)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            try
            {
                await ValidateSeasonAsync(seasonEndYear, token);
                if (expectedSourceHash is not null)
                {
                    // A prior attempt may have committed capture before interruption at job binding.
                    // Reuse that immutable source even if today's canonical data has changed.
                    var expected = await db.HistoricalCardSources.AsNoTracking().Where(s => s.SeasonEndYear == seasonEndYear
                        && s.SourceHash == expectedSourceHash && s.Status == "ready")
                        .Select(s => (long?)s.SourceId).SingleOrDefaultAsync(token);
                    if (expected.HasValue)
                    {
                        var frozen = await GetCoreAsync(expected.Value, token);
                        await transaction.CommitAsync(token);
                        return new(frozen, true);
                    }
                }
                var report = await manifests.BuildInCurrentTransactionAsync(seasonEndYear, token);
                ValidateReport(report, seasonEndYear);
                if (exclusionPolicy == HistoricalExclusionPolicy.Full)
                    report = report with { Request = FullExclusionRequest(report.Request) };
                var snapshot = await store.CaptureInCurrentTransactionAsync(report.Request, token);
                RequireReady(snapshot.Capture, seasonEndYear);
                if (expectedSourceHash is not null && snapshot.InputHash != expectedSourceHash)
                    throw NotReady("historical_source_version_changed");
                var games = await CatalogueAsync(report, snapshot.Capture, token);
                var source = await db.HistoricalCardSources.AsNoTracking().SingleOrDefaultAsync(s => s.SourceHash == snapshot.InputHash, token);
                var reused = source is not null;
                if (source is not null && source.Status != "ready") throw NotReady("historical_source_unsealed");
                if (source is null)
                {
                    source = new HistoricalCardSourceRecord
                    {
                        SeasonEndYear = checked((short)seasonEndYear), SnapshotId = snapshot.SnapshotId,
                        ExclusionPolicy = exclusionPolicy,
                        SourceHash = snapshot.InputHash, GameCount = games.Count, ObservationCount = snapshot.Capture.Rows.Count,
                        CreatedAt = clock.GetUtcNow()
                    };
                    db.HistoricalCardSources.Add(source);
                    await db.SaveChangesAsync(token);
                    db.HistoricalCardSourceGames.AddRange(games.Select(game => new HistoricalCardSourceGameRecord
                    {
                        SourceId = source.SourceId, GameId = game.GameId, GameDate = game.GameDate,
                        IsExcluded = game.IsExcluded, RosterPlayerIds = game.RosterPlayerIds.ToArray(), RowHash = game.RowHash
                    }));
                    await db.SaveChangesAsync(token);
                    await db.HistoricalCardSources.Where(s => s.SourceId == source.SourceId).ExecuteUpdateAsync(set => set
                        .SetProperty(s => s.Status, "ready").SetProperty(s => s.SealedAt, clock.GetUtcNow()), token);
                }
                var result = await GetCoreAsync(source.SourceId, token);
                await transaction.CommitAsync(token);
                return new(result, reused);
            }
            catch (Exception exception) when (attempt < 2 && Retryable(exception))
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (SeasonCardSourceNotReadyException exception)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw NotReady(exception.Code);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
            finally { db.ChangeTracker.Clear(); }
        }
    }

    public async Task<StoredHistoricalCardSource> GetAsync(long sourceId, CancellationToken token = default)
    {
        if (sourceId <= 0) throw new ArgumentOutOfRangeException(nameof(sourceId));
        EnsureOwnTransaction();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var result = await GetCoreAsync(sourceId, token);
        await transaction.CommitAsync(token);
        return result;
    }

    private async Task<StoredHistoricalCardSource> GetCoreAsync(long sourceId, CancellationToken token)
    {
        var source = await db.HistoricalCardSources.AsNoTracking().SingleOrDefaultAsync(s => s.SourceId == sourceId, token)
            ?? throw new KeyNotFoundException("Tarihsel sezon kaynağı bulunamadı.");
        if (source.Status != "ready" || !source.SealedAt.HasValue) throw NotReady("historical_source_unsealed");
        var snapshot = await db.CardInputSnapshots.AsNoTracking().SingleAsync(s => s.SnapshotId == source.SnapshotId, token);
        var games = await db.HistoricalCardSourceGames.AsNoTracking().Where(g => g.SourceId == sourceId)
            .OrderBy(g => g.GameDate).ThenBy(g => g.GameId).ToArrayAsync(token);
        if (!HistoricalExclusionPolicy.IsSupported(source.ExclusionPolicy)
            || snapshot.Status != "ready" || snapshot.Kind != "annual" || snapshot.SeasonEndYear != source.SeasonEndYear
            || snapshot.InputHash != source.SourceHash || games.Length != source.GameCount
            || !games.Select(g => g.GameId).Order().SequenceEqual(snapshot.GameIds.Order())
            || games.Any(g => g.RowHash != CatalogueHash(g.GameId, g.GameDate, g.IsExcluded, g.RosterPlayerIds))
            || games.Any(g => source.ExclusionPolicy == HistoricalExclusionPolicy.Full && g.IsExcluded
                ? g.RosterPlayerIds.Length != 0 : g.RosterPlayerIds.Length == 0)
            || await db.CardInputRows.LongCountAsync(r => r.SnapshotId == source.SnapshotId, token) != source.ObservationCount)
            throw NotReady("historical_source_integrity_invalid");
        return new(source.SourceId, source.SeasonEndYear, source.SnapshotId, source.SourceHash,
            source.ObservationCount, source.CreatedAt, source.SealedAt.Value,
            Array.AsReadOnly(games.Select(g => new HistoricalSourceGame(g.GameId, g.GameDate, g.IsExcluded,
                Array.AsReadOnly(g.RosterPlayerIds), g.RowHash)).ToArray()), source.ExclusionPolicy);
    }

    /// <summary>Pins full review exclusion into the raw snapshot identity without changing annual/daily policy.</summary>
    public static CardInputReadRequest FullExclusionRequest(CardInputReadRequest request)
    {
        var evidence = JsonNode.Parse(request.AttestationEvidenceJson ?? "{}") as JsonObject
            ?? throw new ArgumentException("Historical source evidence must be an object.", nameof(request));
        evidence["historicalExclusionPolicy"] = HistoricalExclusionPolicy.Full;
        var suffix = ":" + HistoricalExclusionPolicy.Full;
        return request with
        {
            AttestationEvidenceJson = CardStorageJson.Canonicalize(evidence.ToJsonString()),
            SourceCatalogVersion = request.SourceCatalogVersion?.EndsWith(suffix, StringComparison.Ordinal) == true
                ? request.SourceCatalogVersion : request.SourceCatalogVersion + suffix
        };
    }

    private HistoricalSourceScope Normalize(HistoricalSourceSelection request)
    {
        ValidateYear(request.SeasonEndYear);
        if (request.ReferencePublicationId <= 0) throw new ArgumentException("Önceki sezonun yayımlanmış sabit kartlarını seçin.");
        var min = new DateOnly(request.SeasonEndYear - 1, 10, 1);
        var max = new DateOnly(request.SeasonEndYear, 10, 1);
        var from = request.FromDate ?? min;
        var to = request.ToDate ?? max.AddDays(-1);
        if (from < min || to > max || from > to) throw new ArgumentException("Geçerli bir sezon içi tarih aralığı seçin.");
        return new(request.SeasonEndYear, request.ReferencePublicationId, from, to);
    }

    private void ValidateYear(int year)
    {
        if (year is < 1947 or > 9998 || year >= NbaSeasonCalendar.SeasonEndYear(clock.GetUtcNow()))
            throw new ArgumentException("Tarihsel kaynak için tamamlanmış bir önceki sezon seçin.");
    }

    private async Task ValidateSeasonAsync(int year, CancellationToken token)
    {
        if (!await db.Seasons.AsNoTracking().AnyAsync(s => s.EndYear == year, token))
            throw new ArgumentException("Seçilen sezon kaynak veritabanında bulunamadı.");
    }

    private async Task<long[]> ReferencePlayersAsync(HistoricalSourceScope scope, CancellationToken token)
    {
        var publication = await (from p in db.CardPublications.AsNoTracking()
                                 join profile in db.CardProfiles.AsNoTracking() on p.ProfileId equals profile.ProfileId
                                 where p.PublicationId == scope.ReferencePublicationId
                                 select new { Publication = p, profile.Version, profile.CalculatorVersion }).SingleOrDefaultAsync(token);
        if (publication is null || publication.Publication.Kind != "annual" || publication.Publication.Status != "published"
            || publication.Publication.PublicationScope != "full" || publication.Publication.SeasonEndYear != scope.SeasonEndYear - 1
            || !CardCalculationProfile.IsSupportedSeasonVersion(publication.Version)
            || publication.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
            throw NotReady("historical_reference_missing");
        var players = await db.CardPublicationItems.AsNoTracking().Where(i => i.PublicationId == scope.ReferencePublicationId)
            .Select(i => i.PlayerId).OrderBy(id => id).ToArrayAsync(token);
        if (players.Length == 0 || !players.SequenceEqual(publication.Publication.ExpectedPlayerIds.Order()))
            throw NotReady("historical_reference_missing");
        return players;
    }

    private static void ValidateReport(SeasonCardManifestReport report, int year)
    {
        var request = report.Request;
        if (request.Kind != "annual" || request.SeasonEndYear != year || request.AsOfDateExclusive.HasValue
            || request.ExpectedGameIds is null || request.ExpectedGameIds.Count == 0 || request.ExpectedPlayerIds is null
            || !request.PlayerIds.Order().SequenceEqual(request.ExpectedPlayerIds.Order())
            || !request.SeasonClosureConfirmed || !request.QualityAccepted || string.IsNullOrWhiteSpace(request.SourceCatalogVersion)
            || string.IsNullOrWhiteSpace(request.PlayerUniverseVersion) || request.ReviewPolicy != "exclude_pending_reviews_v1")
            throw NotReady("historical_source_scope_invalid");
    }

    private static void RequireReady(CardInputCapture capture, int year)
    {
        if (capture.QualityStatus == "blocked") throw NotReady("historical_quality_blocked");
        if (capture.Kind != "annual" || capture.SeasonEndYear != year || capture.AsOfDateExclusive.HasValue
            || capture.SourceCoverage != "complete" || capture.QualityStatus != "accepted" || !capture.IsSeasonClosed
            || capture.GameIds.Count == 0 || capture.ExpectedGameIds is null || capture.ExpectedPlayerIds is null
            || !capture.GameIds.Order().SequenceEqual(capture.ExpectedGameIds.Order())
            || !capture.PlayerIds.Order().SequenceEqual(capture.ExpectedPlayerIds.Order()))
            throw NotReady("historical_source_scope_invalid");
    }

    private void EnsureOwnTransaction()
    {
        if (db.Database.CurrentTransaction is not null) throw new InvalidOperationException("Historical source services own their transaction.");
    }

    private static bool Retryable(Exception exception) => (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState
        is "23505" or "40001" or "40P01";

    private static HistoricalSourcePreview Blocked(HistoricalSourceScope scope, string code) => new(scope,
        code == "historical_quality_blocked" ? "blocked_quality" : "waiting_source", false, null, null, null, null,
        code, Message(code), Array.AsReadOnly(new[] { "Önizleme hiçbir kaynak, profil, iş veya oyuncu-gün kaydı oluşturmaz." }));

    private static HistoricalSourceNotReadyException NotReady(string code) => new(code, Message(code));

    private static string Message(string code) => code switch
    {
        "historical_reference_missing" => "Hedef sezonun hemen önceki sezonuna ait uyumlu, tam ve yayımlanmış sabit kart referansı bulunamadı.",
        "historical_no_match_days" => "Seçilen tarih aralığında doğrulanmış normal sezon maç günü bulunmuyor.",
        "historical_quality_blocked" => "Kaynak veri kalitesi kabul edilmediği için ortak kaynak hazırlanamadı.",
        "historical_source_unsealed" => "Bu kaynak henüz tamamen dondurulmamış. Hazır kaynak sürümü seçilmelidir.",
        "historical_source_integrity_invalid" => "Saklanan kaynağın kimlik, katalog veya hash bütünlüğü doğrulanamadı.",
        "historical_source_catalogue_changed" => "Kaynak takvimi ile yakalanan maç/kadro kapsamı eşleşmiyor. Önizlemeyi yenileyin.",
        "historical_source_version_changed" => "Kaynak önizlemeden sonra değişti. Yeni önizleme ve açık bir yeni istek ile ilerleyin; eski istek farklı veriyle çalıştırılmaz.",
        "historical_source_scope_invalid" => "Kaynak, tamamlanmış sezonun tam maç ve oyuncu kapsamını doğrulamıyor.",
        "annual_source_catalogue_missing" or "annual_source_months_missing" => "Sezonun saklanmış takvim kaynakları eksik. Sezon ve ay kaynaklarını tamamlayın.",
        "annual_source_body_missing" or "annual_source_path_invalid" or "annual_source_hash_mismatch" => "Saklanan kaynak dosyası eksik veya bütünlük doğrulamasını geçemedi.",
        "annual_source_boundary_missing" or "annual_source_boundary_conflict" => "Normal sezonun kapanış kanıtı doğrulanamadı.",
        _ => "Sezon kaynağı ve katalog/kapanış kapsamı doğrulanamadı. Kaynak verilerini kontrol edin."
    };
}
