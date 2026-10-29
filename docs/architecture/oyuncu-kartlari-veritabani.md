# Oyuncu kartları: dondurulmuş girdi ve veritabanı katmanı

Tarihsel veri seti ek teslimi (29 Ekim 2026): `20261029201735_AddHistoricalPlayerDatasetStorage`, ortak ham sezon snapshot'ını paylaşan kaynak kataloğu, veri seti/gün/oyuncu/pencere/yarı ve iş iskeleti için sekiz tablo ekledi; toplam **22 ML tablosu** oldu. 55 yeni izole PostgreSQL kontrolü ve mevcut backend paketi geçti. Yerel kurulumda önceki 46 tablonun tüm satır fingerprint'leri ve 14 NBA view aynı kaldı; yeni tablolar boş. Mevcut günlük/annual guard'ları veya verileri değiştirilmedi. [Tarihsel şema ve doğrulama belgesi](tarihsel-oyuncu-veri-seti-veritabani.md) ayrıntıları içerir; bu belgenin aşağıdaki eski teslim sonuçları tarihsel kayıttır.

Bu belge, oyuncu kartları geliştirme planının 4. adımındaki kalıcı saklama tasarımını ve uygulanmış kodun davranışını açıklar. Hesap formüllerinin ayrıntısı [saf hesaplama belgesindedir](oyuncu-kartlari-saf-hesaplama.md). Buradaki amaç, bir kartın hangi kaynak görünümünden, hangi hesaplama profiliyle ve hangi yıllık referansla üretildiğinin sonradan tekrar bulunabilmesidir.

Günlük yönetim teslimi (28 Ekim 2026): `20261028155257_AddDailyCardManagement`, iki kalıcı iş/gün tablosuyla ML tablo sayısını 13'e çıkarır, günlük review dışlamasını açar. Migration yerel DB'ye uygulandı; önceki 43 tablonun satır fingerprint'leri ve 14 view tanımı korundu. Gerçek günlük durum/iş/gün kayıtları 0/0/0. Kaynak manifesti, UI, API, retry ve owning-job yayın bariyeri [günlük yönetim belgesinde](oyuncu-kartlari-gunluk-uretim-yonetimi.md) açıklanır. Bu belgenin 4. adım sonuçları tarihsel teslim kaydıdır.

Sabit sezon yönetimi (29 Ekim 2026): `20261029140337_AddAnnualCardManagement`, `ml.annual_card_jobs` tablosunu ekledi; toplam **14 ML tablosu** oldu. Annual işte önceki sezon referansı bulunmaz. İstek anahtarı/aktif iş tekilliği, durum/sayaç/success check'leri ve Restrict bağlantılar korunur. Dolu iş tablosunun rollback ile silinmesi engellenir. Yerel kurulumda mevcut **45 tablonun bütün satır fingerprint'leri ve 14 NBA view tanımı** aynı kaldı; 2.892 annual kart satırı ve 4 mevcut yayın korundu. Yeni annual işler ve günlük durum/iş/gün sayıları 0/0/0/0 kaldı. Sahip run/yayın doğrulaması ve atomik job başarısı [ilk kurulum belgesindedir](oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md).

5. adımda eklenen `20261028120157_AddPlayerCardReviewExclusions`, snapshot'a `review_policy` ve `excluded_games_json` alanlarını ve ek DB korumalarını getirir. Önceki snapshot'lar `block/[]` varsayılanlarıyla korunur. Explicit annual dışlama politikası, v3 kart kapsamı ve tamamlanan gerçek yayınlar [sezon üretimi belgesinde](oyuncu-kartlari-sezon-uretimi.md) açıklanır; bu belgedeki 4. adım sonuçları o teslimin tarihsel kaydıdır.

Temel ayrım şudur: kaynak veriyi okumak, hesaplama yapmak, bir çalışmayı tamamlamak ve sonucu yayınlamak ayrı işlemlerdir. Birinin başarılı olması diğerinin kendiliğinden gerçekleştiği anlamına gelmez.

## 1. Katmanlar ve sorumluluklar

| Katman | Bileşen | Sorumluluk |
| --- | --- | --- |
| Application | `ICardInputReader`, `CardInputReadRequest`, `CardInputCapture` | Kaynak okuma isteğinin ve yakalanmış girdinin sözleşmesi. |
| Application | `ICardPersistenceStore` ve saklama DTO'ları | Snapshot, hesap sonucu, çalışma ve yayın işlemlerinin sözleşmesi. |
| Application | `SeasonCardCalculator`, `DailyStateCalculator` | Veritabanından bağımsız saf hesaplama. |
| Domain | `Entities/PlayerCards` | `ml` şemasında saklanan kayıtların yapısı. |
| Infrastructure | `CardInputReader` | NBA kaynaklarından review-aware ve tutarlı okuma. |
| Infrastructure | `CardPersistenceStore` | Transaction, içerik kimliği, sonuç saklama, çalışma ve yayın kuralları. |
| Infrastructure | EF yapılandırmaları ve migration | Tablolar, indeksler, foreign key'ler ve veritabanı korumaları. |

