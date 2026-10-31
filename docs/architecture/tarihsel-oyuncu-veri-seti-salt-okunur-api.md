# Tarihsel oyuncu veri seti: salt okunur API'ler

Tarih: 31 Ekim 2026

Durum: 13. görev tamamlandı. 243 izole HTTP kontrolü ve tüm backend/API paketi geçti. Derleme 0 uyarı/0 hata, EF model uyumlu. Yeni migration veya gerçek üretim yok; mevcut 32 NBA + 22 ML tablosunun satırları ve migration geçmişi korundu.

14. görevde ayrı controller ile [üretim yönetimi API'leri](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) eklendi. Buradaki üretim işlemlerinin sonraki görev olduğu ifadeleri 13. görevin teslim sınırını kaydeder; GET yolları aynı salt okunur davranışı korur. Güncel ilerleme [checklist'tedir](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md).

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 13. görevinin geliştirme mantığını açıklar. Önceki [atomik yayın](tarihsel-oyuncu-veri-seti-atomik-yayin.md) ve [toplu model okuma](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) sözleşmeleri korunur. Bu teslim, hazır altyapının HTTP üzerinden incelenebilmesini sağlar; üretim isteği oluşturmaz.

## 1. Kapsam ve okuma yolları

Bütün yolların kökü `/api/player-cards` olur. Yeni tarihsel controller yalnız GET işlemleri içerir. Üretimi başlatma, kaynak dondurma, iptal ve frozen retry işlemleri 14. göreve; UI ekranları 15–17. görevlere aittir.

| GET yolu | Amaç |
| --- | --- |
| `historical-options` | Sezonlar, geçmiş sezon bilgisi, uygun önceki annual yayın/kaynak/set sayıları; seçili sezonun sayfalı referans yayınları |
| `historical-jobs/preview` | Seçili sezon, önceki yayın ve tarih kapsamı için güncel kaynak hazırlığını salt okunur önizleme |
| `historical-datasets` | Sezon/durum filtresiyle sayfalı dataset listesi |
| `historical-datasets/{datasetId}` | Belirli sürümün kaynak/ref/profil/hash bağları, yayın bilgisi ve ilerlemesi |
| `historical-jobs` | Sezon/dataset/durum filtresiyle sayfalı iş listesi |
| `historical-jobs/{jobId}` | Belirli işin audit'i, checkpoint'i, hatası ve sabit dataset bağı |
| `historical-datasets/{datasetId}/days` | Frozen maç takvimindeki günlerin sayfalı durumu |
| `historical-datasets/{datasetId}/days/{date}` | Frozen takvimdeki tek günün durum ve kapsamı |
| `historical-datasets/{datasetId}/days/{date}/players` | O günün sayfalı oyuncu-gün metadata'sı |
| `historical-datasets/{datasetId}/days/{date}/players/{playerId}` | Yayımlanmış setin belirli oyuncu-gün sayısal ayrıntısı |
| `historical-datasets/{datasetId}/model-batch` | Önceki toplu model okuyucusuna bağlı sınırlı sayısal parti |

Dataset ve iş kimlikleri pozitif olmalıdır. Tarihler ISO `yyyy-MM-dd` biçimindedir. HTTP model binding ve servis doğrulaması, yanlış biçim veya geçersiz seçimleri reddeder. Sayfalama sınırları aşıldığında seçim sessizce başka bir aralığa daraltılmaz.

## 2. Sözleşme ve sorumluluklar

Application sözleşmeleri [`HistoricalReadContracts.cs`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalReadContracts.cs) içindedir. `IHistoricalReadQueryService` seçenekler, dataset/iş metadata'sı ve gün/oyuncu listelerini sunar. Sayısal özellikler 12. görevdeki `IHistoricalModelReader` üzerinden okunur; yeni bir metrik veya pencere hesabı eklenmez.

HTTP uygulaması [`HistoricalPlayerCardsController`](../../src/NbaBetMotor.Api/Controllers/HistoricalPlayerCardsController.cs), metadata sorguları [`HistoricalReadQueryService`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalReadQueryService.cs) ve [projeksiyonları](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalReadQueryService.Projections.cs) içindedir. Sayısal parti yanıtının HTTP sözleşmesi [`HistoricalModelBatchResponse`](../../src/NbaBetMotor.Api/Contracts/HistoricalModelBatchResponse.cs) olur.

Metadata endpoint'leri building, failed ve published dataset'leri; queued, running, prepared veya terminal işleri işletim amacıyla gösterebilir. Bu görünürlük, hazır olmayan bir seti model girdisi olarak kabul etmek anlamına gelmez. `HistoricalDatasetReadInfo` içindeki nullable `ManifestHash`, `PublishedAt` ve `PublicationJobId` yayının durumunu açıkça taşır. Eski, iş sahibi olmayan sentetik published başlıklar metadata olarak incelenebilir; sayısal model kapısını geçemez.

