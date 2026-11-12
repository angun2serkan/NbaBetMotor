using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Infrastructure.Models;

public sealed partial class H2DataInventoryService
{
    private static H2InventorySeason Season(int year, Dictionary<string, long> counts)
    {
        long N(string key) => counts.GetValueOrDefault(key);
        var metrics = new List<H2InventoryMetric>();
        void M(string key, string label, string unit, string note) => metrics.Add(new(key, label, N(key), unit, note));
        M("scored_games", "Review dışlandıktan sonra test kapsamındaki maç", "maç", "01.01.2023 ve sonrası; final ve normal sezon. Model testi henüz çalıştırılmadı.");
        M("game_days", "Test kapsamındaki maç günü", "gün", "Kaynağın game_date alanındaki ayrı gün sayısı.");
        M("h1_listed_player_games", "Q1/Q2 ham satırı bulunan oyuncu-maç", "oyuncu-maç", "En az bir ilk yarı çeyrek satırı mevcut. Geniş kadro arşivi ile ayrı payda.");
        M("h1_complete_player_games", "H1 süresi 0–720 sn/çeyrek sınırına uygun gözlem", "oyuncu-maç", "Her iki ilk yarı çeyreğinin süresi 0–720 saniye aralığında biliniyor veya çelişkisiz oynamadı bilgisi açıkça false. Eksik satır 0 sayılmaz; aralık dışı süre geçerli kapsamdan çıkarılır, kaynak değiştirilmez.");
        M("h2_complete_player_games", "H2 süresi 0–720 sn/çeyrek sınırına uygun gözlem", "oyuncu-maç", "Q3 ve Q4 için ayrı ayrı 0–720 saniye sınırı ve çelişkisiz açık oynamadı kuralı geçerlidir. Yalnız hedef kapsamı denetimidir, girdi değildir. Aralık dışı kaynak süreleri düzeltilmez.");
        M("h1_zero_player_games", "Bilinen H1=0 gözlemi", "oyuncu-maç", "İki çeyrek de biliniyor ve toplam 0; bu oyuncular otomatik elenmez. Çeyrek satırı olmayan DNP bu sayıya eklenmedi.");
        M("matched_h1_card_player_games", "H1 çeyrek gözlemiyle aynı gün kart eşleşmesi", "oyuncu-maç", "İlk yarı ham gözlemi olan oyuncu, aynı sezon ve maç günü kesitindeki yayınlanmış günlük kartla eşleşir. Bu sayı kartın tüm kalite kontrollerinden geçtiği anlamına gelmez.");
        M("review_excluded_games", "Review nedeniyle dışlanan maç", "maç", "Güncel review durumu approved olmayan tüm maçlar; KeepsApprovedData istisnası uygulanmaz.");
        M("catalogue_games", "Normal sezon kataloğundaki maç", "maç", "Kaynak sezon üyeliği ve counts_toward_regular_season esas alınır.");
        M("final_games", "Tamamlanan normal sezon maçı", "maç", "Review dahil arşiv sayısı; tarihe göre başlangıç filtresinden önce.");
        M("warmup_games", "Puanlama öncesi aynı sezon ısınma maçı", "maç", "01.01.2023 öncesi final, review dışı; ileride aynı sezon eğitim geçmişinde kullanılabilir.");
        M("roster_player_games", "Geniş maç kadrosu arşiv gözlemi", "oyuncu-maç", "game_players tüm katılım durumları: played/dnp/dnd/inactive/unknown. Bu kayıtların tümü devre adayı kabul edilmedi; R03 kaynak kadroyu normalize eder.");
        M("roster_players", "Geniş kadro arşivindeki farklı oyuncu", "oyuncu", "Test kapsamındaki maçlarda distinct player_id.");
        M("roster_unknown_status", "Arşiv katılım durumu unknown", "oyuncu-maç", "Bilinmeyen durum 0 dakika veya kadro dışı olarak yorumlanmaz.");
        M("h1_paired_player_games", "Her iki H1 ham çeyrek satırı bulunan", "oyuncu-maç", "Süre veya istatistik null olabilir; H1 bilinen süre sayısı ayrıca gösterilir.");
        M("h2_listed_player_games", "Q3/Q4 ham satırı bulunan oyuncu-maç", "oyuncu-maç", "Yalnız hedef arşiv kapsamı; devre adayını belirlemek için kullanılmaz.");
        M("h1_unlisted_inactive_dnd", "H1 ham satırı olmayan inactive/dnd arşiv gözlemi", "oyuncu-maç", "Maç sonu arşiv durumudur; devrede bilinmiş oyuncu uygunluğu olarak kullanılmaz.");
        M("h1_unlisted_other", "H1 ham satırı olmayan diğer arşiv gözlemi", "oyuncu-maç", "DNP dahil; çeyrek UI gösterimi ile ham depolama ayrı olabilir. R03 mevcut katılım/sunum sözleşmesini kullanır.");
        M("h1_complete_stats", "H1 temel istatistikleri tam çeyrek gözlemi", "oyuncu-maç", "FGM/FGA/3PM/3PA/FTM/FTA/ORB/DRB/TRB/AST/STL/BLK/TOV/PF/PTS; açık oynamadı false sıfır sayılabilir.");
        M("h1_complete_participation", "Q1 ve Q2 katılım bilgisi bilinen", "oyuncu-maç", "Her iki ham çeyrekte participated_in_scope null değil.");
        M("quarter_nonappearance_conflicts", "Oynamadı bilgisiyle pozitif istatistik çelişkisi", "çeyrek satırı", "participated_in_scope=false iken süre veya temel istatistik pozitif; bu satır bilinen süre/sıfır kapsamına alınmaz, beklenen 0.");
        M("quarter_invalid_seconds", "0–720 saniye sınırı dışındaki çeyrek süresi", "çeyrek satırı", "Q1–Q4 ham oyuncu kaydında nonnull SecondsPlayed < 0 veya > 720. Bu satırlar H1/H2 geçerli süre kapsamına girmez; arşivde korunur ve R03 öncesi incelenir. Beklenen 0; null ölçümler bu sayıya dahil değildir.");
        M("h1_complete_games", "Listelenen H1 oyuncu süreleri tam maç", "maç", "En az bir ilk yarı çeyrek gözlemi vardır ve ilk yarıda ham satırı bulunan tüm oyuncuların iki çeyrek süresi bilinir. Geniş kadrodaki satırsız DNP için sıfır varsayılmaz.");
        M("h2_complete_games", "Listelenen H2 hedef süreleri tam maç", "maç", "Q3/Q4 ham satırı bulunan tüm oyuncu hedefleri bilinir. Aday eşleştirme ve takım toplamı kabulü R03'tedir.");
        M("h1_team_score_games", "İki takımın H1 skor satırları tam maç", "maç", "İki takım × Q1/Q2 = dört nonnull PTS satırı; devre farkı buradan türetilebilir.");
        M("published_datasets", "Yayınlanmış tarihsel günlük kart veri seti", "veri seti", "Tüm sürümler sayılır. Özellik satırı sayımları yalnız en son published_at/dataset_id veri setine aittir.");
        M("selected_dataset_id", "Envanterde seçilen kart veri seti kimliği", "kimlik", "0 yayınlanmış veri seti olmadığını gösterir; bir performans ölçümü değildir.");
        M("card_player_days", "Seçili veri setinde oyuncu-gün kartı", "oyuncu-gün", "Oyuncu-maç değildir; o gün maçı olmayan oyuncular da günlük evrende bulunabilir.");
        M("card_game_days", "Kart kaydı bulunan farklı kesit günü", "gün", "as_of_date_exclusive; yalnız test kapsamı değil yayınlanan veri setinin tamamı.");
        M("card_ready_days", "Ready günlük kart kontrol noktası", "gün", "Seçili veri setinin tamamında status=ready olan gün.");
        M("card_expected_player_days", "Yayın manifestinde beklenen oyuncu-gün", "oyuncu-gün", "Seçili veri setinin kayıtlı ExpectedPlayerDayCount değeri.");
        foreach (var w in new[] { 0, 5, 10, 20 }) M($"card_window_{w}", w == 0 ? "Sezon içi kart pencere satırı" : $"Son {w} kart pencere satırı", "satır", "Her oyuncu-gün için bir pencere; H1/H2 ayrı alt satırlardadır.");
        M("card_half_rows", "Kart H1/H2 alt satırı", "satır", "Her oyuncu-gün için dört pencere × iki yarı = sekiz beklenen satır.");
        M("card_supported_half_rows", "En az bir geçerli süre örneği olan kart alt satırı", "satır", "SecondsPlayed.ValidGames > 0. Örnek sayısı tam ve eşit varsayılmaz.");
        M("card_zero_history_days", "Sezon içi kullanılabilir geçmişi sıfır kart günü", "oyuncu-gün", "IncludedPlayerGames=0. Sezon başı/yeni oyuncu kaydı olabilir; eksik ham sezon verisi anlamına gelmez.");
        M("card_missing_time_half_rows", "En az bir eksik süre örneği olan kart alt satırı", "satır", "SecondsPlayed.MissingGames > 0; null ölçüm 0'a çevrilmez.");
        M("card_missing_h1_time_half_rows", "Eksik H1 süre örneği olan kart alt satırı", "satır", "Scope=H1 ve SecondsPlayed.MissingGames > 0; dört pencere içinde aynı eski maç birden fazla kart gününü etkileyebilir.");
        M("card_missing_h2_time_half_rows", "Eksik H2 süre örneği olan kart alt satırı", "satır", "Scope=H2 ve SecondsPlayed.MissingGames > 0; oyuncu veya ham maç adedi değildir.");
        M("card_cutoff_violations", "Kart pencere tarih kesiti ihlali", "pencere", "İlk/son gözlem veya son oynama tarihi kart gününe eşit/sonra; beklenen 0.");
        M("card_member_violations", "Kart pencere üye maç tarihi/sezon ihlali", "pencere", "5/10/20 üye maç kimliği yok, başka sezon veya kart günü ve sonrası; beklenen 0. Sezon içi üye kimlikleri kaynak kataloğundan türetilir.");
        M("card_source_review_games", "Kart kaynağında dışlanmamış güncel review maçı", "kaynak-maç", "Seçili dondurulmuş kaynağın bugün review isteyen maçı kullanması; beklenen 0. Eski kaynağın güncel review ile yeniden eşleştirilmesi gerekir.");
        M("card_full_review_policy_datasets", "Tam review dışlama sözleşmeli seçili veri seti", "veri seti", "exclude_review_games_v2 + historical-player-day-v2; seçili set varsa beklenen 1.");
        M("matched_card_player_games", "Geniş kadro arşiviyle aynı gün kart eşleşmesi", "oyuncu-maç", "Geniş game_players evreni ile exact gün/sezon/player_id eşleşmesi; nihai model adayı kapsamı değildir.");
        M("unmatched_card_no_prior", "Kartı eşleşmeyen, aynı sezonda önceki gözlemi olmayan", "oyuncu-maç", "Geniş kadro evreninde aynı gün kartı yok ve daha eski aynı sezon nonreview kadro gözlemi yok. İlk sezon görünümü olabilir; eksik maç arşivi anlamına gelmez. İlk görünümde annual/günlük kart seçimi R03'tedir.");
        M("card_invalid_annual_links", "Önceki sezon yıllık kart bağı ihlali", "oyuncu-gün", "Bağlı annual kart farklı oyuncuya veya önceki sezon dışına ait; beklenen 0.");
        M("annual_card_versions", "Yıllık kart kayıt/sürüm sayısı", "kayıt", "Aynı oyuncunun birden fazla sürümü olabilir. Sezon sonu kartı o sezonun geçmiş günlerinde kullanılamaz.");
        M("annual_card_players", "Yıllık kartı bulunan farklı oyuncu", "oyuncu", "Distinct player_id; günlük geçmiş kartı kapsamasıyla aynı kavram değildir.");
        M("legacy_daily_states", "Alternatif günlük durum tablosu kaydı", "kayıt", "player_season_daily_states; bu tablo boş olsa da historical_player_days yayınları bulunabilir.");
        M("team_seasons", "Takım-sezon kimliği", "takım", "Kanonik team_seasons; oyuncu kimlikleri ve maçtaki takım bağı FK ile bağlıdır.");
        M("depth_teams", "Güncel depth chart bulunan takım", "takım", "Arşiv mevcudiyeti; geçmiş maç öncesi geçerli öncelik kanıtı değildir.");
        M("depth_versions", "Depth chart içerik sürümü", "sürüm", "Sezondaki tüm kayıtlı içerik sürümleri.");
        M("depth_season_summary_teams", "Tam sezon özeti türündeki chart", "takım", "season_summary, tarihsel maç öncesi rol/sıralama yerine otomatik kullanılamaz.");
        M("depth_current_snapshot_teams", "Güncel kesit türündeki chart", "takım", "current_snapshot; geçmiş etkinlik tarihi ayrıca doğrulanmalıdır.");
        M("depth_position_entries", "Güncel chart pozisyon satırı", "satır", "Bir oyuncu birden fazla pozisyonda olabilir; benzersiz oyuncu sayısı değildir.");
        M("depth_distinct_team_players", "Chart takım-oyuncu bağı", "takım-oyuncu", "Takım içinde distinct player_id; sezonda takımlar arasında tekrar olabilir.");
        M("depth_layout_entries", "Güncel manuel düzen pozisyon satırı", "satır", "DisplayOrder; geçmiş maç öncesi etkinliğini ispatlayan tarih yoksa doğrudan girdi olamaz.");

        var checks = new List<H2InventoryCheck>();
        void Coverage(string id, string title, string source, string detail, long observed, long expected) => checks.Add(new(id, title,
            expected == 0 ? "unavailable" : observed == expected ? "ready" : "attention", source, detail, observed, expected));
        Coverage("h1_raw", "H1 çeyrek süresi ve tüm temel istatistikler", "nba.player_box_scores scope_no=1,2",
            "Payda en az bir H1 ham satırı bulunan oyuncu-maçtır. Her çeyrek 0–720 saniye sınırında olmalı; aralık dışı süre geçerli kapsamdan çıkarılır ve ayrı bulguda sayılır. Satırsız geniş kadro kayıtları otomatik eksik veri veya sıfır süre değildir; R03 devre girdisi normalizasyonunu yapar.",
            Math.Min(N("h1_complete_player_games"), N("h1_complete_stats")), N("h1_listed_player_games"));
        Coverage("h2_target", "Q3+Q4 hedef arşivi", "nba.player_box_scores scope_no=3,4", "Yalnız H2 ham gözlem paydası. Q3 ve Q4 ayrı ayrı 0–720 saniye sınırına uymalı; aralık dışı süreler geçerli kapsamdan çıkarılıp ayrı bulguda sayılır. Tahmin anı girdisine alınmayacak; gerçekleşen hedef sonradan karşılaştırılır.", N("h2_complete_player_games"), N("h2_listed_player_games"));
        checks.Add(new("quarter_time_range", "Çeyrek süresi 0–720 saniye aralığı denetimi",
            N("h1_listed_player_games") + N("h2_listed_player_games") == 0 ? "unavailable" : N("quarter_invalid_seconds") > 0 ? "attention" : "ready",
            "nba.player_box_scores scope_no=1,2,3,4 / seconds_played",
            "Non-null oyuncu çeyrek süresi 0–720 saniye aralığında olmalıdır. Aralık dışı kayıtlar H1/H2 geçerli süre sayımına alınmaz. Ham veri otomatik onarılmaz; ilgili maç/kaynak R03 öncesinde incelenmelidir. Sayılan çeyrek satırları oyuncu-maç sayısı değildir.", N("quarter_invalid_seconds"), 0));
        Coverage("halftime_score", "Devre skor farkını türetme kaynağı", "nba.team_box_scores scope_no=1,2", "İki takımın Q1/Q2 PTS satırları; fark R03/R09'da hesaplanabilir.", N("h1_team_score_games"), N("scored_games"));
        Coverage("card_match", "H1 ham gözlemlerinin günlük kart eşleşmesi", "ml.historical_player_days + nba.games.game_date", $"Aynı player_id/sezon/kesit günü; veri seti yoksa yıllık sezon sonu kartı yerine konmaz. Geniş kadro evrenindeki {N("unmatched_card_no_prior")} kart eşleşmeyen gözlem, oyuncunun aynı sezondaki ilk görünümüdür; bu durum eksik maç arşivi demek değildir. R03 ilk görünüm kart seçimini kurar.", N("matched_h1_card_player_games"), N("h1_listed_player_games"));
        var p = N("card_player_days");
        var complete = p > 0 && N("card_expected_player_days") == p && N("card_half_rows") == p * 8
            && new[] { 0, 5, 10, 20 }.All(w => N($"card_window_{w}") == p);
        checks.Add(new("card_structure", "Dört kart penceresi ve H1/H2 alt satırları", p == 0 ? "unavailable" : complete ? "ready" : "attention",
            "ml.historical_player_windows / historical_player_window_halves", "Sezon içi + 5 + 10 + 20 birlikte depolanmıştır. Örnek/eksik örnek sayıları korunur; hangi pencerelerin modelde kullanılacağı sonraki deney konusudur.", N("card_half_rows"), p * 8));
        checks.Add(new("card_metric_support", "Kart süre metriğinin geçerli/eksik örnek kapsamı", p == 0 ? "unavailable" : N("card_missing_time_half_rows") > 0 ? "attention" : "ready",
            "ml.historical_player_window_halves.SecondsPlayed.ValidGames/MissingGames",
            $"H1 {N("card_missing_h1_time_half_rows")}, H2 {N("card_missing_h2_time_half_rows")} alt satırda en az bir geçmiş süre örneği eksik. Bu tüm arşivin kullanılamaz olduğu anlamına gelmez; geçerli/eksik örnek paydası korunmalı, null sıfıra çevrilmemeli. Satır sayısı oyuncu/maç adedi değildir.", N("card_missing_time_half_rows"), 0));
        var violations = N("card_cutoff_violations") + N("card_member_violations") + N("card_invalid_annual_links") + N("card_source_review_games");
        checks.Add(new("card_chronology", "Kart kesit tarihi, üye maç ve review denetimi", p == 0 ? "unavailable" : violations == 0 && N("card_full_review_policy_datasets") == 1 ? "ready" : "attention",
            "Kart tarih alanları, pencere üye maç kimlikleri, source katalog ve annual bağı", "İhlal sayısı sıfır olmalı; kart günü ve sonraki maçlar geçmişe giremez. Bu kontrol arşiv manifestinin tamamını yeniden hesaplamaz; R03 typed reader payload denetimini uygular.", violations, 0));
        checks.Add(new("depth_history", "Pozisyon/hiyerarşi arşivi ve tarihsel kullanım", N("depth_teams") == 0 ? "unavailable" : "attention",
            "nba.team_depth_charts / versions / entries / layout_entries", "Chart mevcudiyeti sayıldı. Tam sezon SourceOrder ve güncel DisplayOrder geçmişteki koç önceliği olarak kabul edilmedi. Maç öncesi geçerli sıralama kaynağını R03/R05'te bağlamak gerekir.", N("depth_teams"), N("team_seasons")));
        checks.Add(new("roster_normalization", "Devre aday kadrosunun kaynak eşleştirmesi", N("roster_player_games") == 0 ? "unavailable" : "derivable",
            "nba.game_players + Q1/Q2 katılım/oyuncu satırları", "Geniş arşiv ve çeyrek sunumu ayrıdır. Maç sonu oynadı/oynamadı durumu devre uygunluğu yerine kullanılmaz. H1=0 oyuncuları korunarak R03'te aday kimliği kurulacak.", N("roster_player_games"), null));
        return new(year, metrics.AsReadOnly(), checks.AsReadOnly());
    }