Başlıca kod kaynakları:

- [Okuma sözleşmeleri](../../src/NbaBetMotor.Application/PlayerCards/Persistence/CardInputCaptureContracts.cs)
- [Saklama sözleşmesi](../../src/NbaBetMotor.Application/PlayerCards/Persistence/ICardPersistenceStore.cs)
- [Kaynak okuyucu](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardInputReader.cs)
- [Snapshot ve sonuç saklama](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardPersistenceStore.cs)
- [Çalışma kayıtları](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardPersistenceStore.Runs.cs)
- [Yayın ve head yönetimi](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardPersistenceStore.Publications.cs)

Bu adım HTTP endpoint'i, zamanlanmış görev, worker döngüsü veya arayüz eklemez. Sözleşmeler uygulama katmanındaki servisler içindir. Bir sonraki aşamadaki job veya API, bu işlemleri açıkça çağıracaktır.

## 2. Bir kartın kalıcı hale gelme akışı

1. Çağıran taraf annual/daily türünü, hedef sezonu, daily ise hariç tutulan son tarihi ve hedef oyuncu kümesini belirler.
2. `CardInputReader`, maç metadatasını ve Q1–Q4 review-aware gerçeklerini tek tutarlı kaynak görünümünden okur.
3. `CaptureAsync`, oyuncu/maç girdilerini, kaynak kanıtlarını ve kapsam bilgisini bir input snapshot'a yazar. Snapshot ancak bütün satırları yazıldıktan sonra `ready` olur.
4. `CalculateSeasonAsync` veya `CalculateDailyAsync` bu dondurulmuş girdiyi saf hesaplayıcıya verir ve sonucu saklar. Hesaplama sırasında yeniden canonical box score okunmaz.
5. İstenirse bir run, beklenen bütün oyuncuların teknik hesaplama durumlarını kaydeder.
6. `PublishAsync`, kapsam ve kalite koşullarını tekrar doğrular; tek transaction içinde manifesti, manifest satırlarını ve head işaretçilerini yayınlar.

Bu nedenle aynı input snapshot üzerinde tekrar hesaplama, daha sonra canonical veride yapılan düzeltmelerden etkilenmez. Düzeltmenin yeni kartlara girmesi için yeniden kaynak yakalama gerekir.

## 3. İstek ve kapsam sözleşmesi

`CardInputReadRequest` aşağıdaki kararları açıkça taşır:

| Alan | Anlam |
| --- | --- |
| `Kind` | `annual` veya `daily`. |
| `SeasonEndYear` | Canonical sezonun bitiş yılı; örneğin 2026–27 sezonu için 2027. |
| `AsOfDateExclusive` | Daily veride yalnız `GameDate < cutoff` maçlarını dahil eder. Annual istekte boş olmalıdır. |
| `PlayerIds` | Pozitif, benzersiz ve boş olmayan hedef oyuncu kümesi. Her oyuncunun canonical kimliği bulunmalıdır. |
| `ExpectedPlayerIds` | Seçilmiş hesaplama hedefinden ayrı bildirilen tam oyuncu evreni; full yayın için zorunlu kanıt kümesi. |
| `PlayerUniverseVersion` | Tam oyuncu evreninin hangi tanım/sürümle oluşturulduğu. Full yayında boş olamaz. |
| `ExpectedGameIds` | Kaynak kataloğundan beklenen maç evreni; tamamlık kontrolünün karşılaştırma kümesi. |
| `SourceCatalogVersion` | Bu beklenen evrenin hangi katalog sürümünden geldiği. |
| `SeasonClosureConfirmed` | Annual sezon kapanışının çağıran tarafından doğrulandığı bilgisi. |
| `QualityAccepted` | Kaynağın nullable alan/kalite politikasının çağıran tarafından kabul edildiği bilgisi. |

Daily tarih, hedef sezon için önceki yılın 1 Ekim'i ile bitiş yılının 1 Ekim'i arasındaki sözleşme sınırında doğrulanır. Bu sınır iş takvimi için bir okuma doğrulamasıdır; kaynak işlerinin o tarihte tamamlandığını kanıtlamaz.