Dataset ayrıntısı şu sabit kimlikleri korur:

- Dataset kimliği, dataset hash'i, saklama sözleşmesi, sezon ve tarih aralığı.
- Frozen source/snapshot kimliği ve source hash'i.
- Önceki sezonun exact annual yayın kimliği ve manifest hash'i.
- Profil kimliği/hash'i, profil/hesaplayıcı/sayısal sözleşme sürümleri.
- Varsa yayın manifest'i, zamanı ve tam başarılı yayın sahibi iş.

Beklenen gün/oyuncu-gün sayıları ile hazır ilerleme sayıları ayrı alanlardır. Sezon geneli beklenen kapsam ve teknik audit alanları modelin sayısal özelliklerine dönüştürülmez. Model özellikleri, `D` gününden önceki gözlemlerle zaten hazırlanmış oyuncu pencerelerinden gelir.

İş özeti, **işin kendi durumunu/audit'ini** ve **paylaşılan dataset'in bugünkü ilerlemesini** ayrı taşır. Bir interrupted parent'ın frozen dataset'i daha sonra child retry tarafından tamamlanıp yayımlanabilir. Parent bu durumda interrupted kalır; dataset'in published veya hazır sayımlarının tamamlanmış görünmesi parent'ın succeeded olduğu anlamına gelmez. Gerçek yayın sahibi dataset'in `PublicationJobId` alanında gösterilir.

## 3. Seçenekler ve güncel kaynak önizlemesi

`historical-options`, sezon kataloğunu ve seçenek sayımlarını toplu sorgularla okur. Her sezon için ayrı kaynak/ref/set sorgusu çalıştırılmaz. `CurrentSeasonEndYear` ve `IsPastSeason`, geçmiş sezon seçiminin açıklanmasını sağlar.

Mevcut sezon katalogda `IsPastSeason=false` olarak görünebilir; geçmiş sezon hazırlığı için önizleme hizmetinin tamamlanmış sezon kuralı geçerlidir. Gelecek sezonlar seçenek kataloğuna eklenmez.

Sezon seçilmemişse `SelectedSeasonEndYear=null`, `References=null` olur. Belirli bir sezon seçildiğinde yalnız hemen önceki sezonun uygun, tam ve yayımlanmış annual sürümleri sayfalı sunulur. Seçenek listesi kullanıcı adına bir latest yayın seçip dataset bağına dönüştürmez; açık `PublicationId` gerekir.

Önizleme, mevcut `IHistoricalCardSourceService.PreviewAsync` hizmetini kullanır. Bu hizmet kendi `REPEATABLE READ READ ONLY` transaction'ında kaynak manifest'ini ve kaynak kapsamını doğrular. Yeni snapshot, profil, source, dataset veya job kaydetmez. Hazır kaynak bulunursa mevcut source/snapshot kimliklerini bildirebilir; bulunmuyorsa GET sırasında capture yapmaz.

Önizleme ile frozen set incelemesinin anlamı ayrıdır:

| Yol | Hangi bilgiyi gösterir? |
| --- | --- |
| Önizleme | Bugün saklanan canonical kaynaklarla seçimin yeniden hazırlanabilirliğini |
| Dataset/gün/oyuncu okuması | Seçilmiş dataset'in önceden sabitlediği frozen sürümü |

Sonradan kaynak veya review değişirse yeni önizlemenin kapsamı değişebilir. Eski dataset, bugün değişen takvim veya kadro üzerinden yeniden kurulmaz. Önizlemenin `CanCapture` alanı kaynak hazırlığını belirtir; API üretim eylemi sunduğu veya oyuncu-gün sonuçlarının hazır olduğu anlamına gelmez.

## 4. Pending günlerin frozen takvimden gösterilmesi

Kalıcı kuyruk, dataset ve job zarfını oluşturur. Bütün pending günler `historical_dataset_days` tablosuna önceden yazılmaz; day satırı gerçek gün yazımında oluşur. Bu nedenle gün listesi yalnız bu tabloya bakamaz.

Okuma, dataset'in `SourceId` ve tarih aralığıyla frozen `historical_card_source_games` tarihlerini gruplar; saklanmış day satırlarıyla eşleştirir:

