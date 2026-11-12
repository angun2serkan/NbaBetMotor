using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Models;

/// <summary>Audits source tables in one repeatable-read read-only snapshot, then saves only its own report.</summary>
public sealed partial class H2DataInventoryService(NbaDbContext db, TimeProvider clock) : IH2DataInventoryService
{
    private const string Version = "h2-data-inventory-v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] States = ["ready", "derivable", "attention", "unavailable"];

    public async Task<H2DataInventoryReport> CreateAsync(H2DataInventoryRequest request, CancellationToken token)
    {
        var key = request?.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0'))
            throw new H2MinutesStudyValidationException("İstek kimliği 1–160 karakter arasında olmalıdır.");
        var existing = await db.H2DataInventoryReports.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == key, token);
        if (existing is not null) return Read(existing);
        var counts = H2MinutesStudyProtocol.Current.SeasonEndYears.ToDictionary(y => y, _ => new Dictionary<string, long>());
        var stamp = clock.GetUtcNow(); stamp = new(stamp.UtcTicks - stamp.UtcTicks % 10, TimeSpan.Zero);
        var notes = new List<string>
        {
            "R02 veri envanteridir; model eğitimi, tahmin veya MAE ölçümü yapılmadı. Tamamlandı durumu envanter çalışmasının tamamlandığını belirtir; tüm verilerin modele hazır olduğunu belirtmez.",
            "Kapsam: dört sezonun normal sezon kataloğu; puanlanacak maçlar 01.01.2023 ve sonrası tamamlanan, güncel ve onaylanmamış review kaydı bulunmayan maçlardır. Önceki aynı sezon maçları eğitim ısınma geçmişi olabilir.",
            "Sayım paydaları ayrıdır: game_players geniş maç kadrosu arşividir; Q1/Q2 listelenen oyuncu-maç sayısı ilk yarı çeyrek gözlem kapsamıdır. Geniş kadroda çeyrek satırı olmayan oyuncu için süre 0 kabul edilmez. R03 devre adaylarını bu kaynaklardan kuracaktır.",
            "nba.v_player_period_boxscore görünümü geniş kadroyu çeyreklerle eşler; ham çeyrek satırı yoksa değerler null kalır. Ekrandaki maç geneli DNP/oynamadı etiketi bağımsız bir çeyrek sıfır ölçümü değildir. Maç sonunda hiç oynamayan oyuncu da devrede aday olabilir; final played filtresi kullanılmadı.",
            "Çeyrekte participated_in_scope=false açık oynamama bilgisidir ve süre/toplam sayımda sıfır olarak ele alınabilir; null katılım veya eksik çeyrek satırı sıfıra dönüştürülmez. Bilinen H1=0 kayıtları korunur.",
            "Kart sayımları sezonun en son yayınlanmış veri setine aittir; diğer sürümler sayıları şişirmez. Eşleşme player_id + aynı sezon + as_of_date_exclusive=game_date üzerinden yapılır; final sezon kartı sezon ortasında geçmiş kartı yerine kullanılamaz.",
            "Pencere 0 sezon içi; 5/10/20 yakın dönem özetidir. Son N oynanan maç ve son N kadro gözlemi ayrı örneklemlerdir; null istatistik 0 değildir, geçerli/eksik örnek sayıları ve ağırlıklar saklanır. Pencereler yeniden hesaplanmadı.",
            "Kart tarih denetimi pencere ilk/son gözlem ve son oynama gününü, 5/10/20 üye maç kimliklerini, önceki sezon yıllık kart bağını ve kaynağın güncel review üyeliğini inceler. Yayın manifesti/hash/profil kimlikleri aşağıda kaydedilir; her kart payload hash'ini yeniden hesaplayan tam okuyucu denetimi R03 okuma aşamasındadır.",
            "Arşivin bugün mevcut olması, verinin geçmişte canlı devrede yayınlandığının kanıtı değildir. Model girdisi oluştururken kronolojik maç günü kesiti ayrıca uygulanır. Q3/Q4 bu envanterde yalnız hedefin kapsamını denetlemek için okunur.",
            "Depth chart konum ve sıralama satırları mevcudiyeti ile tarihsel maç öncesi kullanılabilirlik ayrıdır. season_summary tam sezon özetidir; SourceOrder otomatik koç önceliği değildir. Toplanma tarihi ve manuel güncel düzen geçmişteki etkinlik tarihi sayılmaz.",
            "Sakatlık sebebi ve maç içi sakatlık modellemesi kapsam dışıdır. Bu rapor ham maç/kart/depth kayıtlarını değiştirmez; yalnız envanter raporunu saklar."
        };
        await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token))
        {
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
            foreach (var sql in new[] { RawSql, CardsSql, DepthSql }) await ReadCounts(sql, counts, token);
            await ReadCardDetails(counts, token);
            var manifests = await db.HistoricalPlayerDatasets.AsNoTracking()
                .Where(x => x.SeasonEndYear >= 2023 && x.SeasonEndYear <= 2026 && x.Status == "published")
                .OrderBy(x => x.SeasonEndYear).ThenBy(x => x.DatasetId)
                .Select(x => new { x.DatasetId, x.SeasonEndYear, x.SourceId, x.ProfileId, x.ReferencePublicationId, x.ManifestHash, x.ContractVersion })
                .ToArrayAsync(token);
            notes.AddRange(manifests.Select(x => $"Yayın kanıtı: sezon={x.SeasonEndYear}, dataset={x.DatasetId}, source={x.SourceId}, profile={x.ProfileId}, referencePublication={x.ReferencePublicationId}, contract={x.ContractVersion}, manifest={x.ManifestHash}."));
            await transaction.CommitAsync(token);
        }
        var seasons = counts.Select(pair => Season(pair.Key, pair.Value)).ToArray();
        var report = new H2DataInventoryReport(Guid.NewGuid(), $"R02 · Veri envanteri · 2022–2026 · {stamp:yyyy-MM-dd HH:mm} UTC",
            "H1/H2 süre, faul, tüm temel istatistikler, günlük oyuncu kartları, kadro ve depth chart kaynaklarının dört sezondaki kapsamını ve kronolojik kullanıma hazırlığını denetler. Altı araştırma sorusunun alan sözlüğünü çıkarır.",
            stamp, "completed", "data_inventory", Version, H2MinutesStudyProtocol.Current, seasons,
            Fields(), Findings(seasons), notes.AsReadOnly());
        var payload = JsonSerializer.Serialize(report, Json);
        var row = new H2DataInventoryReportRecord { Id = report.Id, IdempotencyKey = key, Title = report.Title,
            CreatedAt = stamp, PayloadJson = payload, PayloadHash = Hash(payload) };
        db.H2DataInventoryReports.Add(row);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "h2_data_inventory_reports_key_uq" })
        {
            db.Entry(row).State = EntityState.Detached;
            return Read(await db.H2DataInventoryReports.AsNoTracking().SingleAsync(x => x.IdempotencyKey == key, token));
        }
        return report;
    }

    public async Task<H2DataInventoryReport> LatestAsync(CancellationToken token) => Read(
        await db.H2DataInventoryReports.AsNoTracking().OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(token) ?? throw new KeyNotFoundException("Henüz veri envanteri raporu yok."));

    public async Task<H2DataInventoryReport?> FindAsync(Guid id, CancellationToken token)
    {
        var row = await db.H2DataInventoryReports.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token);
        return row is null ? null : Read(row);
    }

    private async Task ReadCounts(string sql, Dictionary<int, Dictionary<string, long>> counts, CancellationToken token)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql; command.CommandTimeout = 180;
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) counts[reader.GetInt32(0)][reader.GetString(1)] = reader.GetInt64(2);
    }

    private async Task ReadCardDetails(Dictionary<int, Dictionary<string, long>> counts, CancellationToken token)
    {
        // Full-history joins over wide card tables can spill hundreds of MB. Read narrow fields
        // from one indexed day batch at a time, comparing array IDs against a small game map.
        // Every batch shares the same read-only transaction/snapshot as the source counts.
        var games = new Dictionary<long, (DateOnly Day, int Year)>();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction(); command.CommandTimeout = 180;
            command.CommandText = "SELECT g.game_id,g.game_date,s.end_year::integer FROM nba.games g JOIN nba.seasons s USING(season_id) WHERE s.end_year BETWEEN 2023 AND 2026";
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) games.Add(reader.GetInt64(0), (reader.GetFieldValue<DateOnly>(1), reader.GetInt32(2)));
        }
        var days = new List<(long Dataset, DateOnly Day, int Year)>();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction(); command.CommandTimeout = 180;
            command.CommandText = """
                WITH selected AS(SELECT DISTINCT ON(season_end_year) dataset_id,season_end_year FROM ml.historical_player_datasets
                  WHERE status='published' AND season_end_year BETWEEN 2023 AND 2026 ORDER BY season_end_year,published_at DESC,dataset_id DESC)
                SELECT d.dataset_id,p.as_of_date_exclusive,d.season_end_year::integer FROM selected d
                JOIN ml.historical_player_days p USING(dataset_id) GROUP BY d.dataset_id,p.as_of_date_exclusive,d.season_end_year
                ORDER BY d.season_end_year,p.as_of_date_exclusive
                """;
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) days.Add((reader.GetInt64(0), reader.GetFieldValue<DateOnly>(1), reader.GetInt32(2)));
        }
        foreach (var season in counts.Values)
            foreach (var key in new[] { "card_member_violations", "card_cutoff_violations", "card_window_0", "card_window_5", "card_window_10", "card_window_20",
                "card_half_rows", "card_supported_half_rows", "card_missing_time_half_rows", "card_missing_h1_time_half_rows", "card_missing_h2_time_half_rows" })
                season[key] = 0;
        await using var batch = db.Database.GetDbConnection().CreateCommand();
        batch.Transaction = db.Database.CurrentTransaction!.GetDbTransaction(); batch.CommandTimeout = 180;
        batch.CommandText = """
            SELECT w.played_game_ids,w.roster_game_ids,w.window_size,w.first_observed_date,w.latest_observed_date,w.latest_played_date
            FROM ml.historical_player_days p
            JOIN ml.historical_player_windows w USING(player_day_id)
            WHERE p.dataset_id=@dataset AND p.as_of_date_exclusive=@day
            """;
        var dataset = batch.CreateParameter(); dataset.ParameterName = "dataset"; dataset.DbType = DbType.Int64; batch.Parameters.Add(dataset);
        var cutoff = batch.CreateParameter(); cutoff.ParameterName = "day"; cutoff.DbType = DbType.Date; batch.Parameters.Add(cutoff);
        await using var halves = db.Database.GetDbConnection().CreateCommand();
        halves.Transaction = db.Database.CurrentTransaction!.GetDbTransaction(); halves.CommandTimeout = 180;
        halves.CommandText = """
            SELECT h.scope,h.seconds_played_valid_games,h.seconds_played_missing_games
            FROM ml.historical_player_days p JOIN ml.historical_player_window_halves h USING(player_day_id)
            WHERE p.dataset_id=@dataset AND p.as_of_date_exclusive=@day
            """;
        var halfDataset = halves.CreateParameter(); halfDataset.ParameterName = "dataset"; halfDataset.DbType = DbType.Int64; halves.Parameters.Add(halfDataset);
        var halfCutoff = halves.CreateParameter(); halfCutoff.ParameterName = "day"; halfCutoff.DbType = DbType.Date; halves.Parameters.Add(halfCutoff);
        foreach (var day in days)
        {
            token.ThrowIfCancellationRequested(); dataset.Value = day.Dataset; cutoff.Value = day.Day;
            var season = counts[day.Year];
            await using (var reader = await batch.ExecuteReaderAsync(token))
            {
                while (await reader.ReadAsync(token))
                {
                    bool Invalid(long id) => !games.TryGetValue(id, out var game) || game.Year != day.Year || game.Day >= day.Day;
                    var played = reader.IsDBNull(0) ? [] : reader.GetFieldValue<long[]>(0);
                    var roster = reader.IsDBNull(1) ? [] : reader.GetFieldValue<long[]>(1);
                    if (played.Any(Invalid) || roster.Any(Invalid)) season["card_member_violations"]++;
                    season[$"card_window_{reader.GetInt16(2)}"]++;
                    if (Enumerable.Range(3, 3).Any(i => !reader.IsDBNull(i) && reader.GetFieldValue<DateOnly>(i) >= day.Day)) season["card_cutoff_violations"]++;
                }
            }
            halfDataset.Value = day.Dataset; halfCutoff.Value = day.Day;
            await using (var reader = await halves.ExecuteReaderAsync(token))
            {
                while (await reader.ReadAsync(token))
                {
                    season["card_half_rows"]++;
                    if (reader.GetInt32(1) > 0) season["card_supported_half_rows"]++;
                    if (reader.GetInt32(2) > 0)
                    {
                        season["card_missing_time_half_rows"]++;
                        season[reader.GetString(0) == "H1" ? "card_missing_h1_time_half_rows" : "card_missing_h2_time_half_rows"]++;
                    }
                }
            }
        }
    }

    private static H2DataInventoryReport Read(H2DataInventoryReportRecord row)
    {
        if (Hash(row.PayloadJson) != row.PayloadHash) throw Corrupt();
        H2DataInventoryReport? value;
        try { value = JsonSerializer.Deserialize<H2DataInventoryReport>(row.PayloadJson, Json); }
        catch (JsonException) { throw Corrupt(); }
        if (value is null || value.Id != row.Id || value.Title != row.Title || value.CreatedAt != row.CreatedAt
            || value.Status != "completed" || value.Version != Version || value.ReportType != "data_inventory"
            || value.Protocol is null || JsonSerializer.Serialize(value.Protocol, Json) != JsonSerializer.Serialize(H2MinutesStudyProtocol.Current, Json)
            || string.IsNullOrWhiteSpace(value.Purpose) || value.Seasons is null || value.Seasons.Any(x => x is null)
            || !value.Seasons.Select(x => x.SeasonEndYear).SequenceEqual(H2MinutesStudyProtocol.Current.SeasonEndYears)
            || value.Fields is null || value.Findings is null || value.Notes is null || value.Notes.Any(x => x is null)
            || value.Seasons.Any(x => x.Metrics is null || x.Metrics.Count == 0 || x.Checks is null
                || x.Metrics.Any(m => m is null || m.Value < 0 || string.IsNullOrWhiteSpace(m.Key) || string.IsNullOrWhiteSpace(m.Label) || m.Unit is null || m.Note is null)
                || x.Metrics.Select(m => m.Key).Distinct().Count() != x.Metrics.Count || x.Checks.Any(c => !ValidCheck(c)))
            || value.Fields.Any(x => x is null || !States.Contains(x.Status) || string.IsNullOrWhiteSpace(x.Id)
                || string.IsNullOrWhiteSpace(x.Question) || string.IsNullOrWhiteSpace(x.Title) || string.IsNullOrWhiteSpace(x.Source) || string.IsNullOrWhiteSpace(x.Detail))
            || value.Findings.Any(x => !ValidCheck(x))) throw Corrupt();
        var keys = value.Seasons[0].Metrics.Select(x => x.Key).Order().ToArray();
        if (value.Seasons.Any(s => !s.Metrics.Select(x => x.Key).Order().SequenceEqual(keys))) throw Corrupt();
        return value;
    }
    private static bool ValidCheck(H2InventoryCheck? value) => value is not null && States.Contains(value.Status)
        && !string.IsNullOrWhiteSpace(value.Id) && !string.IsNullOrWhiteSpace(value.Title)
        && !string.IsNullOrWhiteSpace(value.Source) && !string.IsNullOrWhiteSpace(value.Detail)
        && value.ObservedCount is not < 0 && value.ExpectedCount is not < 0;
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static H2MinutesStudyConflictException Corrupt() => new("Saklanan veri envanterinin sürümü/doğrulaması geçersiz; kayıt değiştirilmeden incelenmelidir.");
}