`PlayerIds` kadro keşif mekanizması değildir. Bu adım, verilen oyuncuların varlığını ve tutarlılığını doğrular; ligde hedeflenmesi gereken bütün oyuncuları kendiliğinden bulduğunu iddia etmez. Seçilmiş oyuncuların tam hedef evrenine eşit olduğu ayrıca `ExpectedPlayerIds` ve `PlayerUniverseVersion` ile bildirilmelidir. Bu kanıt olmadan hesaplama ve subset yayın yapılabilir; full yayın engellenir.

Evren bilgisi bu aşamada güvenilen backend çağırıcının attestation'ıdır; independent bir lig/kadro keşif servisi değildir. Yetkili, cutoff-aware evren üretimi 8. adımdaki koordinatörün sorumluluğudur. Planın kuralına göre o kesimde bilinen canonical oyuncu/kadro gözlemleri ile seçilen annual referans evreni birlikte değerlendirilmelidir. Yalnız current-season maçlarında gözlenen oyuncuları almak, bu sezonda henüz oynamamış annual referans oyuncularını düşürebilir. Bugünkü depth chart veya gelecekteki ilk katılım da geçmiş evreni dolduramaz.

## 4. `ml` şemasındaki on bir tablo

Migration: [`20261028105310_AddPlayerCardStorage`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/20261028105310_AddPlayerCardStorage.cs).

| Tablo | Saklanan bilgi | Temel kimlik veya ilişki |
| --- | --- | --- |
| `card_calculation_profiles` | Hesaplayıcı, sayısal sözleşme ve parametre sürümü. | Tür + profil sürümü; profil hash'i. |
| `card_input_snapshots` | Dondurulmuş okumanın başlığı, seçilen/beklenen oyuncu ve maç kümeleri, universe sürümü, cutoff ve kanıtlar. | Benzersiz `input_hash`; snapshot ID. |
| `card_input_rows` | Bir snapshot içindeki oyuncu–maç girdisi ve kaynak izi. | Snapshot + oyuncu + maç; satır hash'i. |
| `player_season_cards` | Bir oyuncunun annual kartı. | Oyuncu + sezon + profil + input hash. |
| `player_season_daily_states` | Daily cutoff sonucu ve kullanılan annual kart bağımlılığı. | Oyuncu + sezon + cutoff + profil + input hash + annual dependency hash. |
| `card_generation_runs` | Teknik çalışma, beklenen oyuncular, idempotency ve retry bağlantısı. | Run ID; idempotency anahtarı. |
| `card_run_items` | Çalışmanın oyuncu bazındaki durumu ve sonucu. | Run + oyuncu. |
| `card_publications` | Birlikte görünür hale gelen kartların manifesti. | Publication ID; benzersiz manifest hash'i. |
| `card_publication_items` | Manifestteki oyuncu ve exact annual/daily sonuç kimliği. | Publication + oyuncu. |
| `card_publication_heads` | Bir yayın ailesinin okunacak manifestini gösteren işaretçi. | Aile/cutoff veya daily-current anahtarı; revision. |
| `player_profile_curve_points` | İleride gelişim eğrisi için kullanılacak sayısal nokta temeli. | Benzersiz semantic key; exact annual/daily sahipliği. |

NBA maç, oyuncu, sezon, franchise ve team-season kimlikleri yeniden üretilmez. İlgili canonical kayıtlara `Restrict` foreign key uygulanır. Böylece kaynak kimliğin silinmesi kart geçmişini zincirleme silemez. Snapshot satırları ayrıca o sırada kullanılan takım ve franchise kimliğini taşır.

JSON sütunlarının nesne olması, hash'lerin küçük harfli 64 haneli SHA-256 biçimi, desteklenen türler, H1/H2 kapsamı ve uygun nullable sahiplik gibi yapısal kurallar veritabanında da doğrulanır. JSON payload'ın bütün istatistik formülleri SQL ile yeniden hesaplanmaz; sayısal davranış saf hesaplayıcının ve sürüm sözleşmesinin sorumluluğudur.

## 5. Kaynak yakalama ve review-aware görünürlük

### 5.1 Tutarlı okuma

Bağımsız çağrıda okuyucu `RepeatableRead` transaction açar ve `SET TRANSACTION READ ONLY` uygular. Dışarıdan zaten `RepeatableRead` veya `Serializable` transaction verilmişse ona katılır; transaction'ın sahipliğini üstlenmez. `ReadCommitted` gibi daha zayıf bir dış transaction, karışık kaynak sürümlerine izin vermemek için reddedilir.

`CaptureAsync` kendi `RepeatableRead` yazma transaction'ını açar. Okuyucu aynı transaction'a katılır; bu durumda yalnız okuyucu bölümü yazma yapmaz. Ardından snapshot ve satırlar aynı transaction içinde saklanır. Kaynak okuma ile snapshot yazımı arasında bağımsız, değişebilir bir kaynak sorgusu bırakılmaz.