- Takvimde bulunup henüz day satırı olmayan gün `pending` görünür.
- Maç olmayan takvim günü eklenmez.
- Dışlanan maçın günü ve maç kimliği katalogda korunur.
- `GameCount` ve `ExcludedGameCount` frozen katalogdan gelir.
- `ExpectedPlayerCount`, henüz materialize edilmemiş pending günde `null` olabilir; bu sıfır oyuncu iddiası değildir.
- Hazır veya yazılmış günün oyuncu sayısı, durumu, ready zamanı ve hata alanları saklanmış kayıttan okunur.

Oyuncu listesi boş bir pending günü gerçek sıfır performansla doldurmaz. Gelecekte gözlenen oyuncunun sonraki kaydı erkene taşınmaz. Olmayan frozen maç günü için tek gün/oyuncu okuması kayıt bulunamadığını bildirir.

Oyuncu metadata'sındaki `PlayerName`, güncel canonical sunum etiketidir; geçmiş hesap girdisi değildir. Historical kimlik, `PlayerId`/`PlayerDayId`, dataset kimliği ve frozen hash'lerle kurulur. Bugünkü takım veya roster ilişkisi özelliklere eklenmez.

## 5. Sayısal ayrıntı ve model partisi

Tek oyuncu-gün ayrıntısı, seçilen dataset/gün/oyuncu için mevcut `IHistoricalModelReader` sonucunu sunar. Sezon/5/10/20 pencereleri, H1/H2, toplam/maç başı ve ağırlıklı sayılar, oranlar, annual dengelemesi, örneklem desteği, kalite ve eksik geçmiş durumları aynen korunur. Annual kart her yanıtta tekrar hesaplanmaz veya kopyalanmaz; kişisel `AnnualCardId` bağı korunur.

Sayısal yanıttaki dataset başlığı, `PlayerDayId`, hash'ler, `PublishedAt` ve `CalculatedAt` eşleme/audit alanlarıdır; geçmişte oyuncu hakkında bilinen performans özellikleri değildir. Model tüketicisi pencerelerdeki uygun sayısal özellikleri açıkça seçecek, bütün HTTP yanıtını otomatik özellik vektörüne çevirmeyecektir.

`model-batch`, aynı okuyucunun `fromDate`, `toDate`, isteğe bağlı `playerIds`, `batchSize`, `cursor` ve `expectedManifestHash` parametreleriyle sınırlı parti almasını sağlar. Varsayılan parti 100, üst sınır 250 oyuncu-gündür; açık oyuncu filtresi en fazla 500 pozitif girdi taşır. Oyuncu parametresinin hiç verilmemesi bütün oyuncuları ifade eder; verilmiş boş/geçersiz filtre kabul edilmez. Çoklu oyuncular `playerIds=1&playerIds=2` biçiminde gönderilebilir.

12. görevin çekirdek okuyucusunda ilk dolu parti dört, devam partisi beş veri sorgusu kullanır; oyuncu sayısıyla sorgu adedi artmaz. HTTP controller'ının önce yaptığı dataset/yayın kabulü metadata sorgusu bu sayılardan ayrıdır. Bu sayıların bütün HTTP isteğinin toplam SQL adedi olduğu ileri sürülmez.

HTTP cursor'ı [`HistoricalModelCursorCodec`](../../src/NbaBetMotor.Api/Services/HistoricalModelCursorCodec.cs) ile Base64url biçiminde taşınır. Üst uzunluk 1.024 karakterdir; yalnız URL güvenli karakterler kabul edilir ve JSON derinliği sekizle sınırlanır. Yanıttaki `NextCursor` nullable string'dir; bitişte `null` olur. İçeriği 12. görevin okuma sürümü, dataset/manifest, normalize seçim hash'i ve tam `(AsOfDateExclusive, PlayerId)` konumudur. Başka tarih aralığı, oyuncu filtresi veya dataset ile kullanılamaz. Yanlış biçimli veya kapsamı uyuşmayan cursor kabul edilmez. Geçerli cursor gerçek bir oyuncu-gün anchor'ına bağlıdır; yalnız gün üzerinden devam edilerek aynı günün kalan oyuncuları atlanmaz.

Sayısal yollar yalnız yayımlanmış set ve exact `succeeded` iş sahibiyle çalışır. Building veya sahibi olmayan legacy set için `409 historical_dataset_not_published` döner. İsteğe bağlı `expectedManifestHash` seçili yayınla uyuşmazsa `409 historical_manifest_mismatch` olur. Böylece bir model denemesi beklediği sürümün yerini sessizce başka bir sürümün almasını kabul etmez.

Buradaki H1/H2, **geçmiş maçların yarı özetleridir**. Analiz edilen maçın devre arası H1 girdileri ve H2 hedefleri bu API'lerde geçmiş özelliklere karıştırılmaz. Model eğitimi veya başarı ölçümü başlatılmaz.

