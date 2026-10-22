# Basketball Reference depth chart geliştirme planı

Tarih: 21 Ekim 2026

Durum: İlk sürüm uygulandı. 18 geliştirme adımı, migration, backend ve UI kontrolleri tamamlandı. `20261021203007_AddDepthCharts` yerel uygulama veritabanına uygulandı; API yeniden başlatılıp gerçek kapsam sorguları doğrulandı. Toplu kaynak çekimi henüz başlatılmadı.

Box-score kaydı bulunan her sezonun bütün NBA takımları için Basketball Reference depth chart sayfaları çekilecek. Takımın kendisine ait box-score bulunması şart olmayacak. Veriler mevcut takım ve oyuncu kimliklerine bağlanacak; eksik takım-sezon kayıtları keşifle oluşturulacak, kaynak HTML, başarılı sürümler ve başarısız denemeler korunacak. Geliştirme sırası veritabanı, backend, ardından UI olacak.

## Başlangıç veri kapsamı

Yerel PostgreSQL üzerinde salt okunur sorguyla doğrulanan kapsam:

| Sezon | Bitiş yılı | Box-score bulunan takım | Takım box-score kaydı bulunan maç |
| --- | --- | --- | --- |
| 2022–23 | 2023 | 30 | 1229 |
| 2023–24 | 2024 | 30 | 1224 |
| 2024–25 | 2025 | 30 | 1227 |
| 2025–26 | 2026 | 30 | 1223 |
| 2026–27 | 2027 | 6 | 3 |

Bu başlangıç sayıları `games.counts_toward_regular_season=true` ve `team_box_scores.scope_no=0` koşullarıyla ham tablolardan hesaplandı. Tam sezonun eksiksiz veya tüm istatistiklerin onaylanmış olduğunu göstermez. Geliştirme öncesindeki son migration `20261016193358_ProtectApprovedStatsOnReviewReset` idi.

Kesinleşen kapsam, en az bir kayıtlı normal sezon box-score'u bulunan her sezonun bütün NBA takımlarıdır. Mevcut 126 takım-sezon kaydı hedef kapsamının tamamı kabul edilmeyecek. Özellikle 2026–27'nin kalan takımları kaynak üzerinden keşfedilecek ve eksik `team_seasons` kayıtları oluşturulacak. Sezon uygunluğu veritabanından, sezonun tam takım listesi ise doğrulanan lig sezonu kataloğundan hesaplanacak; sezon başına takım sayısı uygulamaya sabit yazılmayacak.

`seasons` kaydı tek başına veri varlığını kanıtlamaz; mevcut scraper sezonu işin başında oluşturuyor. `team_seasons` da işlenen maçlara göre oluşabildiği için sezonun bütün lig takımlarıyla eş anlamlı değildir.

## Kaynak verisinin anlamı

Kaynak adresi sezonun tarihsel Basketball Reference takım koduyla oluşturulacak:

```text
https://www.basketball-reference.com/teams/{bref_code}/{season_end_year}_depth.html
```