### 5.2 Maç evreni ve oyuncu satırı farklı şeylerdir

Kaynak maç evreni, hedef sezondaki `final`, `regular_season` ve normal sezona sayılan maçların tamamından oluşur. Daily istekte tarih filtresi de uygulanır. Bu evren, seçilen oyuncuların roster satırlarından türetilmez.

Örneğin üç uygun maç varken hedef oyuncunun yalnız iki maçta roster kaydı olabilir. `GameIds` üç maçı da taşır; oyuncu girdisi iki satır olabilir. Oyuncunun bir maçta görünmemesi, o maçın kaynak kataloğundan kaybolduğu anlamına gelmez. Mevcut olmayan roster satırı otomatik DNP kaydına çevrilmez.

### 5.3 Q1–Q4 ve nullable gerçekler

Sayısal girdi, `PlayerPeriodBoxscore` ve `TeamPeriodBoxscore` review-aware görünümlerinden yalnız scope 1–4 için okunur. Full-game scope 0 veya uzatma, eksik çeyrek alanını doldurmak için kullanılmaz.

Oyuncu çeyreği ancak görünümde basic box score varsa ve etkin coverage `available` ise kullanılabilir. Takım coverage'ı ayrı değerlendirilir. Görünüm satırı yoksa veya review nedeniyle saklanmışsa ilgili oyuncu girdisi `HasCompleteCoverage=false` ve nullable istatistiklerle oluşturulur. Takım sayıları da yalnız kendi görünürlüğü uygunsa taşınır.

Kaynakta doğrulanmış sıfır `0` olarak, bilinmeyen alan `null` olarak korunur. DNP/unknown katılımı okuyucuda sayısal sıfıra çevrilmez; katılım ile coverage'ı birlikte yorumlayan sıfır türetme kuralı saf `ScopeProjector` katmanındadır.

### 5.4 İnceleme ve kaynak izi

Her oyuncu–maç satırının provenance JSON'u şu bilgileri içerir:

- O anda okunan canonical maç ve roster metadatası.
- Her çeyreğin görünüm satırı varlığı ve etkin oyuncu/takım coverage'ı.
- Ham coverage kayıtları ve kaynak snapshot kimlikleri.
- Geçerli veya onaylı review kayıtları; sürüm, görünürlük ve onay bilgileri.
- Görünür alan uyarıları ve ilgili source snapshot'ın URL, parser, HTTP ve body hash metadatası.

Ham coverage `available` olsa bile review-aware görünüm sayıları gizleyebilir. Her iki kanıt ayrı saklanır; yalnız ham coverage'a bakılarak sayısal alanın kullanılabilir olduğu varsayılmaz.

Geçerli, onaysız ve `KeepsApprovedData=false` review, capture kalitesini `blocked` yapar. Onaylı veriyi koruyan yeni taslak review ise mevcut review-aware görünürlük davranışına göre değerlendirilir; bütün review'lar tek bir genel dışlama kuralıyla gizlenmez.

## 6. Tarih sınırı ve historical reconstruction

`AsOfDateExclusive` maçların kaynak tarihini sınırlar. `SourceCapturedAt`, bu görüntünün veritabanından ne zaman yakalandığını gösterir. Bunlar farklı eksenlerdir.

Bugün geçmiş bir cutoff için capture yapıldığında, o tarihten önce oynanmış maçların bugün review-aware olarak görünen halleri kullanılır. Maçın sonradan düzeltilen istatistiği veya bugünkü review durumu bu reconstruction'a girebilir. Bu adım geçmişte o gün gerçekten bilinen veriyi otomatik olarak geri kurmaz.

Bu nedenle provenance, `historical_reconstruction` bilgisini taşır. Gelecekte chronological test veya gerçek zamanlı tahmin kanıtı oluşturulurken, maç cutoff'ına ek olarak o anda yakalanmış snapshot'ın kimliği ve capture zamanı korunmalıdır. Sonradan üretilmiş geçmiş snapshot, kendiliğinden gerçek bir geçmiş tahmin girdisi sayılmaz.

Roster ve takım ilişkisi maçın `GamePlayers`/`TeamSeasons` kaydından alınır. Bugünkü current membership veya depth chart, geçmiş oyuncu–maç takımını tahmin etmek için kullanılmaz.

## 7. Kanonik JSON ve içerik kimliği