## 6. HTTP ve sorgu davranışı

Metadata sayfaları `Page`, `PageSize`, `Total`, `Items` alanlarını taşır. Varsayılan `page=1`, `pageSize=25` olur; sayfa 1–1.000.000, sayfa boyutu 1–100 aralığında doğrulanır. Dataset ve iş listelerinde sezon/durum; işlerde ayrıca dataset; gün oyuncularında ayrıca oyuncu filtresi kullanılabilir. SQL'de count/filter/order/page uygulanır; bütün oyuncu sayıları veya bütün numeric pencere sonuçları liste belleğine alınmaz.

Dataset durum filtresi `building/published/failed`; iş durum filtresi `queued/capturing/running/cancel_requested/prepared/succeeded/partial/failed/cancelled/interrupted` değerlerini kabul eder. Bilinmeyen durum adı `400` olur.

Liste sırası kararlıdır: dataset/iş kimliği, frozen gün tarihi ve canonical oyuncu kimliği esas alınır. Sayısal model partileri offset yerine yayın/filtreye bağlı cursor kullanır. Sezon seçenekleri ve ilerleme sayıları için N+1 sorgu zinciri kurulmaz.

GET yolları `NoStore` cache davranışı kullanır; istemci veya ara cache güncel üretim ilerlemesini eski yanıtla değiştirmez. [`ApiExceptionMiddleware`](../../src/NbaBetMotor.Api/Services/ApiExceptionMiddleware.cs), controller'ın NoStore politikasını model-binding ve ProblemDetails hata yanıtlarında da korur. Bu cache tercihi immutable set içeriğinin değiştiği anlamına gelmez. Metadata ve sayısal okuma, kendi tutarlı salt okunur transaction sınırlarında gerçekleşir; EF okumaları NoTracking yapar.

| HTTP sonucu | Anlam |
| --- | --- |
| `200` | Geçerli okuma; filtreye eşleşmeyen liste boş olabilir |
| `400` | Hatalı kimlik, sezon/tarih, sayfa/parti sınırı, filtre veya cursor |
| `404` | İstenen dataset, iş, frozen maç günü veya oyuncu-gün bulunamadı |
| `409` | Sayısal okumaya hazır olmayan yayın veya beklenen manifest uyuşmazlığı |
| `503` | Mevcut genel middleware'in DB erişim/timeout hatası |

GET için worker liderliği veya `worker.IsReady` aranmaz. Worker yokken de mevcut kayıtlar incelenebilir. Sorgular recovery, prepare, capture, `EnsureProfile`, enqueue, cancel, retry veya publish çağırmaz. `HistoricalDatasetQueue.GetJobAsync` gibi tam takvim doğrulaması yapan yollar liste içindeki her satır için tekrar çalıştırılmaz; metadata için dar projeksiyonlar kullanılır.

Yeni tablo, indeks veya migration gerekmez. Üretim endpoint'leri ve UI akışları bu teslimde eklenmez; gerçek sezon dataset'i veya günlük oyuncu durumu oluşturulmaz.

## 7. Doğrulama kaydı

31 Ekim 2026'da [`HistoricalReadApiVerification`](../../tests/NbaBetMotor.Scraping.Verification/HistoricalReadApiVerification.cs) grubundaki **243 izole kontrol** geçti. Gerçek HTTP host'u, middleware/controller/DI ve PostgreSQL kullanıldı. Fixture kaynak, kuyruk, hesap ve yayın servisleriyle sentetik olarak kuruldu; HTTP host'una worker veya üretim hosted service'i eklenmedi. Test DB'si sonunda kaldırıldı.

