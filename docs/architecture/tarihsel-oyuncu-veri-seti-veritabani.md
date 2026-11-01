# Tarihsel oyuncu veri setinin veritabanı tasarımı

Tarih: 29 Ekim 2026

Durum: [Tarihsel veri seti checklist'inin](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 2. görevinin şema eşlemesi ve 3. görevinin EF/PostgreSQL saklama altyapısı. Hesabın anlamı, alan envanteri ve kabul örnekleri [oyuncu-gün sözleşmesindedir](tarihsel-oyuncu-veri-seti-sozlesmesi.md).

Bu teslimin kapsamı domain kayıtları, EF eşlemeleri, migration, FK/check/unique/index ve SQL yaşam döngüsü korumalarıdır. Tarihsel kaynak yakalama, ilerlemeli hesap, veri yazma servisi, kalıcı kuyruğu tüketen worker, API veya UI eklenmez. Application portlarının uygulaması ve DI kaydı oluşturulmaz. Saklama sınıfları mevcut hesaplayıcıyı çağırmaz.

Sonraki 4–5. görevlerde salt okunur kapsam önizlemesi ve atomik ortak kaynak dondurma/tekrar kullanım hizmetleri eklendi. Bu tablolardan yararlanan servisler ve izole test sonuçları ayrı [kaynak hizmetleri belgesindedir](tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md); bu şema belgesindeki 2–3. görev doğrulama kaydı tarihsel teslim olarak korunur.

6–8. görevlerin tek gün/ilerlemeli hesap ve atomik tipli gün yazımı da tamamlandı; uygulama ve testler [hesaplama ve saklama belgesindedir](tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md). Yeni migration gerekmedi; gerçek tarihsel kayıt üretilmedi. Kalıcı iş/worker, kurtarma ve yayın görevleri açık kalır.

## 1. İki farklı sezon bağımlılığı

2023–2024 için tarihsel veri seti kurulurken iki bağımlılık birbirinden ayrılır:

1. **Hedef sezonun ortak ham girdisi:** 2023–2024'ün kapanmış normal sezonuna ait hazır, tam `annual` türünde `ml.card_input_snapshots` kaydı ve `ml.card_input_rows`. Buradaki `annual` snapshot türü ham kaynak kapsamını anlatır. Hedef sezonun hesaplanmış annual sonuç kartı gerekmez; böyle bir sonuç günlük geçmişe referans veya prior olarak verilmez.
2. **Önceki sezonun sabit referansı:** 2022–2023'ün belirli `published/full/annual` `ml.card_publications` kaydı ve bu yayındaki kişisel kartlar. Yayın kimliği veri setinde sabitlenir. Oyuncunun bu manifest'teki kartı yoksa kişisel bağ `null` kalır; başka sezon kartı sessizce seçilmez.

Tam hedef sezon snapshot'ı bir kez dondurulur; her maç günü için yeniden bütün `card_input_rows` yazılmaz. Yeni kaynak katmanı bu snapshot'ı ve frozen maç/tarih/roster kataloğunu paylaşır. Birden fazla tarih aralığı veya aynı kaynağı kullanan sürüm ortak kaynağa bağlanabilir. Oyuncu-gün hesabının sıkı `<D` filtresi sonraki görevlerde bu kaynaktan uygulanır; tam sezonun varlığı gelecek maç kullanımına izin vermez.

`historical_card_sources.source_hash`, bağlı snapshot'ın **tam `input_hash` değeriyle aynı** olmak zorundadır. Yeni bir serbest kaynak etiketi değildir. Kaynak ve hesap ayarı değişirse eski setin girdileri güncellenmez; yeni kaynak veya veri seti kimliği kullanılır.

## 2. Sekiz yeni tablo ve ilişkiler

Yeni tablolar mevcut `ml` şemasına eklenir. Önceden var olan 14 ML tablosunun alanları veya mevcut annual/daily veri sözleşmesi değiştirilmez; toplam ML tablo sayısı 22 olur. `nba` kaynak şeması bu teslimde değiştirilmez.

| Tablo | Anahtar | Saklanan bilgi |
| --- | --- | --- |
| `ml.historical_card_sources` | `source_id` | Hedef sezon, ortak raw snapshot kimliği, snapshot hash'i, gözlem/maç sayıları, capture/seal zamanı |
| `ml.historical_card_source_games` | `(source_id, game_id)` | Frozen maç günü, dışlama durumu, sıralı canonical roster kimlikleri, satır hash'i |
| `ml.historical_player_datasets` | `dataset_id` | Kaynak, önceki annual yayın, daily profil, hedef sezon/tarih aralığı, sözleşme ve set hash'i, beklenen kapsam, yayın durumu/kanıtı |
| `ml.historical_dataset_days` | `(dataset_id, as_of_date_exclusive)` | Beklenen oyuncu sayısı ve tek günün pending/building/ready/failed checkpoint'i |
| `ml.historical_player_days` | `player_day_id` | Set/gün/oyuncu kimliği, kişisel annual bağ, kalite/kapsam, gün farkları, input/result hash'i, açıklama metadata'sı |
| `ml.historical_player_windows` | `(player_day_id, window_size)` | Sezon/5/10/20 örneklemi, yarı ömür, tarih/sayı desteği, katılım/ilk beş/H2 süre payı ve sınırlı pencere maç ID'leri |
| `ml.historical_player_window_halves` | `(player_day_id, window_size, scope)` | H1 veya H2 için tipli metrik, yardımcı oran ve atış özetleri |
| `ml.historical_dataset_jobs` | `job_id` | Gelecekteki sezon hazırlama isteğinin kimliği, bağımlılıkları, idempotency/retry/checkpoint ve durum iskeleti |

```mermaid
erDiagram
    card_input_snapshots ||--o{ historical_card_sources : "target raw input"
    historical_card_sources ||--o{ historical_card_source_games : "frozen catalogue"
    historical_card_sources ||--o{ historical_player_datasets : "shared source"
    card_publications ||--o{ historical_player_datasets : "previous annual"
    card_calculation_profiles ||--o{ historical_player_datasets : "daily profile"
    historical_player_datasets ||--o{ historical_dataset_days : "match days"
    historical_dataset_days ||--o{ historical_player_days : "prefix universe"
    player_season_cards o|--o{ historical_player_days : "exact personal reference"
    historical_player_days ||--o{ historical_player_windows : "0 5 10 20"
    historical_player_windows ||--o{ historical_player_window_halves : "H1 H2"
    historical_player_datasets o|--o{ historical_dataset_jobs : "optional binding"
    historical_card_sources o|--o{ historical_dataset_jobs : "optional binding"
```

`historical_player_datasets` hem set sürümü hem gelecekteki yayın manifest'idir. Ayrı tarihsel publication/head tablosu eklenmez. Model okuması ileride açık `dataset_id` üzerinden yapılır; değişebilen bir latest head'e zorlanmaz.

## 3. Kaynak kataloğu ve tarihsel oyuncu evreni

Kaynak kataloğu snapshot'ın **bütün** normal sezon maçlarını denetim için saklar. Her satırda `game_date`, `is_excluded`, `roster_player_ids` bulunur. **1 Kasım 2026 v2 güncellemesi:** `historical_card_sources.exclusion_policy` frozen politikanın sahibidir. Yeni `exclude_review_games_v2` kaynağında review maçının roster dizisi zorunlu boştur; bu kimlikler evrene girmez. Dahil maçın kimlik dizisi pozitif, tekil, dolu, artan sırada ve frozen input satırlarıyla eşleşmek zorundadır. Eski `retain_review_rosters_v1` kaynaklarında dışlanan kimliklerin korunması/dolu olması kuralı değişmez. Migration ve hash/politika bağı [tam dışlama belgesindedir](tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md).

Günün oyuncu evrenini tanımlayan `ml.historical_expected_players(source, reference, D)` fonksiyonu yalnız şunu birleştirir:

```text
Seçili önceki annual yayının oyuncuları
UNION
Kaynak kataloğunda game_date < D olan maçların roster oyuncuları
```

İkinci küme v2'de yalnız dahil maçların kimliklerini içerir; review maçlarında boş roster tutulur. V1'de eski dışlanan kimlikler korunur. Sayısal pencere üyeliğinde her iki sürümde dışlanan maçlara izin verilmez. Güncel depth chart, sezon sonu oyuncu listesi ve `D` gününün maç kadrosu erken güne taşınmaz.

Her veri setinin beklenen günleri, kaynak kataloğunda seçili kapsayıcı `from_date/to_date` aralığında bulunan farklı maç tarihleridir. Beklenen oyuncu-gün toplamı her günün bu ayrı prefix evreninden hesaplanır. Gelecek oyuncuları bütün günlere uygulayan sabit sezon evreni kabul edilmez. Önceki gözlemlerin seçimi, set aralığı sezon ortasında başlasa da hedef sezonun başından `D` öncesine kadar olan ortak kaynaktan gelir.

Tarih aralığı ve `AsOfDateExclusive` NBA kaynak takvimine bağlıdır; API/UI saat dilimi dönüştürmesi bu şemanın parçası değildir. `SourceCapturedAt`/`CreatedAt`/`CalculatedAt` bugünün teknik zamanını taşıyabilir. Tarihsel set bugün yeniden kurulmuş durumdur; bu alanlar geçmişte gerçekten yayımlanmış veri kanıtı olarak sunulmaz.

## 4. Sayısal saklama: dört pencere, sekiz yarı satırı

Bir oyuncu-gün için dört `historical_player_windows` satırı vardır:

- `window_size=0`: `SeasonToDate`; `half_life=NULL`.
- `window_size=5/10/20`: yakın pencereler; `half_life=window_size`.

Her pencereye `scope=H1/H2` olan iki `historical_player_window_halves` satırı bağlanır. Böylece bir oyuncu-gün bir metadata satırı, dört pencere satırı, sekiz yarı satırıyla temsil edilir. Sezon/gün/job/katalog satırları bunlara ek ortak metadata'dır. Yalnız oyuncu-gün sayısını söylemek toplam fiziksel satır sayısını anlatmaz.

Yarı satırı, her istatistik için ayrı EAV satırı yerine sabit tipli geniş bir satırdır. 20 metrik şunlardır: `secondsPlayed`, `minutesPlayed`, `fgm`, `fga`, `fg2m`, `fg2a`, `fg3m`, `fg3a`, `ftm`, `fta`, `orb`, `drb`, `trb`, `ast`, `stl`, `blk`, `tov`, `pf`, `pts`, `rosterMinutesPlayed`. Fiziksel kolon önekleri snake_case'tir.

| Tipli grup | Kalıcı alanlar |
| --- | --- |
| `HistoricalMetricValues` | `Total`, `PerGame`, `ValidGames`, `MissingGames`, `WeightedTotal`, `WeightedPerGame`, `WeightSum`, `EffectiveGames` |
| `HistoricalRatioValues` | `Value`, `WeightedValue`, ham/ağırlıklı pay ve payda, `ValidGames`, `MissingGames` |
| `HistoricalShootingValues` | `Raw` oran grubu, `SmoothedValue`, `AnnualReference`, `AnnualOnly`, `MissingReason`, `PriorAttempts` |

Pencere satırı `Participation`, `StarterFrequency`, `H2TimeShare` oranlarını tutar. Yarı satırı `ft/fg2/fg3` atışlarını ve `fg2AttemptShare`, `fg3AttemptShare`, `ftAttemptRatio`, `efg`, `astTov`, `courtTimeShare`, `teamFgaShare`, `teamFtaShare`, `teamFg3aShare` oranlarını tutar. Atış prior'u her üç grupta 20'dir. Null/sıfır ve destek alanları korunur.

Bu gruplar EF complex property eşlemesidir; ayrı tablo veya JSON nesnesi değildir. Örneğin `Pts.PerGame` → `pts_per_game`; `Ft.Raw.WeightedDenominator` → `ft_raw_weighted_denominator` olur. İleride toplu model okuması yalnız ihtiyaç duyduğu sayısal kolonları seçebilir. Bu teslimde henüz bu okuma servisi yoktur.

PostgreSQL sayısal alanları sabit ölçek sınırı olmayan **`numeric`** olarak tanımlanır. Mevcut C# `decimal` sonucunu `numeric(…,6)` benzeri bir tanımla yuvarlamak yapılmaz. `secondsPlayed` ve `minutesPlayed` özetleri ayrı ayrı saklanır: mevcut hesaplayıcının gözlem bazında saniyeyi dakikaya bölüp sonra toplamasıyla, bitmiş saniye toplamını sonradan bölmek son basamakta farklı sonuç verebilir. Küçük dakika tekrarı mevcut hesap sonucunu birebir korumak içindir; formül/profil değişmez.

## 5. Tekrarlanan veri sınırı

| Bilgi | Fiziksel tercih |
| --- | --- |
| Ham hedef sezon gözlemleri | Mevcut snapshot/input satırlarında bir kez; bütün günlere tekrar kopyalanmaz |
| Annual yayın, profil, kaynak, sezon ve tarih aralığı | Set kaydında ortak bağlar |
| Oyuncunun kişisel annual kartı | Oyuncu-günde nullable kimlik; tam kart payload'ı kopyalanmaz |
| Sezon özetinin bütün maç ID listeleri | Pencere 0 için `played_game_ids/roster_game_ids=NULL`; gerekirse ortak kaynağın oyuncu/`<D`/dışlama seçimiyle açıklanır |
| Yakın pencere maç ID listeleri | 5/10/20 ile sınırlı diziler; sayı ve izinli geçmiş üyeliği doğrulanır |
| Sayısal özellikler | Hazır tipli sonuç kolonları; backtest okumasında maç geçmişinden yeniden hesaplanmaz |
| Sorunlar/takım dönemleri | Oyuncu-gün `issues_json/team_stints_json`, yarı `issues_json`; yalnız açıklama metadata'sı |
| Pencere farkları | Kaydedilmiş kısa/uzun değerlerden okuma sırasında aritmetik projeksiyon; yeni bir ham maç hesabı veya ayrı fark tablosu gerekmez |

Yeni tablolarda bütün `DailyStateResult` için ikinci bir `payload_json` kopyası bulunmaz. Eski günlük kayıtlar kendi mevcut JSON sözleşmesiyle kalır. İki yolu birleştirmek için eski payload'ları topluca yeni tablolara taşımak veya her model denemesinde yeniden üretmek bu teslimin parçası değildir.

Geniş tipli satır yaklaşımı daha az satır/anahtar/join ile sayısal alanları doğrudan seçmeyi hedefler. Bunun gerçek süre, disk ve bellek kazancı henüz ölçülmemiştir. Dar kolon projeksiyonları, EF izleme davranışı, batch büyüklüğü ve indeks kullanımı sonraki servis/pilot görevlerinde ölçülecektir. Bu belge maksimum performansın kanıtlandığını iddia etmez.

## 6. Anahtarlar, foreign key ve okuma indeksleri

Bütün yeni FK'ler `Restrict` davranışındadır. Canonical oyuncu/maç/sezon veya eski ML kayıtları silindiğinde tarihsel kanıtın cascade ile yok edilmesine izin verilmez. `historical_player_days` doğrudan `(dataset_id, as_of_date_exclusive)` gününe, pencere oyuncu-güne, yarı birleşik pencere anahtarına bağlanır.

| İndeks / kural | Gerekçe |
| --- | --- |
| Unique `historical_card_sources(source_hash)` | Aynı frozen snapshot kimliğine ikinci kaynak üretmemek |
| Unique `historical_player_datasets(dataset_hash)` | Aynı hesap bağımlılığı/kapsam kimliğini çoğaltmamak |
| Unique `historical_player_days(dataset_id, as_of_date_exclusive, player_id)` | Bir set/gün/oyuncu için tek durum; gün bazlı okumanın ana indeksi |
| `historical_player_days(player_id, dataset_id, as_of_date_exclusive)` | Bir oyuncunun seçili setteki kronolojik durumlarını okumak |
| `historical_card_source_games(source_id, game_date, game_id)` | Ortak kaynakta tarih prefix'i ve maç günleri |
| `historical_dataset_days(dataset_id, status, as_of_date_exclusive)` | Eksik/ready günleri ve gelecekteki checkpoint taraması |
| Kaynak ve set `(season_end_year, created_at)` | Sezonun sürümlerini listeleme |
| Unique `historical_dataset_jobs(idempotency_key)` | Açık isteğin teknik tekrarını ayırmak |
| `historical_dataset_jobs(status, job_id)` | Gelecekteki kuyruk taraması |
| Partial unique `historical_dataset_jobs_one_active` | Tarihsel kuyruk içinde en çok bir queued/capturing/running/cancel_requested iş |

Kaynak, profil, annual yayın, parent job ve kişisel annual kart FK'leri için de ilgili lookup indeksleri vardır. Pencere/yarı tablolarının birleşik PK'leri player-day üzerinden join'i destekler. JSON içeriğinde model filtresi veya tüm sayısal alanlara ayrı indeks eklenmez; henüz görülmemiş sorgular için varsayımsal indeks çoğaltılmaz.

Hash alanlarının biçimi lowercase 64 haneli hex olarak check edilir. `source_hash` snapshot'a karşı eşitlik kontrolünden geçer. `dataset_hash`, `row_hash`, `result_hash` ve `manifest_hash` için hash formatı/benzersizlik, hesabın doğru yapıldığının kanıtı değildir; üretici ve sayısal doğrulama görevleri bu anlamı sağlayacaktır.

## 7. Seal ve yayın yaşam döngüsü

Kaynak yaşam döngüsü `capturing → ready` olur. İlk insert hazır kaynak yaratamaz. Kaynak mühürlenirken snapshot'ın ready/annual/complete/accepted/closed, tam canonical maç/oyuncu kapsamı ve hash eşleşmesi aranır. Katalog maçları ve toplam input gözlem sayısı da tam eşleşmelidir. Katalog satırları eklendikten sonra güncellenemez/silinemez; ready kaynak değiştirilemez/silinemez. Katalog insert'i ve source seal aynı source row lock'unu kullanır; seal sonrasında yeni alt satır giremez.

Veri seti önce `building` olarak açılır; kimliği ve bağımlılıkları sabittir. `failed` durumunu taşıyabilir. Bütün beklenen tarihler aynı gün listesiyle hazır ve beklenen oyuncu-gün toplamı tamamlanmadan `published` olamaz. Yayımlanmış sette `published_at/manifest_hash` gerekir; yayımlanan set ve tamamlanmış günler değiştirilemez. Eski yayına yeni kaynak takmak yerine yeni set kurulur.

Günler `pending/building/ready/failed` durumlarını taşır. Bir gün yalnız kendi frozen takviminde yer alabilir ve beklenen oyuncu sayısı `historical_expected_players` ile eşleşmelidir. Güne veri yazmak için hem set hem gün `building` olmalıdır. Yazma ve günün ready yapılması aynı dataset row lock'una bağlanır; sonradan ready güne ekleme/güncelleme kapatılır. Gün, oyuncu-gün, pencere ve yarı kayıtlarının silinmesi hazırlık aşamasında da yasaktır; atomik günlük yazma ve teknik yeniden deneme sonraki servis görevlerinde bu audit sınırını koruyacaktır.

Bir gün mühürlenmeden önce her beklenen oyuncu için tek kayıt, **tam dört pencere ve sekiz yarı satırı** gerekir. Sezon penceresi dahil oyuncu gözlem sayısına eşleşir; kayıt durumu ve son gözlem/oynama gün farkları onunla uyumlu olmalıdır. Player-day insert'i canonical evren üyeliğini ve tam seçilmiş önceki annual kartı kontrol eder. Kapsam sayıları yalnız `<D` katalog prefix'inden gelir.

Yakın pencere üyeleri aynı oyuncunun aynı frozen kaynaktaki **dışlanmamış `<D` maçlarından** olmalıdır. Oynanan maç ID'leri frozen girdide doğrulanmış `Played` gözlemine bağlanır; DNP oynanan maç listesine giremez. Pencere boyu/yarı ömür (yakın pencere için null olamaz), ID liste boyu/tekillik, destek sayıları ve yarı scope'u check edilir. Sezon penceresine sınırsız geçmiş ID dizisi konamaz. Bu korumalar şekil, zaman ve soy bağı tutarlılığı sağlar; hangi son N maçın hesaplayıcı tarafından seçildiğini ve sayısal formüllerin doğruluğunu yeniden hesaplayıp ispatlamaz. Bunlar 6–8. görevlerin hesap eşitliği testleridir.

SQL korumalarının kaynakları:

- [HistoricalDatasetSourceGuards.cs](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalDatasetSourceGuards.cs): kaynak seal'i, frozen katalog, prefix evreni ve set yayın zarfı.
- [HistoricalDatasetStateGuards.cs](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalDatasetStateGuards.cs): gün/oyuncu/pencere/yarı yazma ve seal kuralları, job audit iskeleti.

## 8. Job iskeletinin sınırı

`historical_dataset_jobs` şu durumları taşıyabilir: `queued`, `capturing`, `running`, `cancel_requested`, `succeeded`, `partial`, `failed`, `cancelled`, `interrupted`. Kaynak ve set bağı ilk istek sırasında henüz üretilmemiş olabileceği için `source_id/dataset_id` nullable'dır; bağ kurulduktan sonra başka kimlikle değiştirilemez. Başarılı işin kaynağı/seti ve bitiş zamanı gerekir; bağlı set published olmalıdır. Son tamamlanan tarih ready bir güne bağlanır ve geriye gidemez.

Parent retry, durmuş işin sezon/aralık/ref/profil bağımlılıklarını ve varsa frozen kaynak/set kimliklerini korur. Terminal işler değiştirilemez, audit satırı silinemez. Aktif durumlar arasındaki tam geçiş grafiği ve iş sahibi worker'ın yazma yetkisi bu iskeletin teslimi değildir. Tek aktif iş indeksi yalnız tarihsel tablonun kendi içindeki eşzamanlılığı sınırlar. Mevcut annual/daily üretimle ortak admission, worker sahipliği, iptal/progress/recovery servisi **henüz bağlanmadı**; checklist'in 9–10. görevleridir. Bu DB tablosunun bulunması, bir işin kendiliğinden başlayacağı anlamına gelmez.

## 9. Mevcut uygulamayla uyumluluk

Yeni domain kayıtları [HistoricalDatasetRecords.cs](../../src/NbaBetMotor.Domain/Entities/PlayerCards/HistoricalDatasetRecords.cs) ve [HistoricalPlayerWindowRecord.cs](../../src/NbaBetMotor.Domain/Entities/PlayerCards/HistoricalPlayerWindowRecord.cs) içindedir. [NbaDbContext](../../src/NbaBetMotor.Infrastructure/DataAccess/NbaDbContext.cs) sekiz yeni DbSet sunar. Eşlemeler [HistoricalDatasetRecordConfigurations.cs](../../src/NbaBetMotor.Infrastructure/DataAccess/Configurations/PlayerCards/HistoricalDatasetRecordConfigurations.cs) ve [HistoricalPlayerWindowRecordConfiguration.cs](../../src/NbaBetMotor.Infrastructure/DataAccess/Configurations/PlayerCards/HistoricalPlayerWindowRecordConfiguration.cs) içindedir.

Saklama kayıtları Application sonuç tiplerini Domain'e bağımlı hale getirmez; sonradan eklenecek adaptör onaylı `DailyStateResult/CardWindowSummary` değerlerini bu tipli alanlara eşleyecektir. İş kuralı, veri erişimi ve UI bu aşamada birbirine bağlanmaz. Mevcut `ICardPersistenceStore`, annual/daily servisleri ve UI sözleşmesi çalışmaya devam eder. Bu görev eski günlük kayıtları yeni setlere otomatik dönüştürmez.

Migration: [`20261029201735_AddHistoricalPlayerDatasetStorage`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/20261029201735_AddHistoricalPlayerDatasetStorage.cs). Yalnız yeni sekiz tabloyu ve onlara ait guard fonksiyon/trigger/indexleri ekler. `Down`, tarihsel tablolarda saklanmış veri/audit varsa silerek geri alamaz; boş altyapı için izole rollback/reapply yolu test edilir. Gerçek kurulum mevcut NBA/ML satırlarını veya annual/daily yayınlarını değiştirmemelidir.

## 10. Doğrulama ve kurulum kaydı

29 Ekim 2026'da çözüm derlemesi **0 uyarı / 0 hata** ile tamamlandı. `has-pending-model-changes` bekleyen model değişikliği olmadığını doğruladı. [HistoricalDatasetStorageVerification.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalDatasetStorageVerification.cs) içindeki **55 izole PostgreSQL kontrolü** geçti. Sentetik DB satırları gerçek sezon üretimi veya sayısal model başarısı değildir.

| Kontrol | Durum |
| --- | --- |
| EF model/snapshot uyumu, build | Geçti: 32 NBA + 22 ML tablo ve 14 view; 0 uyarı/0 hata |
| Yeni boş DB'ye migration; boş rollback ve reapply | Geçti; kaynak/set/job verisi varken rollback ayrıca reddedildi |
| Kaynak/katalog seal'i, `<D` evreni ve tam annual referans kontrolleri | Geçti; gelecek oyuncu ve yanlış sezon/profil reddi dahil |
| Review dışlamasının frozen katalogda korunması | Geçti; ilk maç dışlandığında oyuncular evrende kaldı, sayısal gözlem desteği sıfır ve no_usable_history oldu; eski kaynak değişmedi |
| Tipli kolonlarda null/sıfır ve tam decimal round-trip | Geçti; 28 basamaklı decimal, oran ve dengelenmiş oran EF complex mapping ile aynı döndü |
| Dört pencere/sekiz yarı tamamlanmadan seal'i reddetme | Geçti; eksik gün/set yayını reddedildi |
| Pencere yarı ömrü ve played üyeliği | Geçti; NULL/yanlış yarı ömür ve DNP'nin oynanan maç listesine alınması reddedildi |
| Ready gün/published set değişmezliği ve iş iskeleti | Geçti; durum/sayısal kayıt değişikliği, duplicate oyuncu-gün/iş, geçersiz checkpoint ve referans değişimi reddedildi. Tam runtime retry/recovery bu testin kapsamı değildir |
| Mevcut annual/daily/backend doğrulamalarında regresyon | Geçti; 97 saf, 77 annual generation, 103 daily generation, 153 persistence, 64 daily management, 22 worker ve 49 annual management kontrolü; mevcut parser/workflow/review/gerçek API paketi de geçti |
| Gerçek DB'ye eklemeli kurulum ve mevcut veri koruma kanıtı | Tamamlandı; önceki 46 tablo ve 14 NBA view korundu, sekiz yeni tarihsel tablo boş |

Tam komut: `python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py`. Paket bütün geçici veritabanlarını temizledi. Kaynak DB'nin 32 NBA ve o sırada kurulu 14 ML tablosunun tam satır fingerprint'leri, ML tablo listesi ve EF migration geçmişi testler boyunca değişmedi; gerçek günlük durum sayısı 0 kaldı. Yeni gerçek set veya iş oluşturulmadı. İlerlemeli hesap ya da hız karşılaştırması bu paketin sonucu olarak ileri sürülmez.

Testlerden sonra `20261029201735_AddHistoricalPlayerDatasetStorage` yerel geliştirme veritabanına uygulandı. Kurulum öncesi/sonrası **46 mevcut tablonun bütün satır fingerprint'leri ve 14 NBA view tanımı** aynı kaldı; migration geçmişine yalnız beklenen kayıt eklendi. Mevcut 2.892 annual kart satırı ve 4 yayın korundu. Şema 32 NBA + 22 ML tablo oldu; yeni sekiz tarihsel tablonun tamamı boş. Günlük durum, günlük iş ve annual iş sayıları 0/0/0 kaldı. Gerçek kaynak capture'ı, veri seti üretimi veya cron tetiklenmedi.

2–3. görev kapanışında doğrulanmış sayılmayan işler: kaynak hizmetleri, ilerlemeli hesap eşitliği, tam sezon performansı/depolama ölçümü, kuyruğun runtime davranışı ve tarihsel UI. Kaynak hizmetleri daha sonra 4–5. görevlerde izole testlerle tamamlandı; gerçek sezon kaynağı dondurulmadı. Diğer işler kendi sonraki checklist görevlerinde tamamlanır. Bu aşama gerçek tarihsel veri üretimini başlatmaz.