[`CardStorageJson`](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardStorageJson.cs), JSON nesne anahtarlarını ordinal sıraya koyar, sayıları kültürden bağımsız decimal biçimde yazar ve yinelenen nesne anahtarlarını reddeder. Dizi sırası korunur; içerik kimliği için küme kabul edilen oyuncu/maç kimlikleri çağıran kodda sıralanır.

Hash'ler UTF-8 metnin SHA-256 özetidir. Burada farklı hash'ler farklı soruları yanıtlar:

| Hash | Yanıtladığı soru |
| --- | --- |
| `ProfileHash` | Hangi formül/parametre/sayısal sözleşme kullanıldı? |
| `RowHash` | Bu oyuncu–maç girdisi ve provenance aynı mı? |
| `InputHash` | Bütün kaynak snapshot'ının kapsamı, durumu ve kanıtları aynı mı? |
| `ResultHash` | Saklanan hesap sonucu payload'ı aynı mı? |
| `AnnualDependencyHash` | Daily sonuç exact olarak hangi annual karttan veya eksik referanstan üretildi? |
| `ManifestHash` | Birlikte yayınlanan kapsam, bağımlılık ve sonuç kimlikleri aynı mı? |

Snapshot kimliğine tür, sezon, cutoff, seçilen/beklenen oyuncu kümeleri ve universe sürümü, gerçek/beklenen maç kümeleri, coverage/quality/closure bilgisi, evidence ve satır hash'leri girer. Yakalamanın yeni çalıştırılma saati olan `SourceCapturedAt` girmez. Kaynak provenance içindeki review/coverage/source tarihleri ise kaynak kanıtının parçasıdır; bu kanıt değişirse hash de değişebilir.

Dolayısıyla aynı kaynağı daha sonra tekrar okumak aynı snapshot'ı döndürebilir. Sayılar aynı kalsa bile kaynak katalog sürümü veya review kanıtı değişirse ayrı snapshot oluşabilir. `ResultHash` aynı kalırken `InputHash` farklı olabilir; bu, ayrı kaynak kanıtlarıyla eşit sayısal sonuca ulaşılmasıdır.

## 8. Hesap sonucu ve annual bağımlılığı

Annual hesaplama yalnız snapshot'taki oyuncu girdilerini kullanır. Daily hesaplama aynı şekilde dondurulmuş current-season girdisiyle, seçilmiş annual kartın payload'ını kullanır. Tür veya hedef oyuncu snapshot kapsamıyla uyuşmazsa hesaplama reddedilir.

Annual sonuç kimliği oyuncu, sezon, profil ve input hash üzerinden tekilleştirilir. Daily kimliği bunlara cutoff ve annual dependency hash'i ekler. Aynı kimlikle tekrar hesaplanan payload'ın hash'i eski sonuçtan farklıysa işlem hata verir: değişen formül veya sayısal davranış için profil/hesaplayıcı sürümü değişmelidir.

Annual referans varsa dependency hash'i `annual:<CardId>:<ResultHash>` içeriğinden üretilir. Referans yoksa `annual_reference_missing` için sabit bir hash kullanılır. SQL `NULL`'ını benzersizliğin belirsiz bir parçası yapmak yerine eksik referansın açık bir içerik kimliği bulunur.

Exact `CardId` özellikle gereklidir: iki annual kart eşit sayılar üretebilir, fakat ayrı kaynak snapshot'larına ve yayın manifestlerine ait olabilir. Daily sonuç eski annual karta bağlıyken yeni annual manifestine aitmiş gibi yayınlanamaz. Eşit sayılar, farklı kaynak bağımlılığını ortadan kaldırmaz.

Önceki saf sözleşmeler sürer: H1/H2, toplam ve maç başı metrikleri, daily season-to-date ve 5/10/20 pencereleri, aynı N yarı ömrü, aynı yarı/atış türü için 20 denemelik annual prior, nullable alan desteği ve sayısal rol/form farkları. Bunlar SQL'e kopyalanmaz; saklanan profil bu davranışın sürümünü tanımlar.

## 9. Teknik çalışma, readiness ve retry

Run, beklenen oyuncu kümesini snapshot ile birlikte dondurur. `full` run bu kümeyle tam eşleşmelidir; `subset` run kümenin dışına çıkamaz. `historical_daily_backfill`, saklanan çalışma türü olarak desteklenir ve daily hesaplama ailesine bağlanır.

Oyuncu satırlarının durumları `queued`, `running`, `succeeded` ve `failed` olabilir. Başarılı satır yalnız kendisine ait, aynı snapshot/profil/sezon/cutoff ve annual manifest bağımlılığıyla uyumlu sonucu bağlayabilir. Başarısız satır hata kodu taşır. Sonuç bağlantısı yalnız başarılı satıra verilir.