[2022–23 Lakers](https://www.basketball-reference.com/teams/LAL/2023_depth.html) ve [2023–24 Celtics](https://www.basketball-reference.com/teams/BOS/2024_depth.html) sayfaları PG, SG, SF, PF ve C grupları altında oyuncular ile MP, Pts, Reb, Ast ve WS alanlarını gösteriyor. Lakers örneğinde aynı sezonda takımda farklı dönemlerde bulunmuş oyuncular birlikte listeleniyor. Veriler `season_summary` olarak saklanıyor. Düzen, oyuncuların kaynakta görünme sırasıdır; ilk satıra otomatik olarak “ilk beş” veya “aktif kadro” anlamı yüklenmez.

Altı gerçek sayfa HTTP 200 ile kaydedildi: 2023 ve 2027 lig sezonları; LAL 2023, BOS 2024, BOS 2027 ve CHI 2027 depth chart sayfaları. Tam HTML'ler sıkıştırılmış fixture olarak, URL/HTTP durumu/SHA256/zaman bilgileri [kaynak manifestiyle](../../tests/NbaBetMotor.Scraping.Verification/Fixtures/DepthCharts/manifest.json) saklanıyor. Parser doğrulaması bu gerçek dosyaları çevrimdışı kullanıyor.

Takım keşfi lig sezonu sayfasındaki `table#confs_standings_E` ve `table#confs_standings_W` bölümlerinin `team_name` bağlantılarını kullanır. Liste, `divs_standings_E/W` takım kümeleriyle karşılaştırılır; takım sayısı sabitlenmez. Doğrulanan iki gerçek sezonda 30'ar takım vardır. Canonical URL, H1, sezon yılı, kaynak alan adı ve tekrarlar kontrol edilir. Tek takvim ayı veya playoff tablosu tam katalog sayılmaz; eksik bölüm veya uyuşmazlık keşif hatasıdır.

Chart yapısı `div#div_depth_chart` altında `div#depth_chart_1`–`depth_chart_5` kutularıdır. Her kutunun `table/caption` etiketi pozisyonu, tek `td` içindeki sıralı `a` ve `span` çiftleri oyuncu kimliği ile istatistik metnini verir. Tamamlanmış LAL 2023 örneğinde 24, BOS 2024'te 19 oyuncu vardır. BOS 2027'nin SF grubu boştur; CHI 2027'nin beş grubu da boştur. Beş pozisyonun yapısı mevcutsa bu durum geçerli boş sezonsal veridir; eksik pozisyon kutusu, engel sayfası veya bozuk oyuncu/istatistik eşleşmesiyle karıştırılmaz. Kaynak MP yuvarlanmış sezon dakikası, Pts/Reb/Ast maç başına değerlerdir; WS negatif olabilir.

`fetched_at` sistemin sayfayı aldığı zamandır. Kaynağın geçerli olduğu maç tarihi veya oyuncunun takıma giriş tarihi olarak kullanılmayacak. Bugün alınan bir sezon özeti, o sezonun daha önceki maçlarında bilinen kadro gibi model girdilerine bağlanmayacak. Yeni kaydedilen sürümler yalnız sistemin gözlem geçmişini oluşturur; geçmiş günlerin kadrolarını geriye dönük olarak sağlamaz.

## Veritabanı tasarımı

Mevcut `seasons`, `franchises`, `team_seasons`, `players`, `scrape_runs` ve `source_snapshots` kullanılacak. Beş yeni tablo ve `scrape_runs` üzerinde iş türü alanı öneriliyor. DDL ve EF mapping bu sözleşmeye göre geliştirilecek.

### team_depth_charts

Her takım-sezon için en son başarılı yayına işaret eden tek kayıt:

| Alan | Tip ve kural | Amaç |
| --- | --- | --- |
| `team_season_id` | bigint PK ve FK → `team_seasons` | Takım ve sezon kimliği |
| `current_version_id` | bigint NOT NULL | Kullanıcıya gösterilen başarılı sürüm |
| `last_successful_snapshot_id` | bigint FK → `source_snapshots`, NOT NULL | Son başarılı doğrulamanın kaynağı |
| `created_at`, `updated_at` | timestamptz NOT NULL | İlk oluşturulma ve son başarılı yayın/doğrulama |

`(team_season_id, current_version_id)` birlikte `team_depth_chart_versions(team_season_id, version_id)` değerine FK olacak. Böylece başka takımın sürümü güncel kayıt yapılamaz. Başarısız denemede bu kayıt değişmez; son denemenin sonucu takip tablosundan okunur. İlk başarısız deneme, içi boş bir başarılı kayıt oluşturmaz.

### team_depth_chart_versions

Başarıyla ayrıştırılmış, değişmez içerik sürümleri:

| Alan | Tip ve kural | Amaç |
| --- | --- | --- |
| `version_id` | bigint identity PK | Sürüm kimliği |
| `team_season_id` | bigint FK → `team_seasons`, NOT NULL | Sürümün takımı ve sezonu |
| `source_snapshot_id` | bigint FK → `source_snapshots`, NOT NULL | Bu sürümü ilk oluşturan HTML |
| `parser_version` | text NOT NULL | İçeriği üreten parser sürümü |
| `content_sha256` | text NOT NULL, SHA256 biçimi | Normalize edilmiş chart içeriği |
| `chart_kind` | text NOT NULL, ilk sürüm `season_summary` | Verinin anlamı |
| `warnings_json` | jsonb NOT NULL, varsayılan `[]` | Satır/alan kimliği ve ham değer içeren kalite uyarıları |
| `created_at` | timestamptz NOT NULL | Sürümün sisteme kaydı |

`UNIQUE(team_season_id, parser_version, content_sha256)` aynı içeriğin aynı parser ile tekrarında sürüm çoğalmasını önler. `(team_season_id, version_id)` composite FK hedefi olarak alternate key olacak. Sürüm ve satırları sonradan güncellenmeyecek.

Hash; takım-sezon, kapsam, pozisyon, kaynak sırası, Basketball Reference oyuncu kimliği ve kaynak istatistiklerini kapsar. Sayılar kültürden bağımsız tek biçime çevrilir; eksik alan işareti ile geçersiz alanın normalize edilmiş ham değeri ayrılır. Güncel `players` adı/profili hash'e girmez. Reklam veya HTML boşluk değişiklikleri hash'i değiştirmez. Ham HTML hash'i zaten `source_snapshots.body_sha256` içinde ayrı saklanır.

Yeni HTTP yanıtının içeriği aynıysa mevcut sürüm kullanılır; güncel kayıt son başarılı snapshot'a ilerler ve deneme ayrıca saklanır. Kaynak A → B → A içeriğine dönerse A sürümü yeniden kullanılabilir; güncel pointer ve deneme geçmişi bu geçişi korur. Güncel veri `MAX(version_id)` veya en yeni sürüm oluşturulma tarihiyle seçilmez; yalnız `current_version_id` esas alınır. Parser sürümü değiştiğinde yeni içerik sürümü oluşturulabilir.

### team_depth_chart_entries

Bir sürümdeki pozisyon ve oyuncu sırası:

| Alan | Tip ve kural | Amaç |
| --- | --- | --- |
| `version_id` | bigint FK → `team_depth_chart_versions`, NOT NULL | İçerik sürümü |
| `position_code` | text, PG/SG/SF/PF/C, NOT NULL | Kaynak pozisyon grubu |
| `source_order` | smallint > 0, NOT NULL | Grubun içinde kaynakta görünme sırası |
| `player_id` | bigint FK → `players`, NOT NULL | Kanonik oyuncu |
| `source_player_name`, `position_raw` | text NOT NULL | Kaynakta görünen isim ve pozisyon |
| `minutes_played` | numeric(12,3), nullable, ≥ 0 | Kaynak MP değeri |
| `points_per_game`, `rebounds_per_game`, `assists_per_game` | numeric(12,3), nullable, ≥ 0 | Kaynak Pts/Reb/Ast değerleri |
| `win_shares` | numeric(12,3), nullable, negatif olabilir | Kaynak WS değeri |
| `source_stats_raw` | text, nullable | Kaynak istatistik metni |

PK: `(version_id, position_code, source_order)`. Ek unique: `(version_id, position_code, player_id)`. Aynı oyuncu farklı pozisyon gruplarında bulunabilir; `(version_id, player_id)` üzerinde unique konulmayacak. Aynı oyuncunun aynı pozisyonda tekrarı yapısal hata sayılacak.

MP kaynakta verildiği hassasiyetle saklanacak; saniyeye veya pozisyonda geçirilen süreye dönüştürülmeyecek. Örneklerde görünen tamsayı MP, ayrı box-score saniyeleriyle zorunlu eşitlik kontrolüne alınmayacak. İstatistik alanlarının adları ve kapsamı ilk gerçek HTML doğrulamasında kontrol edilecek.

Eksik kaynak istatistiği `null`, geçerli sıfır `0` olarak kalır. Yapısı tanınan bir alandaki geçersiz/taşan sayı `null` ve sürüm uyarısı üretir; ham metin korunur. Tanınmayan genel istatistik düzeni veya çözülemeyen oyuncu kimliği tüm chart yayınının başarısız olmasına neden olur. Negatif WS geçerlidir.

### scrape_run_team_seasons

Her çalışmanın hedeflerini ve sonucunu kalıcı tutar:

| Alan | Tip ve kural | Amaç |
| --- | --- | --- |
| `run_id` | bigint FK → `scrape_runs`, NOT NULL | Çekim çalışması |
| `team_season_id` | bigint FK → `team_seasons`, NOT NULL | Çalışma hedefi |
| `status` | text NOT NULL, izinli durum kontrolü | Hedefin işlenme durumu |
| `attempts` | integer NOT NULL, ≥ 0 | Hedefi işleme denemeleri |
| `source_snapshot_id` | bigint FK → `source_snapshots`, nullable | Denemenin son kaynak yanıtı |
| `result_version_id` | bigint nullable | Sonuçta kullanılan başarılı sürüm |
| `error_code`, `error_text` | text nullable | Makine kodu ve okunabilir hata |
| `started_at`, `finished_at` | timestamptz nullable | İşleme zamanları |

PK: `(run_id, team_season_id)`. `(team_season_id, result_version_id)` sürüm tablosuna composite FK olacak. Importer, snapshot'ın aynı run'a ve URL'nin hedef takım-sezona ait olduğunu doğrulayacak. FK'ler `NoAction` davranışıyla geçmişi koruyacak.

Durumlar: `pending`, `processing`, `succeeded`, `unchanged`, `already_saved`, `source_unavailable`, `failed`, `interrupted`, `cancelled`.

- `already_saved`: güncel parser ile başarılı veri var; normal çekimde HTTP yapılmadı.
- `unchanged`: HTTP yapıldı, doğrulanan içerik güncel sürümle aynı.
- `source_unavailable`: örneğin 404; geçerli boş chart anlamına gelmez ve önceki veri korunur.
- `failed`: HTTP/erişim, parser, kimlik veya kayıt hatası. Ayrıntı `error_code` ile ayrılır.

İndeksler: takipte `(run_id, status, team_season_id)` ve son deneme sorgusu için `(team_season_id, finished_at DESC, run_id DESC)`; sürümlerde `(team_season_id, created_at DESC, version_id DESC)`; girdilerde oyuncu geçmişi için `(player_id, version_id)`. Mevcut unique/PK indeksleri tekrar oluşturulmayacak.

### scrape_run_seasons

Çalışmanın seçilen sezonlarını, tam takım listesi keşfini ve kaynak kanıtını kalıcı tutar. Hedef takım sayısı henüz bilinmese veya keşif sıfır hedefle kesilse bile çalışma kapsamı kaybolmaz.

| Alan | Tip ve kural | Amaç |
| --- | --- | --- |
| `run_id` | bigint FK → `scrape_runs`, NOT NULL | Çekim çalışması |
| `season_id` | bigint FK → `seasons`, NOT NULL | İstenen sezon |
| `discovery_status` | text NOT NULL | `pending`, `processing`, `succeeded`, `reused`, `failed`, `interrupted`, `cancelled` |
| `discovery_snapshot_id` | bigint FK → `source_snapshots`, nullable | Tam takım listesinin kaynak yanıtı |
| `parser_version` | text NOT NULL | Takım kataloğunu ayrıştıran parser |
| `validated_team_count` | integer nullable, başarılı keşifte > 0 | Doğrulanan tam katalogdaki takım sayısı |
| `catalog_sha256` | text nullable, SHA256 biçimi | Normalize sezon/takım kimlikleri |
| `catalog_source_run_id` | bigint nullable | Retry sırasında yeniden kullanılan tam kataloğun run kimliği |
| `started_at`, `finished_at` | timestamptz nullable | Keşif zamanları |
| `error_code`, `error_text` | text nullable | Sezon keşfinin hata ayrıntısı |

PK: `(run_id, season_id)`. `(catalog_source_run_id, season_id)` aynı tablodaki kaynak katalog kaydına composite FK olacak. `reused` durumunda başka bir run'ın `succeeded` keşfine başvurulur; zincir veya döngü kurulmaz. Normal keşifte `catalog_source_run_id` boş kalır. Yeni HTTP snapshot'ı aynı run'a ait olmalı; yeniden kullanılan katalogda snapshot kaynak run'a aittir.

Başarılı keşif, takım-sezon upsert'leri ve o sezonun **bütün** `scrape_run_team_seasons` hedefleriyle aynı transaction'da kaydedilir. Böylece başarılı sezon satırı, kaynak snapshot ve o run/sezonun hedef kümesi birlikte tam katalog kanıtıdır; ayrı JSON takım listesi gerekmez. Katalog doğrulanmadan yeni takım kayıtları veya kısmi hedef kümesi yayınlanmaz.

Retry çalışmasının hedefleri bir alt küme olabilir. Böyle bir run, `reused` durumuyla özgün tam kataloğa bağlanır; kendi hedef listesi tam lig listesi sayılmaz. Coverage yalnız `succeeded` keşif kayıtlarının tam hedef kümesini esas alır. Katalog bilinmiyorsa `expectedTeamCount=null` döner; mevcut altı takım üzerinden “6/6 tamamlandı” sonucu üretilmez. İndeksler `(run_id, discovery_status, season_id)` ve `(season_id, finished_at DESC, run_id DESC)` olacak.

### Mevcut tablolarla ilişkiler

```mermaid
erDiagram
    seasons ||--o{ team_seasons : kapsar
    franchises ||--o{ team_seasons : tanimlar
    team_seasons ||--o| team_depth_charts : guncel_kayit
    team_seasons ||--o{ team_depth_chart_versions : surumler
    team_depth_chart_versions ||--o| team_depth_charts : guncel_surume_isaret
    team_depth_chart_versions ||--|{ team_depth_chart_entries : icerir
    players ||--o{ team_depth_chart_entries : oyuncu
    scrape_runs ||--o{ source_snapshots : kaynak
    scrape_runs ||--o{ scrape_run_seasons : sezon_kesfi
    seasons ||--o{ scrape_run_seasons : istenen_sezon
    source_snapshots |o--o{ scrape_run_seasons : katalog_kaniti
    scrape_run_seasons |o--o{ scrape_run_seasons : katalog_yeniden_kullanim
    source_snapshots ||--o{ team_depth_chart_versions : ilk_kanit
    source_snapshots ||--o{ team_depth_charts : son_basarili_kanit
    scrape_runs ||--o{ scrape_run_team_seasons : hedefler
    team_seasons ||--o{ scrape_run_team_seasons : hedef
    source_snapshots |o--o{ scrape_run_team_seasons : deneme_kaniti
    team_depth_chart_versions |o--o{ scrape_run_team_seasons : sonuc_surumu
```

Takım, `(season_id, bref_code)` üzerinden bulunur; güncel franchise kodu tarihsel kodun yerine geçmez. Oyuncu, bağlantıdaki `bref_player_id` üzerinden bulunur; mevcut değilse yalnız kimlik ve kaynak adıyla eklenir. Mevcut oyuncunun dolu profil bilgileri boş/eksik chart bilgisiyle ezilmez; ayrı profil HTTP isteği gerekmez. Oyuncu adından benzerlik eşleştirmesi yapılmaz.

Keşfedilen takım-sezon eksikse mevcut franchise ile eşleştirilip upsert edilir. Önce aynı kaynak kodunun bilinen sezonlardaki franchise ilişkisi kullanılır; isim veya kod çelişkisi varsa yanlış franchise ya da yeni franchise tahmin edilmez, kimlik hatası bildirilir. Bu beş sezonun mevcut franchise kayıtları yeniden kullanılır; takım-sezon kaydı oluşturmak için box-score indirilmez ve maç verisi uydurulmaz.

`game_players`, `games` ve box-score tablolarına yeni zorunlu FK eklenmeyecek. Maçın `is_starter` ve katılım bilgisi ayrı kalır. Chart ile box-score karşılaştırması `player_id`, `team_season_id` ve sezon üzerinden sorgulanabilir; eksik box-score kapsamı nedeniyle chart oyuncuları reddedilmez. Ayrı sezon roster tablosu, transfer tarihleri, sakatlık ve günlük aktif kadro bu sürümün kapsamında değildir.

### scrape_runs değişikliği ve migration

`job_type text NOT NULL DEFAULT 'box_scores'`, `box_scores`/`depth_charts` CHECK ile eklenecek. Eski kayıtlar `box_scores` değerini alacak. Mevcut `mode` işin çalışma biçimini anlatmaya devam edecek; depth chart ayrı bir mode değeri yapılmayacak.

Bir depth çalışması birden fazla sezon alabilir. İstenen sezonlar fetch öncesinde `scrape_run_seasons` içine kaydedilir; keşfedilen takım hedefleri `scrape_run_team_seasons → team_seasons → seasons` üzerinden bağlanır. `scrape_runs.season_end_year`, tarih ve oyun hedefi alanları depth işleri için boş kalır. Mevcut box-score context'i bu amaçla çok sezonlu hale getirilmeyecek.

Yeni EF migration ve model snapshot güncellemesi hazırlanacak. İlk migration'ın gömülü SQL/JSON kaynakları ve eski migration'lar değiştirilmez. Var olan NBA verilerine dokunulmadan boş ve dolu geçici test veritabanlarında migration doğrulanacak. API açılışında otomatik migration davranışı eklenmeyecek.

## Backend planı

### Bileşenler

| Katman | Eklenecek veya değişecek parça | Sorumluluk |
| --- | --- | --- |
| Domain | Beş entity, iş türü ve keşif/hedef durum sabitleri | Veri ve durum sözleşmeleri |
| Application | `DepthChartRunService`, `DepthChartWorkflow` | Hedef seçimi, çekim, iptal ve sonuç |
| Application ve Infrastructure | Takım kataloğu parser'ı ve keşif servisi | Sezonun tam takım listesini doğrulama, franchise eşleştirme ve eksik takım-sezonları oluşturma |
| Application | `IDepthChartHtmlParser`, validator, import ve query servisleri | Ayrıştırma, doğrulama, atomik yayın ve okuma |
| Infrastructure | Parser, EF configurations, repositories | HTML ve PostgreSQL uygulaması |
| Ortak kaynak katmanı | `SourceCaptureContext(runId, parserVersion, jobType)` | Maça/sezona bağlı olmayan kaynak kaydı |
| API | Depth chart controller ve DTO'lar | Kapsam, çalışmalar, kayıtlar ve geçmiş |
| API | Mevcut `ScrapeJobCoordinator` içinde iş türüne göre dispatch | Tek aktif iş, recovery ve finalization |

Mevcut `BasketballReferenceClient`, singleton limiter, `FileRawHtmlStore` ve snapshot kaydı kullanılacak. `SourceDocumentService` içindeki `GameImportValidator.ValidateContext` bağımlılığı ortak kaynak doğrulamasına ayrılacak; box-score çağrıları için mevcut context'ten adaptör kullanılacak. Yeni parser, `HtmlSourceDocument` desteğiyle normal DOM ve HTML yorumları içindeki içerik için gerçek fixture'a göre davranacak.

### Çalışma akışı

1. UI seçilen `seasonEndYears` ve `forceRefresh` değerini gönderir. Backend her sezonun en az bir kayıtlı normal sezon box-score'u bulunduğunu doğrular, tekrarları kaldırır ve uygun olmayan sezonları açık hatayla reddeder.
2. Run ve istenen sezon satırları worker başlamadan tek transaction'da oluşturulur. Ortak coordinator `job_type` üzerinden doğru workflow'u başlatır; tek aktif kaynak işi kuralı sürer.
3. Sezonların tam NBA takım katalogları ortak HTTP client ve limiter üzerinden alınır; kaynak snapshot'ları korunur. Her katalog için sezon, lig kapsamı, gerekli bölümler ve takım kimlikleri doğrulanır.
4. Bir sezonun tam katalog doğrulaması başarılıysa franchise eşleştirmeleri, eksik `team_seasons` kayıtları, bütün takım hedefleri ve `scrape_run_seasons.discovery_status=succeeded` tek transaction'da kaydedilir. Başarısız keşifte mevcut kısmi takım listesi tam kabul edilmez; sezon hatası kalıcı tutulur.
5. Bütün sezonların keşfi sonuçlandıktan sonra chart çekimi başlar. Başarılı keşiflerin bütün hedefleri ilk chart fetch'inden önce kalıcıdır; o run sırasında hedef kümesi sonradan genişlemez. Keşfi başarısız sezonlar işin eksik kapsamında kalır.
6. Normal modda, mevcut parser sürümüyle başarılı chart'ı bulunan hedef `already_saved` olur. Verisi eksik veya parser sürümü değişmiş hedef işlenir. “Seçilen sezonları yeniden çek” işlemi `forceRefresh=true` gönderir; devam eden sezonun güncellenmesi de bu yolla yapılır.
7. Chart URL'si hedefin kendi sezon bitiş yılı ve `bref_code` değerinden üretilir. HTTP yanıtı ve ham HTML ayrıştırmadan önce snapshot olarak saklanır.
8. Parser; takım/sezon kimliğini, pozisyon gruplarını, oyuncu bağlantılarını, sıraları ve sayı biçimlerini doğrular. Tanınmayan HTML veya eksik ana bölüm, başarılı boş veri kabul edilmez.
9. Oyuncu upsert'leri, varsa yeni sürüm/satırlar, güncel pointer/son başarılı snapshot ve hedefin başarılı sonucu aynı transaction'da kaydedilir. Hata durumunda hiçbiri kısmi yayınlanmaz. Kaynak snapshot kanıtı korunur.
10. Normalize içerik aynıysa sürüm yeniden kullanılır. Başarısız HTTP/parse sonucu güncel başarılı chart'ı değiştirmez.
11. Sayaçlar kalıcı sezon ve hedef durumlarından hesaplanır. `succeeded`, `unchanged`, `already_saved` chart hedefi için başarılı tamamlanma sayılır; `source_unavailable`, `failed`, `interrupted`, `cancelled` eksik sonuç sayılır.
12. Run yalnız bütün istenen sezonların keşfi ve bütün chart hedefleri başarılıysa `succeeded` olur. Başarılı chart ile birlikte başarısız keşif/hedef varsa `partial`, başarılı chart yoksa `failed` olur. Dört sezon başarıyla çekilip beşinci sezonun keşfi başarısızsa chart sayacı %100 olsa bile run başarılı sayılmaz. İptal mevcut run sözleşmesiyle `failed` ve iptal açıklamasıyla kapanır. Run durum CHECK'i bu özellik için genişletilmez.

Yeni bağımsız bir worker mevcut run'ları filtresiz okuyup kapatmayacak. Restart recovery, eski takvimden geçmiş çıkarma, retry ve maç sayacı sorguları `job_type` ile ayrılacak. Depth hedefleri ve bekleyen/işlenen sezon keşifleri yarıda kalırsa `interrupted` olur; henüz takım hedefi oluşmamış çalışma da bu şekilde kapanır. Mevcut davranışla uyumlu olarak otomatik yeniden başlanmaz. Son durumu yazma başarısızsa coordinator işi tamamlandı saymadan mevcut finalization retry kuralını uygular.

Tüm kaynak istekleri mevcut en az 3,1 saniye aralık ve 20/dakika limiter'ını paylaşır. Yönlendirme ve HTTP yeniden denemeleri de bu sınıra dahildir. `429` için `Retry-After`, `403` için mevcut durdurma davranışı korunur. HTTP 200 ile gelen engel/doğrulama sayfası da chart olarak kabul edilmez. 403/engel durumunda kalan hedeflere yeni kaynak isteği gönderilmez; hata nedeni hedeflerde ve run özetinde görünür.

Retry yeni bir run oluşturur, `parent_run_id` eski run'a bağlanır. Seçilen tek chart hedefi veya yeniden denenebilir eksik hedefler yeni çalışmaya kopyalanır; ilgili sezon satırı `reused` ve `catalog_source_run_id` ile özgün başarılı tam keşfe bağlanır. Başarısız sezon keşifleri ayrı seçimle yeniden keşfedilir; o sezon için hedefler keşif tamamlanınca oluşturulur. Eski hata geçmişi değişmez; başarılı chart hedefleri otomatik retry listesine girmez. 404 elle yeniden denenebilir; parser/kimlik hatalarının nedeni düzeltilmeden sürekli otomatik retry yapılmaz.

### API sözleşmesi

| Yöntem ve adres | Davranış |
| --- | --- |
| `GET /api/depth-charts/coverage` | Box-score bulunan sezonlar, son tam takım kataloğu, keşif durumu ve chart kapsamı |
| `GET /api/depth-charts?seasonEndYear=2023&team=...&state=...&page=1&pageSize=50` | Kapsamdaki takım-sezon kimlikleri ve chart durumu; chart yoksa da takım görünür |
| `GET /api/depth-charts/teams/{teamSeasonId}` | Güncel chart, sıralı pozisyon grupları, kaynak ve son deneme |
| `GET /api/depth-charts/teams/{teamSeasonId}/versions` | Saklanan içerik sürümleri |
| `GET /api/depth-charts/teams/{teamSeasonId}/versions/{versionId}` | Aynı takıma ait belirli sürüm; yanlış takım eşleşmesinde 404 |
| `POST /api/depth-charts/runs` | `{ "seasonEndYears": [2023, 2024, 2025, 2026, 2027], "forceRefresh": false }` → 202, `runId`, durum ve Location |
| `GET /api/depth-charts/runs?limit=25` | Yalnız depth chart çalışma geçmişi |
| `GET /api/depth-charts/runs/{runId}` | İstenen sezonlar, sezon keşif sonuçları, durum, sayaçlar, aktif hedef, iptal edilebilirlik ve snapshot özeti |
| `GET /api/depth-charts/runs/{runId}/teams?group=unsaved&page=1&pageSize=50` | Sayfalı kalıcı hedef sonuçları; `all`, `saved`, `unsaved` grupları |
| `POST /api/depth-charts/runs/{runId}/cancel` | Ortak coordinator üzerinden iptal |
| `POST /api/depth-charts/runs/{runId}/retry` | `{ "teamSeasonId": 1 }` tek chart; `{ "seasonEndYear": 2027 }` başarısız sezon keşfi; `{}` uygun eksik keşif/chart hedefleri. İki tekil seçim birlikte verilirse 400 |
| `GET /api/scraping/active-run` | Türden bağımsız aktif iş özeti: `runId`, `jobType`, durum ve iptal edilebilirlik; aktif iş yoksa `run=null` |

Retry isteğindeki 1 örnek kimliktir; UI takım listesinden gelen gerçek kimliği kullanır. İlk toplu başlatma sezon yıllarıyla yapılır; UI'nın bütün takım sayfalarını önceden yüklemesi gerekmez. Coverage her sezon için `boxScoreTeamCount`, `knownTeamCount`, `catalogStatus`, `catalogSnapshotId`, `catalogValidatedAt`, `expectedTeamCount`, `chartCount` ve son keşif sonucunu ayrı döndürür. Chart kapsamının paydası son başarılı tam keşfin hedef kümesidir; yalnız veritabanında bilinen takımlar değildir. Sonraki keşif başarısız olsa da önceki başarılı katalog saklanır ve son hata ayrıca gösterilir. Takım/kayıt ve çalışma hedefi listeleri en fazla 100 satırlık deterministik sayfalama, run geçmişi en fazla 100 kayıtlık `limit` kullanır.

Depth uçları box-score iş kimliği kabul etmeyecek. Mevcut `/api/scraping/runs` listeleme ve detay davranışı box-score işleriyle sınırlanacak; eski UI, depth işini maç işi sanmayacak. Küresel aktif iş nedeniyle başlatma reddedilirse `409` yanıtı aktif `runId` ve `jobType` değerini verecek. İki özellik aynı coordinator'ı paylaşacak; depth için ayrı aktif iş kilidi kurulmayacak.

Depth progress DTO'sunda `totalSeasons`, `discoveredSeasons`, `failedDiscoverySeasons`, `currentSeasonEndYear`, `knownTargets`, `totalTargets`, `savedTargets`, `unchangedTargets`, `skippedTargets`, `failedTargets`, `currentTeamSeasonId`, `stage`, `canCancel` ve `executionState` bulunacak. Keşif aşamasında `totalTargets=null` ve `knownTargets` şimdiye kadar oluşturulan hedef sayısıdır. Keşif aşaması sonuçlanınca `totalTargets` kalıcı chart hedeflerinin sayısını verir; başarısız sezon keşifleri ayrıca görünür ve bu sayı bütün istenen sezonların tam takım sayısı olarak etiketlenmez.

Chart sayaçları birbirini dışlar: `savedTargets=succeeded`, `unchangedTargets=unchanged`, `skippedTargets=already_saved`, `failedTargets=source_unavailable+failed+interrupted+cancelled`. Tamamlanan chart sayısı bu dört sayacın toplamıdır; `pending` ve `processing` bu toplama katılmaz. Sezon keşfi başarısızlıkları ayrıca sayılır, chart yüzdesi tek başına işin başarı ölçütü değildir. Mevcut `totalGames` alanlarına takım sayısı yazılmayacak. Kayıt detayında kaynak istatistikleriyle box-score'dan türetilen değerler karıştırılmayacak.

## UI sayfaları

Mevcut üst menüye **Depth Chart** eklenecek. Mevcut React state ile gezinme yapısı sürdürülebilir; bu kapsam için router paketi gerekmiyor. Sayfanın içinde iki sekme ve kayıt detay görünümü yeterli.

### Kayıtlar

- Sezon, takım ve veri durumu filtreleri. Takım listesi son tam katalogdaki bütün takımları, o takımın box-score veya chart kaydı olmasa da gösterir. Tam katalog henüz yoksa eldeki takım listesi “keşif tamamlanmadı” açıklamasıyla sunulur.
- Takım satırında güncel veri varlığı, oyuncu sayısı, son başarılı çekim ve son denemenin sonucu.
- **Göster** ile açılan takım detayında PG, SG, SF, PF ve C grupları; kaynak sırası, oyuncu, MP, Pts/Reb/Ast ve WS.
- Kaynak URL, sezon kapsamı, ilk sürümün kaynak zamanı, son başarılı doğrulama zamanı ve parser sürümü. “Çekim zamanı” günlük kadro tarihi olarak etiketlenmez.
- Son çekim hatalıysa önceki başarılı kayıt görünür ve son hata ayrıca belirtilir. Uyarılı alanların ham değeri açıklamada gösterilir; eksik sayı `—`, sıfır `0` olur.
- Sürüm seçici yalnız sistemin sakladığı sürümleri listeler. İlk sürümden önceki tarihler için kadro üretmez.

### Veri çekimi

- Coverage yanıtından sezon seçimi; birden fazla sezon seçilip tek depth run başlatılabilir. Başlatma bütün lig takımlarını backend'de keşfeder; takımın kendi box-score'u bulunması gerekmez.
- Her sezon için box-score'u bulunan takım sayısı, bilinen takım sayısı, tam katalog durumu ve mevcut/eksik depth chart sayısı ayrı gösterilir. Katalog bilinmiyorsa tam takım sayısı tahminle doldurulmaz.
- **Eksikleri çek** ve **Seçilen sezonları yeniden çek** eylemleri. Başlatmadan önce seçilen sezonlar ve son bilinen katalog kapsamı gösterilir; güncel kesin hedef sayısı keşifle belirlenir.
- İki aşamalı çalışma özeti: önce sezon/takım keşfi, ardından chart çekimi. Aktif sezon ve takım, kalıcı sonuçlar, iptal, başarısız sezon keşfini veya tek/toplu chart hedeflerini yeniden deneme ve çalışma geçmişi.
- Hedef satırında sezon, takım, durum, kaynak bağlantısı ve açık hata nedeni. “Kaynak yok”, “erişim engeli” ve “ayrıştırma hatası” aynı duruma indirgenmez.
- Yaklaşık 1,5 saniyelik polling; terminal durumda durur. App kökü ortak aktif iş sorgusunu ilk açılışta ve durum yenilemelerinde okur; sayfa yenilenince aktif iş türüyle bulunur. Başka tür aktif iş varsa türüyle gösterilir ve ikinci başlatma devre dışı olur; backend de yarış durumlarını 409 ile korur.

Önerilen UI bileşenleri: `DepthCharts`, `DepthChartRecords`, `DepthChartDetails`, `DepthChartImportForm`, `DepthChartRunStatus`, `DepthChartRunTeams`. Mevcut `api.js` JSON istemcisi ve stiller kullanılır; `ApiError` structured 409 yanıtındaki `runId` ve `jobType` bilgisini taşıyacak şekilde genişletilir. Maç/tarih alanlarına bağlı `ScrapeForm`, `RunStatus`, `RunGames` doğrudan takım işi için kullanılmaz. Ortak polling veya sunum kodu yalnız gerçekten aynı olduğunda paylaşılır.

Maç detayından iki takımın depth chart kaydına bağlantı, ana akış tamamlandıktan sonra ayrı küçük adım olabilir. Oyuncu detay sayfası ve manuel chart düzenleme ilk sürüm için gerekli değildir.

## Küçük geliştirme adımları

Her adım kendi çıktısı ve doğrulamasıyla tamamlanacak. İlk iki adım tasarımın kaynakla uyumunu kesinleştirir; ardından DB, backend ve UI sırayla ilerler.

| Adım | Çıktı | Bağımlılık | Tamamlanma ölçütü |
| --- | --- | --- | --- |
| 1 | Gerçek lig kataloğu ve chart HTML örnekleri | Yok | Eski/yeni sezonda tam NBA takım kataloğu, chart DOM/sıra/kimlik/istatistik kapsamı doğrulanmış; kaynak erişimi yoksa bu adım açık kalmış |
| 2 | Alan/DTO/durum sözleşmelerinin kesinleştirilmesi | 1 | Bütün lig takımları kapsamı, eksik katalog, günlük kadro anlamı ve iki aşamalı ilerleme tanımlı |
| 3 | Domain entity ve EF configurations | 2 | Beş tablonun PK/FK, composite FK, unique ve sayı sınırları modele işlenmiş |
| 4 | Yeni migration ve şema doğrulaması | 3 | Boş ve mevcut şema kopyasında uygulanıyor; eski veriler korunuyor; pending model change yok |
| 5 | Coverage ve kayıt okuma repository'leri | 4 | Sezon uygunluğu ile tam takım kataloğu ayrılmış; bilinmeyen toplam null; chart'ı olmayan keşfedilmiş takımlar listeleniyor |
| 6 | Tam lig takım kataloğu parser'ı | 2 | Fixture'daki bütün NBA takımları çıkıyor; tek ay/playoff/eksik tablo ve yanlış yıl reddediliyor |
| 7 | Atomik takım keşfi ve sezon takibi | 4, 6 | Eksik takım-sezonlar doğru franchise'a bağlanmış; tam hedef kümesi ve keşif başarısı birlikte commit; kısmi katalog yayınlanmıyor |
| 8 | Saf chart HTML parser ve doğrulayıcı | 2 | Fixture'lardan kimlik, pozisyon, sıra ve alanlar doğru; engel ve tanınmayan yapı reddediliyor |
| 9 | Atomik chart importer ve sürüm davranışı | 4, 8 | Aynı içerik sürümü çoğaltmıyor; A → B → A ve rollback doğru; eski başarı hatada korunuyor |
| 10 | Ortak kaynak context'i ve iş türü dispatch | 4 | Box-score sözleşmesi korunuyor; limiter tek; recovery/history hem keşif hem chart durumlarını işliyor |
| 11 | İki aşamalı depth workflow ve çok sezonlu run | 7, 9, 10 | İstenen sezonlar baştan kalıcı; keşiften sonra chart hedefleri sabit; başarısız keşif iş başarısına yansıyor |
| 12 | Depth çalışma API'leri, iptal ve retry | 11 | 202/400/404/409, tür kontrolü, sayfalama, keşif retry ve alt küme chart retry geçmişi doğrulanmış |
| 13 | Kayıt, detay ve sürüm API'leri | 5, 9 | Güncel/saklanan sürümler, kaynak ve son deneme doğru; yanlış takım sürümü reddediliyor |
| 14 | UI menü, API istemcisi ve kayıt filtreleri | 13 | Tam katalog ve eksik keşif ayrılıyor; verisiz takımlar görünür; mevcut iki ekran çalışıyor |
| 15 | Takım chart detayı ve sürüm seçimi | 14 | Kaynak sırası, null/sıfır, negatif WS, uyarılar ve zaman etiketleri doğru |
| 16 | Sezon seçim formu ve iki aşamalı çalışma özeti | 12, 14 | Çok sezon seçimi, bilinmeyen toplam, keşif/chart ilerlemesi, polling, iptal ve yenileme sonrası işe dönüş çalışıyor |
| 17 | Hedef listesi, geçmiş ve retry UI | 16 | Keşif ile tek/toplu chart retry yeni run açıyor; önceki hatalar ve korunmuş veri görünür |
| 18 | Uçtan uca doğrulama ve README güncellemesi | 15, 17 | Aşağıdaki anlamlı senaryolar geçiyor; çalıştırma/migration/API bilgileri güncel |

Adım 5, 6 ve 8 bağımsız ilerleyebilir. Adım 12 ve 13 tamamlandığında UI kayıt ve çekim akışları da ayrı geliştirilebilir. Her adımı ayrı küçük commit olarak tutmak hedeflenir; geniş çaplı genel scraper veya UI yeniden yazımı yapılmaz.

## Doğrulama ve kabul ölçütleri

Tam doğrulama sonucu: gerçek altı HTML üzerinde parser kontrolleri, 26 tablo/14 view ile boş ve mevcut şemadan migration, PostgreSQL kısıtları, atomik iş akışları, A → B → A, iptal/restart/finalization ve gerçek HTTP API kontrolleri geçti. Eski box-score ve veri inceleme kontrolleri de geçti. Geçici test veritabanları kaldırıldı; kaynak veritabanının mevcut 21 tablosu ve migration geçmişinin test sırasında değişmediği fingerprint ile doğrulandı. UI'da 30 test ve Node 24 ile üretim derlemesi geçti; kayıt/detay, eski başarılı veriyi koruma, bilinmeyen toplam, ortak iş kilidi ve finalization davranışı tarayıcıda kontrol edildi.

Yerel uygulama veritabanına yalnız yeni migration uygulandı. Gerçek API'de health, ortak aktif iş, beş sezonun coverage'ı, 2026–27 takım listesi ve depth çalışma geçmişi HTTP 200 döndü. Katalog ve chart çekimi başlatılmadığından `expectedTeamCount=null` ve chart sayısı 0 olarak görünüyor; ilk çekim tam takım kataloğunu keşfedecek.

- Sezon uygunluğu yalnız `seasons` kaydından türetilmez. Bugünkü veriyle beş sezon seçilebilir; hedefler bu sezonların bütün NBA takımlarıdır. 2026–27'nin kendi box-score'u bulunmayan takımları da keşfedilir; 126 mevcut kayıt toplam kapsam sanılmaz.
- Başarılı tam katalog, eksik takım-sezon upsert'leri ve tam hedef kümesi atomik saklanır. Yanlış lig/yıl, kısmi tablo, franchise çelişkisi veya kesilme durumunda kısmi katalog yayınlanmaz. Takım sayısı geçmiş sezonlara da uyacak şekilde kaynak üzerinden doğrulanır.
- Henüz hedef oluşmadan kesilen keşif kalıcı sezon kaydıyla görünür; restart ve iptal doğru kapanır. Katalog bilinmiyorken “6/6 tamamlandı” gösterilmez. Dört başarılı sezon ve bir başarısız keşif `partial` olur; alt küme chart retry tam katalog gibi kullanılmaz.
- Gerçek HTML fixture'larıyla yeni/eski sezon, takaslı oyuncu, farklı pozisyonda aynı oyuncu, eksik sayı, geçerli sıfır, negatif WS ve yorum içindeki bölüm senaryoları doğrulanır.
- Yanlış takım/sezon başlığı, bozuk oyuncu bağlantısı, aynı pozisyonda yinelenen oyuncu, 200 engel sayfası, eksik ana bölüm, 403/404/429 birbirinden ayrılır.
- Yeni oyuncu aynı BRef kimliğiyle tek kayda bağlanır; profil değerleri ve maçın starter/katılım alanları değişmez.
- Aynı içerik/aynı parser tekrarında içerik sürümü çoğalmaz. Değişen kaynak yeni sürüm oluşturur; eski sürüm kalır. Sonraki başarısızlık önceki güncel sürümü silmez.
- Tek hedef kaydının ortasındaki hata oyuncu/sürüm/satır/pointer/başarı durumunu kısmi commit etmez. Başarısız denemenin kaynak kanıtı okunabilir kalır.
- Çok sezonlu run kapsamı, iptal, restart interruption, finalization retry, tek/toplu retry ve aynı anda box-score başlatma doğrulanır. Depth run eski box-score geçmişine veya games sayaçlarına karışmaz.
- PostgreSQL kısıtları başka takımın sürümünü güncel yapmayı ve yinelenen sıra/oyuncu satırlarını engeller. Mevcut veritabanının veri ve migration geçmişi doğrulama sırasında değişmez.
- UI; boş kapsam, yeni başlayan sezon, bilinmeyen takım toplamı, başarısız keşif, korunmuş eski katalog/chart kaydı, uyarılı sayı, aktif başka iş, ağ hatası ve sayfa yenileme akışlarında doğru açıklamayı verir.

Backend için mevcut `NbaBetMotor.Scraping.Verification` düzeni genişletilecek. `dotnet run --project tests/NbaBetMotor.Scraping.Verification` ve gerekli geçici PostgreSQL entegrasyon kontrolleri kullanılacak. Otomatik testler kaydedilmiş/temsilî HTML ile çalışacak; gerçek kaynağa bağımlı olmayacak. EF için `migrations has-pending-model-changes` kontrolü yapılacak. UI için ilgili API/iş akışı kontrolleri, `npm test` ve `npm run build` çalıştırılacak; tamamlanan ekranlar tarayıcıda gözden geçirilecek.

## İlgili mevcut dosyalar

- [Takım sezonu mapping](../../src/NbaBetMotor.Infrastructure/DataAccess/Configurations/TeamSeasonConfiguration.cs), [oyuncu mapping](../../src/NbaBetMotor.Infrastructure/DataAccess/Configurations/PlayerConfiguration.cs) ve [mevcut DbContext](../../src/NbaBetMotor.Infrastructure/DataAccess/NbaDbContext.cs).
- [Ortak kaynak kaydı](../../src/NbaBetMotor.Application/Scraping/SourceDocumentService.cs), [maça bağlı context](../../src/NbaBetMotor.Application/Scraping/ScrapeRunContext.cs) ve [iş coordinator](../../src/NbaBetMotor.Api/Services/ScrapeJobCoordinator.cs).
- [Kaynak limiter](../../src/NbaBetMotor.Infrastructure/Scraping/BasketballReferenceRequestLimiter.cs), [backend çalıştırma ve migration açıklamaları](../../README.md).
- [UI giriş bileşeni](../../../ui/src/App.jsx), [API istemcisi](../../../ui/src/api.js) ve [mevcut UI teknik planı](../../../ui/future/veri-tutarsizliklari-ve-manuel-onay-plani.md).