    private static IReadOnlyList<H2InventoryField> Fields() => new H2InventoryField[]
    {
        new("identity", "H01", "Oyuncu, takım-sezon, maç günü ve çeyrek katılım kimliği", "ready", "nba.game_players; games.game_date; player_box_scores.player_id/team_season_id/scope_no/participated_in_scope", "Kimlik FK'leri mevcut. Geniş kadro ile çeyrek gözlem ayrı; R03 tahmin adayı kurar. Sıfır süre oynama olasılığını sıfırlamaz."),
        new("past_halves", "H01", "Geçmiş H1/H2 ortalamaları, ağırlıklar ve örnek sayıları", "ready", "ml.historical_player_windows (0/5/10/20); historical_player_window_halves Scope=H1/H2, SecondsPlayed/MinutesPlayed", "Total, PerGame, WeightedPerGame, ValidGames, MissingGames, WeightSum, EffectiveGames depolanır. Varlık/kapsam sezon tablosundadır; H1-H2 ilişki araştırması R04'tedir."),
        new("trend", "H02", "Yakın dönem değişimi, takım stinti ve rol", "derivable", "Dört kart penceresi; TeamStintsJson; LatestObserved/PlayedDate; StarterFrequency; Participation; H2TimeShare", "Pencere farkı/eğim ve H1/H2 trendi hesaplanabilir; eğim henüz ölçülmedi. Oynamama sebebi araştırılmaz. Kaynak kadro yokluğu ile rol değişimi R05'te ele alınacak."),
        new("hierarchy", "H02", "Pozisyon sırası ve eksik oyuncu fırsatı", "attention", "nba.team_depth_chart_entries.PositionCode/SourceOrder; layout_entries.PositionCode/DisplayOrder; game_players", "Mevcut hiyerarşi kaynakları envanterlendi. season_summary ve güncel düzenin maç öncesi geçerliliği otomatik varsayılmadı; boşalan sürenin ağırlıklı dağılımı bu adımda yapılmaz."),
        new("h1_anomaly", "H03", "Bu maçın H1 süresinin kendi geçmişinden farkı", "derivable", "Q1+Q2 SecondsPlayed; günlük kart Scope=H1 SecondsPlayed.PerGame/WeightedPerGame", "H1 farkı ve oranı türetilebilir. Kart günlük kesiti maç gününe eşit, içerdiği geçmiş maçlar daha eski olmalı. Anomali ve H2 ilişkisi R06'dadır."),
        new("fouls", "H04", "İlk yarı faulleri ve oyuncunun normal faul profili", "derivable", "Q1/Q2 player_box_scores.Pf; kart H1/H2 Pf ve SecondsPlayed", "Q1+Q2 PF ile geçmiş faul/süre karşılaştırılır; faul × rol × H1 etkileşimleri R07'de ölçülecek. Sabit ceza uydurulmadı."),
        new("all_stats", "H05", "Tüm H1 temel istatistikler ve oyuncunun kendi normali", "derivable", "FGM/FGA/3PM/3PA/FTM/FTA/ORB/DRB/TRB/AST/STL/BLK/TOV/PF/PTS; kart H1 aynı metrikler ve örnek sayıları", "Q1+Q2 toplamları ve dakikaya/şuta göre fırsat düzeltmesi üretilebilir. Oyuncu katkı skoru, korelasyon ve ağırlıklar R08'de veriden araştırılacak; sadece sayı katkısına indirgenmez."),
        new("margin_role", "H06", "Devre skor farkı × rol", "derivable", "team_box_scores Q1/Q2 Pts; game_players.TeamSeasonId; kart StarterFrequency/H2TimeShare ve tarihsel geçerli hiyerarşi", "Takım açısından işaretli devre farkı ve rol etkileşimi R09'da kurulacak. Maç sonu farkı, Q3/Q4 ve sezon sonu rol özeti girdiye sızamaz.")
    };

    private static IReadOnlyList<H2InventoryCheck> Findings(IReadOnlyList<H2InventorySeason> seasons)
    {
        var result = new List<H2InventoryCheck>();
        foreach (var season in seasons)
            foreach (var check in season.Checks.Where(x => x.Status is "attention" or "unavailable"))
                result.Add(check with { Id = $"{season.SeasonEndYear}_{check.Id}", Title = $"{season.SeasonEndYear - 1}–{season.SeasonEndYear}: {check.Title}" });
        result.Add(new("next_r03", "Sonraki adım: devre girdisi ve aday kadroyu oluşturma", "derivable", "R03",
            "Bu rapor alan ve kaynak kapsamını sabitler. Eksik günlük yayınlar, normalize kadro/çeyrek eşleştirmesi ve tarihsel depth geçerliliği R03 girişinde ele alınmalı; yeni test tanımı kaydetmek model eğitimini başlatmaz."));
        return result.AsReadOnly();
    }
}