Bütün beklenen satırlar terminal olmadan çalışma tamamlanamaz. Hepsi başarılıysa run `succeeded`, bir kısmı başarılıysa `partial`, hiçbiri başarılı değilse `failed` olur. Başarılı satırlar veya terminal çalışma sonucu sonradan başka sonuçla değiştirilmez.

Readiness ayrı hesaplanır:

| Koşul | `ReadinessStatus` |
| --- | --- |
| Kaynağı gizleyen açık review | `blocked_quality` |
| Maç evreni complete değil veya annual kapanış doğrulanmamış | `waiting_source` |
| Kaynak complete fakat kalite kabulü verilmemiş | `unknown` |
| Gerekli kaynak, kapanış ve kalite koşulları sağlanmış | `ready` |

Bu nedenle `succeeded + waiting_source` geçerli bir birleşimdir: hesaplanabilen girdiler teknik olarak hesaplanmış, fakat yayın için kaynak tamamlığı doğrulanmamıştır.

`IdempotencyKey`, aynı isteğin tekrarının aynı run'ı bulmasını sağlar. Aynı anahtarla farklı istek gövdesi reddedilir. `LogicalJobKey`, aynı mantıksal işin eşzamanlı aktif iki çalışmasını engeller.

Retry yeni run olarak açılır ve parent'a bağlanır. Terminal parent'ın snapshot'ı, profil ailesi, annual yayın referansı, kapsamı ve bütün beklenen oyuncu kümesi aynen korunur. Parent'taki başarılı satırlar yeni çalışmaya sonuç kimlikleriyle alınır; başarısızlar yeniden sıraya girer. Sadece başarısız oyuncuları seçip `full` işin evrenini daraltmak retry sayılmaz.

Bu adım iş çalıştırıcısı, otomatik yeniden başlatma, stale-run kurtarma veya iş saati belirlemez. Run kayıtları, sonraki koordinatörün bu davranışları kurabilmesi için kalıcı temeldir.

## 10. Atomik yayın ve okuma işaretçileri

`PublishAsync`, yayın talebinde verilen bütün oyuncu sonuçlarını aynı anda görünür yapmak içindir. Snapshot'ın yalnız `ready` olması yeterli değildir: kaynak readiness de `ready` olmalı, expected ve actual maç kümeleri tam eşleşmelidir.

Full yayın için ayrıca snapshot'ın seçilmiş oyuncuları, bağımsız alanlarda bildirilmiş `ExpectedPlayerIds` ile aynı olmalı ve `PlayerUniverseVersion` bulunmalıdır. Örneğin expected evren iki kişiyken yalnız bir kişinin capture edilmesi, tek kişilik snapshot'ın kendi içinde eksiksiz olmasına rağmen full yayına yetmez. Evren kanıtının hiç verilmemesi de full yayını engeller. Seçilmiş altküme ayrı `subset` ailesinde yayınlanabilir.

`SourceCoverage=complete`, beklenen maç kümesi ile actual maç kümesinin eşitliği ve katalog sürümüyle belirlenir. Bu bilgi tek başına bütün istatistik alanlarının dolu olduğu anlamına gelmez. Nullable alan ve warning politikası `QualityAccepted` ile ayrı kabul edilir; açık gizleyici review bu kabulü geçersiz kılar. Annual kapanış ise ayrıca çağıran attestation'ına dayanır.

Her yayın satırı exact sonuç kimliğiyle doğrulanır. Daily sonuç annual karta bağlıysa seçilen önceki sezon annual manifesti `full` olmalı ve o oyuncunun exact annual kart kimliğiyle eşleşmelidir. Referans manifestinde oyuncu için kart yoksa yalnız annual bağımlılığı gerçekten boş olan daily sonuç bu duruma uyabilir.

Yayın transaction'ı sırasıyla draft manifesti oluşturur, bütün manifest satırlarını yazar, manifesti `published` durumuna geçirir ve uygun head'leri günceller. İşlem geri alınırsa dış okuyucu yarım manifesti veya ona işaret eden head'i görmez. `GetPublicationAsync` yalnız published manifesti döndürür.

İki head amacı vardır:

- Exact head: annual sezon/profil/kapsamı veya daily sezon/profil/kapsam/cutoff'u için seçilmiş yayın.
- Daily current head: bir sezon ve profil için tam daily yayının en güncel cutoff'u.

Yeni bir exact head'in ilk oluşturulmasında önceki yayın kimliği aranmaz. Var olan exact head'e düzeltme yayınlarken `ExpectedHeadPublicationId` güncel kimlikle eşleşmelidir. Bu compare-and-set kontrolü, eski ekran veya eski işin başka bir düzeltmeyi sessizce ezmesini engeller.

