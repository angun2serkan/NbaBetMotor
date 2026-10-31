# Tarihsel oyuncu veri seti: üretim yönetimi API'leri

Tarih: 31 Ekim 2026

Durum: 14. görev tamamlandı. 140 izole üretim API/worker kontrolü ve tüm backend/API paketi geçti; derleme 0 uyarı/0 hata, EF model uyumlu. Capture-request migration'ı yerel DB'ye mevcut veriler korunarak uygulandı. Gerçek kaynak/veri seti üretimi yapılmadı.

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 14. görevinin geliştirme mantığını açıklar. [Salt okunur API'ler](tarihsel-oyuncu-veri-seti-salt-okunur-api.md), [kalıcı kuyruk](tarihsel-oyuncu-veri-seti-kalici-kuyruk.md), [worker/kurtarma](tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md) ve [atomik yayın](tarihsel-oyuncu-veri-seti-atomik-yayin.md) korunur. Yeni kaynak hazırlığı da HTTP isteğinden bağımsız kalıcı bir iş olarak yürütülür.

Geliştirme doğrulamaları sentetik girdiler ve geçici veritabanları kullanır. Kullanıcı adına gerçek kaynak, sezon veri seti, oyuncu-gün veya yayın üretimi başlatılmaz. UI, model eğitimi, cron ve gerçek tam sezon pilotu sonraki görevlerdir.

## 1. Açık üretim işlemleri

[`HistoricalProductionController`](../../src/NbaBetMotor.Api/Controllers/HistoricalProductionController.cs), mevcut GET controller'ından ayrı dört POST işlemi sunar. Kök `/api/player-cards` olur.

| POST yolu | Girdi | İşlem / HTTP sonucu |
| --- | --- | --- |
| `historical-jobs` | `SeasonEndYear`, `SourceId`, `ReferencePublicationId`, `FromDate`, `ToDate`, `IdempotencyKey` | Mevcut sealed kaynakla dataset hazırlığını kuyruğa alır; `202` |
| `historical-jobs/refresh-source` | `SeasonEndYear`, `ReferencePublicationId`, `FromDate`, `ToDate`, `ExpectedSourceHash`, `IdempotencyKey` | Önizlemede seçilen kaynak sürümünü dondurup dataset hazırlayacak kalıcı işi kuyruğa alır; `202` |
| `historical-jobs/{jobId}/cancel` | Job kimliği | Kuyrukta hemen iptal eder; çalışırken iptal talebi kaydeder; `200` |
| `historical-jobs/{jobId}/retry` | Yeni `IdempotencyKey` | Durmuş isteğin aynı sabit bağımlılıklarıyla child job oluşturur veya aynı child'ı döndürür; `202` |

Başlatma, kaynak yenileme ve retry, mevcut ortak worker'ın hazır liderinde kabul edilir. Hazır değilse mevcut `DailyCardWorkerUnavailableException` ile `503` döner; üretim satırı yazılmaz. İptal kalıcı iş durumuna uygulanır ve liderin hazır olmasını gerektirmez. Üretim endpoint'leri `no-store` kullanır.

Yanıt [`HistoricalJobReadInfo`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalReadContracts.cs) olur. `202` yanıtındaki `Location`, mevcut salt okunur `GET historical-jobs/{jobId}` yoluna bağlanır. Yanıt alınamayan istemci aynı istek anahtarıyla tekrar gönderebilir; GET sonucu üretimi tetiklemez.

`refresh-source`, yalnız kaynak satırı kaydeden bir işlem değildir: **seçili kaynak sürümüyle hazırlama ve yayın akışını başlatan açık bir üretim isteğidir**. Önceden kaynak bulunması gerekmez. Yeni kaynak sürümüyle hazırlanmış dataset, önceki yayımlanmış sürümü değiştirmez.

## 2. İlk üretim ve durum akışı

İlk tarihsel üretimde önceki annual yayın bulunmasına rağmen hedef sezonun frozen kaynağı henüz olmayabilir. HTTP içinde uzun capture çalıştırmak yerine şu akış uygulanır:

1. Kullanıcı önceki sezonun tam sabit yayınını ve hedef tarih aralığını seçer.
2. `GET historical-jobs/preview` güncel kaynak kapsamını ve `InputHash` değerini verir; yazım yapmaz.
3. Açık `POST refresh-source`, bu hash'i `ExpectedSourceHash` olarak kaydeder. Hedef sezon, referans, profil, tarih aralığı, anahtar ve kaynak seçimi kalıcı olur.
4. Kaynak yoksa ilk yanıt `queued`, `SourceId=null`, `DatasetId=null` olabilir. Bu alanlar için sahte kimlik veya beklenen oyuncu sayısı üretilmez.
5. Aynı ortak worker işi `capturing` yapar; yalnız seçilen hash'e uyan kaynağı dondurur veya o hash'le daha önce dondurulmuş kaynağı tekrar kullanır.
6. İş sahipliği tekrar doğrulanır; exact kaynak ve dataset bağı aynı transaction'da kurulur, iş `running` olur.
7. Mevcut kronolojik hesap ve owned gün/checkpoint akışı `prepared` sonucuna ulaşır.
8. Aynı liderin yayın işlemcisi dataset'i ve işi atomik olarak `published/succeeded` yapar.

Kaynak zaten hazırsa enqueue sırasında exact hash'li kaynak ve dataset bağı kurulabilir. Bu hızlı yol yeni raw capture yapmaz; aynı dataset'in mevcut işi varsa başka anahtarla yeni asıl iş açılmaz. Beklenen içerik değişmemişse kaynak satırı tekrar kullanılabilir; "yenile" her çağrıda gereksiz kopya üretmek anlamına gelmez.

Yeni sözleşme [`HistoricalProductionContracts.cs`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalProductionContracts.cs) içindedir. `IHistoricalDatasetProductionQueue`, kaynak/dataset henüz oluşmamış isteklerin enqueue, iptal ve retry işlemlerini destekler. Önceki frozen `IHistoricalDatasetQueue` sözleşmesi mevcut çağrılar için korunur.

## 3. Kalıcı kaynak seçimi ve idempotency

Job üzerinde iki alan vardır:

| Alan | Anlam |
| --- | --- |
| `SourceSelectionMode=frozen` | Kullanıcı mevcut `SourceId` ile başlattı; önceki kuyruk davranışı |
| `SourceSelectionMode=capture_expected` | Kullanıcı önizlemedeki belirli kaynak hash'iyle dondurma/hazırlama istedi |
| `ExpectedSourceHash` | Capture modunda küçük harfli 64 karakter SHA-256; frozen modda null |

Kaynak seçim biçimi ve beklenen hash sonradan değişmez. Kaynak/dataset bağı kurulduktan sonra onlar da değişmez. İş ilerlerken yeni canonical veri, başka annual yayın veya yeni profil kendiliğinden seçilmez.

Aynı anahtarın tekrarı aynı asıl iş veya aynı retry child'ına bağlanır. Başka kaynak modu/hash, sezon, referans veya tarih seçimiyle aynı anahtar kullanılırsa çakışma olur. Kaynak oluşturulmuş ve canonical içerik sonradan değişmiş olsa da aynı anahtar önceki isteğin kimliğini korur.

Enqueue ve retry mevcut ortak admission kilidini kullanır. Aktif queued/capturing/running/cancel_requested tarihsel iş, annual/daily üretimleriyle aynı kurala tabidir; ikinci aktif iş alınmaz. Yeni bir kuyruk veya ayrı worker ailesi eklenmez.

## 4. Beklenen hash ile kaynak dondurma

[`HistoricalCardSourceService.CaptureExpectedAsync`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalCardSourceService.cs) aynı raw capture altyapısını kullanır:

- Önce exact beklenen hash'in aynı sezonda hazır bir kaynağı olup olmadığına bakar. Varsa frozen kaynak doğrulanıp kullanılır; güncel canonical veriye geçilmez.
- Yoksa mevcut `REPEATABLE READ` capture transaction'ında kaynak/snapshot hazırlanır.
- Hesaplanan input hash'i istenen hash'le karşılaştırılır. Uyuşmazlıkta transaction geri alınır; yanlış yeni snapshot/source commit edilmez.
- İş `failed` ve `historical_source_version_changed` koduyla durur. Kullanıcı yeni önizleme ve açık yeni istekle değişen kaynağı seçebilir; eski istek farklı veriyle çalıştırılmaz.

Önceki `CaptureAsync(year)` iç hizmeti aynı davranışını korur; yönetim worker'ının yeni capture modu beklenen hash'i zorunlu kullanır. Hesap formülleri, profil sürümleri ve raw input hash kodlaması değiştirilmez.

## 5. İki transaction sınırı, iptal ve kurtarma

Raw kaynak dondurma ve işi dataset'e bağlama iki ayrı güvenlik sınırıdır:

| Aşama | Commit anlamı |
| --- | --- |
| Kaynak capture | Snapshot + tam frozen katalog + sealed kaynak atomiktir; henüz oyuncu-gün hesap başarısı değildir |
| Binding | Güncel iş sahipliği, exact kaynak/dataset/profile/ref/range ve `running` geçişi birlikte kaydedilir |

Yavaş capture boyunca ortak admission veya job satır kilidi tutulmaz; iptal talebi kaydedilebilir. Worker monitor'ı capturing ve running durumlarını izler; kullanıcı iptali, kapanış veya lease kaybında execution token iptal edilir.

Binding sırasında kilit sırası admission → job → dataset olur. İş hâlâ capturing değilse, token/sahiplik kaybedilmişse veya kaynak/profil/kapsam eşleşmiyorsa bağ kurulmaz. `nbm.historical_capture_job_id` transaction-local ayarı doğru iş sahibini SQL korumasına bildirir. Gecikmiş parent callback'i başka child üzerinde hesap izni alamaz.

Capture commit'i ile binding arasında kesinti veya iptal olursa geçerli bir frozen raw kaynak kalabilir. Bu audit verisi silinmez ve yarım source değildir. Oyuncu-gün hesabı sahip binding olmadan başlamaz. Retry, `ExpectedSourceHash` üzerinden aynı sealed kaynağı bulur; arada canonical veri değişmiş olsa da bugünkü farklı kaynağı yakalamaz.

Henüz dataset'i olmayan capturing/cancel_requested iş recovery sırasında interrupted/cancelled olarak kapanabilir; checkpoint null kalır. Dataset bağlandıktan sonra mevcut hazır günler/checkpoint korunur. Technical retry source/ref/profile/range bağımlılıklarını değiştirmez. Tamamlanan prepared/succeeded iş yeniden hesaplatılmaz; cancelled/interrupted/failed/partial işin son denemesi üzerinden child oluşturulur.

İptal yanıtı çalışmakta olan işte `cancel_requested` olabilir. Sonucu GET ile izlenir. Son gün zaten commit edilmişse mevcut tamlık normalizasyonu prepared sonucunu korur; yayın başarısı geriye çevrilmez. Terminal durumda tekrar iptal isteği çakışma olarak açıklanabilir; yeni iş veya veri üretmez.

## 6. Şema, HTTP ve kapsam

[`20261031195536_AddHistoricalDatasetCaptureRequests`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/20261031195536_AddHistoricalDatasetCaptureRequests.cs), mevcut `ml.historical_dataset_jobs` tablosuna kaynak modu ve beklenen hash alanlarını ekler. Eski işler frozen modunda korunur. İki CHECK ile seçim/hash ve capture binding şekli; [ek SQL guard](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalDatasetCaptureGuards.cs) ile exact source bağı, retry soy bağı ve binding sahipliği korunur. Capture modundaki işlerin kimliği audit kanıtıdır; bu kayıtlar varken alanları kaldıran downgrade `23514` ile reddedilir. Yeni bir kaynak iş tablosu eklenmez; önceki migration dosyaları değiştirilmez.

Job GET yanıtı seçim modu ve beklenen hash'i işletim metadata'sı olarak sunar. Bunlar oyuncu özellikleri değildir. Başlangıçta nullable kaynak/set ve ilerleme alanları UI tarafından bekleme durumu olarak yorumlanmalıdır.

| Sonuç | Anlam |
| --- | --- |
| `202` | Başlatma/yenileme/retry kalıcı kabul edildi veya aynı anahtarın işi bulundu |
| `200` | İptal talebi/sonucu okundu |
| `400` | Hatalı sezon, tarih, anahtar, hash veya seçim |
| `404` | İstenen sabit kaynak/iş gibi kayıt bulunamadı |
| `409` | Aktif üretim, anahtar/seçim uyuşmazlığı veya uygun olmayan iptal/retry durumu |
| `503` | Worker hazır değil veya mevcut DB erişim hatası |

Capture sırasında görülen kaynak değişimi gibi çalışma hataları kabul edilmiş job'un `Status/ErrorCode/Message` alanlarında görünür. İlk POST'un `202` dönmesi, kaynak veya dataset'in yayımlandığı anlamına gelmez.

Bu teslim GET davranışını, önceki yayınları veya model matematiğini değiştirmez. Üretim yalnız açık POST ile başlar. UI 15–17. görevlerde hazırlanacak; kullanıcı adına gerçek tam sezon üretimi veya cron başlatılmayacaktır.

## 7. Doğrulama kaydı

31 Ekim 2026'da [`HistoricalProductionApiVerification`](../../tests/NbaBetMotor.Scraping.Verification/HistoricalProductionApiVerification.cs) grubundaki **140 izole kontrol** geçti. İki gerçek HTTP host, PostgreSQL liderlik kilidi ve kontrollü bekletilebilen gerçek hesap işlemcisi kullanıldı. Snapshot, kaynak, kuyruk, hesap ve yayın verileri geçici DB içinde sentetik olarak kuruldu; DB test sonunda kaldırıldı.

| Alan | Doğrulanan sonuç |
| --- | --- |
| Kabul ve worker | Worker hazır olmadan ve standby host'ta başlatma `503` oldu; GET çalıştı. Liderde POST işi capture başlamadan kalıcı kaydetti; kaynak/set kimlikleri başlangıçta null kaldı |
| HTTP akışı | Kaynak yenileme, frozen başlatma, queued iptal ve child retry gerçek HTTP üzerinden çalıştı; `202 Location` GET iş yoluna bağlandı. Gerçek worker sonunda dataset'i yayımladı |
| Aynı istek | Eşzamanlı/sonraki aynı anahtar aynı işe döndü. Farklı mode/hash/seçimle anahtar kullanımı ve aktif iş çakışmaları reddedildi; canonical değişikliği eski isteğin kimliğini değiştirmedi |
| Durmuş seçim | Henüz kaynak/set oluşmadan iptal edilen capture seçimi farklı anahtarla ikinci asıl işe dönüştürülemedi; aynı seçim açık retry gerektirdi |
| Frozen retry | Child aynı source/dataset/profile/reference/aralığı kullandı; parent'ın kendi durumu ve audit'i korundu. Değişmiş güncel kaynak tekrar seçilmedi |
| Kaynak hash değişimi | Önizlemeden sonraki kaynak değişimi `historical_source_version_changed` ile durdu; yanlış yeni raw snapshot/source commit edilmedi |
| Capture–binding kesintisi | Gerçek capture ile sealed kaynak oluşturuldu, iş henüz bağsız bırakılarak recovery/retry sınandı. Aradaki canonical değişikliğine rağmen aynı beklenen sealed kaynak tekrar kullanıldı |
| Capture iptali | Manifest hazırlığı bariyerinde capture beklerken iptal talebi kaydedildi; monitor token'ı iptal etti ve iş cancelled oldu. Bu test raw commit sonrasında iptal edildiği iddiası değildir; commit sonrası kesinti ayrı senaryoda sınandı |
| SQL sahipliği | Captured ama bağsız işte owner olmadan, yanlış owner ile veya yanlış beklenen kaynak hash'iyle binding reddedildi. Parent'ın mode/hash seçiminden farklı child oluşturulamadı; reddedilen SQL satırları değiştirmedi |
| Legacy koruma | Kaynak/set kimlikleri eksik legacy frozen queued iş iptal edilebildi; bu terminal kayıttan çalıştırılamayan yeni queued child üretimi `409` ile reddedildi |
| Migration | Boş DB'de önceki yayın migration'ına geri alıp yeniden kurma geçti. Capture intent audit'i varken downgrade `23514` ile reddedildi |

Önceki salt okunur HTTP testindeki "üretim POST'u yok" kontrolü, 14. görevin yeni ayrı controller'ı nedeniyle güncellendi: worker'ı başlatılmamış okuma host'unda geçerli POST `503/no-store` döndürür ve veri üretmez. Mevcut GET kapsamı korunur.

Derleme **0 uyarı / 0 hata** ile tamamlandı; EF modelinde bekleyen değişiklik yok. Komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Tam backend/API paketi son kodla geçti. Yeni 140 kontrolün yanında mevcut 243 salt okunur HTTP, 2.213 toplu model okuma, 60 yayın, 16 tarihsel host, 48 runtime, 78 kuyruk, 2.140 oyuncu-gün, 41 kaynak, 55 tarihsel storage, 153 persistence, 478 timeline, 97 saf kart, 77 annual üretim, 103 daily üretim, 64 günlük yönetim, 22 günlük worker ve 49 annual yönetim kontrolü başarılıdır. Mevcut parser/source/workflow, veri inceleme ve diğer sorgu/API kontrolleri de geçti. Gerçek API entry-point'i izole DB'de açıldı; health, Swagger GET yolları ve dört yeni POST doğrulandı. Geçici test DB'leri kaldırıldı.

Test sarmalayıcısının gerçek 32 NBA + 22 ML tablosunda önce/sonra tam satır fingerprint'leri ve migration geçmişi aynı kaldı. Günlük durum sayısı 0 olarak korundu.

### 7.1 Yerel migration ve veri koruma

`20261031195536_AddHistoricalDatasetCaptureRequests`, gerçek API/worker host'u açılmadan EF CLI ile yerel geliştirme DB'sine uygulandı. Kaynak iş tablosu boşken kurulum yapıldığı doğrulandı; kurulum üretim isteği açmadı. Önce/sonra kanıtı:

| Alan | Sonuç |
| --- | --- |
| Envanter ve mevcut satırlar | 32 NBA + 22 ML tablo aynı; mevcut bütün satır fingerprint'leri aynı |
| View'lar | 14 NBA view tanımı aynı |
| Migration geçmişi | Eski kayıtlar aynı; yalnız bir capture-request migration kaydı eklendi |
| Yeni şema | İki capture seçim kolonu, iki CHECK ve bir capture owner trigger/function kuruldu |
| Annual/günlük kayıtlar | 2.892 annual kart satırı ve 4 yayın korundu; günlük durum 0 |
| Gerçek tarihsel üretim | Job, source, dataset, oyuncu-gün ve published tarihsel dataset 0 |

UI dosyaları değiştirilmedi. Gerçek sezon üretimi, model eğitimi ve tam sezon performans pilotu bu doğrulamanın parçası değildir. 14. görev checklist'te tamamlandı; sıradaki tek görev **15 — UI seçim ve önizleme ekranı** olur.