| Alan | Doğrulanan sonuç |
| --- | --- |
| 11 GET rotası | Sezon/referans seçenekleri, önizleme, set/iş listeleri ve ayrıntıları, gün/oyuncu metadata'sı, sayısal ayrıntı ve model partisi gerçek HTTP üzerinden çalıştı |
| GET veri korunumu | Kaynak henüz dondurulmamışken seçenek/önizleme/liste çağrıları snapshot, source, profil, dataset veya job oluşturmadı. Pending/prepared/published okumalar ve reddedilen istekler öncesi/sonrası tam satır fingerprint'leri aynı kaldı |
| Pending takvim | Kuyruktaki setin day satırları bulunmadan beş frozen maç günü listelendi. Dışlanan maç günü korundu, beklenen oyuncu sayısı null ve materialize oyuncu sayısı 0 kaldı; maç olmayan gün eklenmedi |
| Yayın kapısı | Prepared set metadata'sı okunabildi; sayısal okuma `409 historical_dataset_not_published` döndürdü. Başarılı sahibi olmayan legacy published set de reddedildi. Gerçek yayın sonrası doğru sahibi/manifest/zaman ve hazır sayılar korundu |
| Sayfalama/filtre | Referans, dataset, iş, gün ve oyuncu sayfaları doğru total/sıra/kapsamı verdi; sezon/durum/set/oyuncu filtreleri ve boş sayfa çalıştı. Geçersiz boyut, durum, tarih ve kimlik reddedildi |
| Sayısal HTTP eşitliği | Oyuncu ayrıntısı ve bütün partiler doğrudan model okuyucuyla eşleşti; decimal, null/gerçek sıfır, H1/H2, eksik annual ve dışlanmış geçmiş durumları korundu |
| Cursor ve manifest | HTTP cursor'ı aynı günü bölen partilerde 15 oyuncu-günü atlamadan/çoğaltmadan taşıdı; tekrar çağrı aynı yanıtı verdi. Yanlış biçim/sürüm/kapsam/dataset/oyuncu seçimi reddedildi; beklenen manifest uyuşmazlığı açıklamalı `409` oldu |
| MVC oyuncu filtresi | Parametresiz model partisi bütün oyuncuları okudu; açık ve tekrarlı oyuncu ID'leri doğru alt kümeyi verdi. Boş/geçersiz filtre ve değersiz `playerIds.index` seçimi bütün oyunculara dönüştürülmeden `400` aldı |
| HTTP/cache | Başarılı GET'ler, hata yanıtları ve zorunlu parametre/model-binding hataları `no-store` taşıdı; `400/404/409` ve problem `code` alanları doğrulandı. Tarihsel üretim POST'u sunulmadı |
| Frozen tekrar okuma | Canonical tarih/review değişince eski setin günleri ve sayısal yanıtı değişmedi. Oyuncu adının değişmesi yalnız metadata sunum etiketinde göründü; model sonucu ve sabit kimlikler değişmedi |
| SQL ve EF | Gerçek SQL probe'unda `READ ONLY`, `REPEATABLE READ`, SQL LIMIT ve sabit sorgu sayısı doğrulandı. Liste yolları raw/result JSON okumadı; EF NoTracking ve transaction kapanışı korundu |

Metadata veri sorgusu sayıları (transaction/SET komutları hariç):

| İşlem | SELECT sayısı |
| --- | --- |
| Sezon seçilmemiş seçenekler | 4 |
| Seçili sezon + sayfalı referanslar | 6 |
| Dataset veya iş listesi | 2 |
| Gün listesi | 3 |
| Günün oyuncu listesi | 4 |

Bu adetler sayfa büyüklüğünden bağımsız kaldı; ilerleme sayıları SQL scalar aggregate'leriyle aynı sorguda üretildi. Bunlar ölçülmüş tam sezon süre/bellek/byte sonuçları değildir; 18–19. görevlerin pilotları açık kalır.

Derleme **0 uyarı / 0 hata** ile tamamlandı; EF modelinde bekleyen değişiklik yok. Kullanılan komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Tam backend/API paketi son kodla geçti. Yeni 243 HTTP kontrolüyle birlikte mevcut 2.213 toplu okuma, 60 yayın, 16 tarihsel host, 48 runtime, 78 kuyruk, 2.140 oyuncu-gün, 41 kaynak, 55 tarihsel storage, 153 persistence, 478 timeline, 97 saf kart, 77 annual üretim, 103 daily üretim, 64 günlük yönetim, 22 günlük worker ve 49 annual yönetim kontrolü başarılıdır. Mevcut parser/source/workflow, veri inceleme ve diğer sorgu/API kontrolleri de geçti. Gerçek API entry-point'i izole DB üzerinde başlatıldı; health ve yeni tarihsel yollar dahil Swagger rotaları doğrulandı. Geçici test DB'leri kaldırıldı.

Doğrulama sarmalayıcısı gerçek **32 NBA + 22 ML tablosunun bütün satır fingerprint'lerini ve EF migration geçmişini önce/sonra karşılaştırdı; hepsi aynı kaldı**. Gerçek günlük durum sayısı 0 olarak korundu. Yeni migration hazırlanmadı/uygulanmadı; gerçek tarihsel kaynak, dataset, job, oyuncu-gün veya yayın üretimi başlatılmadı. UI dosyaları değiştirilmedi.

13. görev checklist'te tamamlandı; sonraki [üretim yönetimi API'leri](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) de hazırdır. Güncel sıradaki görev [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir. UI, model eğitimi ve gerçek tam sezon pilotu bu teslimin kapsamında değildir.