Aynı immutable manifestin yeniden yayın isteği mevcut publication'ı döndürür; tekrar için yeni `ExpectedHeadPublicationId` gerekmez. Eski bir manifesti tekrar istemek, daha yeni düzeltmenin exact head'ini geri almaz.

`subset` yayın ayrı ailede saklanır ve tam daily current head'e yükselmez. Tam daily backfill, kendi eski cutoff head'ini oluşturabilir; daha ileri cutoff'taki current head'i geri götüremez. `AdvanceCurrentHead=false`, exact yayın yapıp current işaretçisini ilerletmemeyi sağlar.

Bu aşamada yayın talebi run ID'si gerektirmez. Run başarısı yayın anlamına gelmediği gibi, yayın da mutlaka belirli bir run'a bağlanmış olmak zorunda değildir. Yayının zorunlu kanıtı frozen snapshot, profil, exact sonuç kümesi ve seçilmiş annual manifestidir. Sonraki koordinatör run ile yayın çağrısının sırasını yönetecektir.

## 11. Eşzamanlılık ve transaction sınırı

Saklama işlemleri transaction'larını kendileri yönetir; dış transaction içinden nested write kabul edilmez. Profil, sonuç, logical iş ve yayın ailesi için transaction advisory lock kullanılır. Benzersiz indeksler aynı semantik içeriğin kalıcı iki kopyasını da engeller.

PostgreSQL unique violation, serialization failure ve deadlock durumları sınırlı olarak, en fazla üç denemede yeniden yürütülür. Başarısız transaction geri alınır ve EF tracker temizlenir. İstek doğrulama veya provenance uyuşmazlığı gibi iş hataları bu genel retry ile gizlenmez.

Capture retry'ı, transaction yeniden başladığı için güncel kaynak görünümünü tekrar okuyabilir. Başarıyla commit edilmiş snapshot'ın içeriği ise sonradan değişmez. Bir run'a snapshot atandıktan sonra retry'ın aynı frozen snapshot'ı koruması gerekir; düzeltilmiş kaynak yeni snapshot ve yeni iş kimliği gerektirir.

## 12. Saklama korumalarının sınırı

Yapısal check constraint'ler, `Restrict` foreign key'ler ve benzersiz indeksler yalnız uygulama koduna güvenmemek için kullanılır. Migration ayrıca [`PlayerCardStorageGuards`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/PlayerCardStorageGuards.cs) içindeki trigger'ları kurar:

| Korunan kayıt | PostgreSQL'in zorladığı davranış |
| --- | --- |
| Profil, input satırı, annual/daily sonuç, curve noktası, manifest satırı | `UPDATE` ve `DELETE` reddedilir. |
| Snapshot başlığı | İlk durum `capturing`; tek güncelleme diğer alanlar aynı kalırken `ready` mühürlemesidir. Ready snapshot silinemez. |
| Yeni input satırı | Parent hâlâ capturing olmalı; typed kimlikler JSON ile, maç/oyuncu/takım canonical bağlarla uyuşmalı; tam Q1–Q4 yapısı bulunmalıdır. |
| Yeni hesap sonucu | Sealed snapshot'ın türü, oyuncusu, sezonu, input hash'i ve profil/payload kimliği uyuşmalıdır. Daily cutoff ve exact annual dependency ayrıca doğrulanır. |
| Manifest | İlk durum draft; yalnız status ve yayın zamanı değişerek published olur. Mühürlemede actual oyuncu kümesi, full için versioned oyuncu evreni, kaynak readiness'i ve bütün sonuç/annual bağlantıları kontrol edilir. |
| Yeni manifest satırı | Parent hâlâ draft olmalı; oyuncu ve exact sonuç doğru frozen aileye ait olmalıdır. |
| Head | Published manifestin aynı ailesine işaret etmeli; anahtarı typed alanlarla uyuşmalı; revision 1'den başlamalı ve birer artmalıdır. Current yalnız full daily olabilir ve cutoff gerileyemez. |
| Curve noktası | Exact sonuç sahibi aynı oyuncu/sezona ait olmalı; daily noktanın kaynak tarihi veriliyorsa cutoff'tan önce olmalıdır. |

Input satırı veya manifest satırı eklerken parent satırı kilitlenir. Böylece başka transaction aynı parent'ı mühürlerken gecikmiş child insert'in sonradan araya girmesi engellenir.

Mühürlü girdinin veya yayınlanmış manifestin geçmişini güncellemek yerine yeni sürüm üretilir. Değişebilir işaretçi `card_publication_heads` kaydıdır; eski manifest ve sonuçlar geçmişte kalır. Exact head düzeltmesindeki beklenen publication ID kontrolü repository sözleşmesindedir; DB trigger'ı ayrıca aile, revision ve current cutoff kurallarını uygular.

Bir kaynak kaydının kimliğine foreign key bulunması, kaynağın bütün tarihsel alanlarını dondurmaz. Bu görevi `card_input_rows.input_json` ve provenance JSON'u üstlenir. Kart ekranındaki ad gibi güncel canonical bilgilerle, hesaplama girdisinin historical kimliği ayrı değerlendirilmelidir.

DB korumaları kaynak kataloğunun gerçekten doğru hazırlanmış olduğunu veya bir kişinin kalite kabulünü haklı bulup bulmadığını kanıtlayamaz. Bu adım katalog sürümünü, beklenen kümesini ve verilen kabulü saklar; sonraki kaynak/job koordinatörü bu kararların üreticisidir.

## 13. Gelişim eğrisi için temel

`player_profile_curve_points`, exact annual kart veya exact daily state'e bağlı bir değer, H1/H2 kapsamı, metrik, isteğe bağlı 5/10/20 pencere, değer türü ve destek JSON'u taşır. Değer `numeric` olarak saklanır; bilinmeyen değer `NULL` kalabilir.

Bu adım eğri verisini otomatik üretmez ve chart API'si sunmaz. Tablo, ilişkisel sahiplik ve nullable/decimal saklama temeli sağlar. Gelecekteki üretici noktanın semantic key'ini ve destek bilgilerini aynı hesaplama sürümüyle tutarlı üretmelidir.

## 14. Doğrulama ve kapsam dışı işler

[`PlayerCardPersistenceVerification`](../../tests/NbaBetMotor.Scraping.Verification/PlayerCardPersistenceVerification.cs), yalnız adı `nba_scrape_workflow_test_` ile başlayan izole test veritabanı bağlantısını kabul eder. Bunun içinde ayrıca rastgele isimli fresh child veritabanı açar, fixture'ı oraya yazar ve `finally` içinde child veritabanını siler. Repository testlerinin commit ve eşzamanlılık davranışları böylece canlı NBA verisine dokunmadan sınanır.

Kontroller; boş veritabanına migration ve tekrar migration, EF snapshot uyumu, on bir tablo, canonical foreign key'ler, review-aware nullable capture, tutarlı transaction, concurrent dedup, annual/daily round-trip, frozen replay, kaynak düzeltmesi, run/retry evreni, yayın readiness'i, tam/alt kapsam ayrımı, head compare-and-set, annual provenance ve current head'in gerilememesini kapsar. Genel EF doğrulaması ayrıca mevcut izole NBA şemasının adoption yolunu sınar.

28 Ekim 2026 doğrulama sonucu: çözüm derlemesi **0 uyarı / 0 hata**; 85 saf hesaplama kontrolü, 83 yeni izole PostgreSQL kontrolü ve mevcut backend doğrulama paketi geçti. Genel EF testinde kart migration'ı geri alınıp yeniden uygulandı; canonical fixture'lar korundu. Gerçek API entry point'i de geçici veritabanıyla açılış, health ve mevcut endpoint sözleşmelerini geçti. Test veritabanları kaldırıldı; kaynak veritabanının 32 NBA tablosu ve migration geçmişi testler boyunca değişmedi.

Testlerden sonra `20261028105310_AddPlayerCardStorage` yerel geliştirme veritabanına uygulandı. Öncesi/sonrası karşılaştırmada 32 NBA tablosunun tam satır hash'leri ve 14 view tanımı değişmedi. Migration geçmişine yalnız beklenen kayıt eklendi; 11 `ml` tablosu kuruldu ve hepsi boş bırakıldı. `dotnet ef migrations has-pending-model-changes --no-build --project src/NbaBetMotor.Infrastructure` bekleyen model değişikliği bulunmadığını doğruladı.

Tekrar doğrulama komutları (server dizininde):

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

PostgreSQL doğrulama aracı `psql`/`pg_dump` ve yerel DB bağlantısı ister; geçici veritabanlarında çalışır, uygulama ayarlarındaki parolayı çıktıya yazmaz.

İzole doğrulamalar sonrasında migration'ın yerel geliştirme veritabanına uygulanması, bu adımın kapsamındadır. Uygulama sırasında mevcut 32 NBA tablosunun içerik fingerprint'leri öncesi/sonrası karşılaştırılır; yalnız `ml` saklama yapıları ve migration kaydı eklenir. Gerçek annual/daily kartların toplu üretimi, cron, HTTP/UI ve Model 1/2/3 geliştirmesi bu aşamaya dahil değildir. Kaynak completeness ve quality kararlarını otomatik verecek koordinatör de sonraki adımın konusudur.
