# Tarihsel oyuncu veri seti: kalıcı sezon hazırlama kuyruğu

Tarih: 31 Ekim 2026

Durum: 9. görev tamamlandı. 78 yeni izole PostgreSQL kontrolü ve mevcut backend/API paketi geçti; gerçek iş veya sezon üretimi başlatılmadı.

14. görevde [üretim yönetimi API'leri](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) ve aynı kuyruğa `capture_expected` seçimi eklendi. Önizleme hash'iyle yeni kaynak isteyen iş başlangıçta kaynak/set kimlikleri olmadan kaydedilebilir; worker önce kaynağı dondurup exact dataset bağını kurar. Bu belgedeki önceden sealed SourceId zorunluluğu, 9. görevin frozen enqueue sözleşmesini anlatır ve o port için korunur.

Sonraki 10. görev de tamamlandı: [worker, checkpoint, iptal ve kurtarma](tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md) artık açık queued işleri mevcut lider ile tüketir. 11. görevde [hazır dataset'in atomik yayını](tarihsel-oyuncu-veri-seti-atomik-yayin.md), 12. görevde [toplu model okuması](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) eklendi. Bu belgedeki consumer'ın sonraki görev olduğu ifadeleri 9. görevin teslim sınırını kaydeder; güncel kapsam ve ilerleme [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir.

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 9. görevinin geliştirme mantığını açıklar. Sezon kaynağının dondurulması [kaynak hizmetleri belgesinde](tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md), tek gün/ilerlemeli hesap ve atomik günlük saklama [hesaplama belgesindedir](tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md).

## 1. Kalıcı isteğin anlamı

Örnek talep: 2023–2024 sezonunun belirli frozen kaynağını, seçilmiş 2022–2023 annual yayınıyla, belirli tarih aralığı için hazırlamak. Talep bellekte bir görev veya HTTP bağlantısının ömrüne bağlı işlem olarak tutulmaz; `ml.historical_dataset_jobs` içinde `queued` iş kaydı olur.

İş, önceki adımın `building` dataset zarfına bağlanır. Dataset kaynak, önceki annual yayın, günlük profil, contract/hash, tarih aralığı ve beklenen maç günü/oyuncu-gün kapsamını sabitler. Kuyruk kaydı bu zarfın hangi açık isteğe ait olduğunu, anahtarını ve iş yaşam döngüsü alanlarını taşır.

Bu aşama **işi kalıcı kuyruğa alır**. Tarihsel işleri tüketen worker, üretimi çalıştırma, checkpoint, iptal ve teknik tekrar deneme 10. görevde bağlanacaktır. Mevcut worker bu teslimle kendiliğinden tarihsel üretime başlamaz. API/UI ve gerçek sezon üretimi açılmaz.

## 2. Çağrılabilir sözleşme

[`IHistoricalDatasetQueue`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalDatasetQueueContracts.cs) iki işlem sunar:

| İşlem | Amaç |
| --- | --- |
| `EnqueueAsync(EnqueueHistoricalDatasetRequest)` | Açık isteği atomik olarak kuyruğa kaydetmek veya özdeş anahtarın önceki işini döndürmek |
| `GetJobAsync(jobId)` | Saklanmış işi ve bağlı dataset kapsamını salt okunur incelemek |

`EnqueueHistoricalDatasetRequest` alanları:

| Alan | Kural |
| --- | --- |
| `SeasonEndYear` | Tamamlanmış hedef NBA sezonu; örnekte `2024` |
| `SourceId` | Hedef sezonun önceden dondurulmuş, hazır ortak kaynağı; enqueue güncel canonical kaynakları yeniden yakalamaz |
| `ReferencePublicationId` | Hedefin hemen önceki sezonuna ait, desteklenen profilli tam ve yayımlanmış annual manifest |
| `FromDate`, `ToDate` | Kaynağın sezon sınırları içindeki kapsayıcı aralık; en az bir frozen maç günü içermelidir |
| `IdempotencyKey` | İsteğin tekrarında korunan, boş olmayan ve en fazla 160 karakterlik anahtar |

Günlük hesap profili dataset hazırlanırken mevcut onaylı parametrelerle seçilir. İstek, istemcinin serbest sayısal parametre veya başka oyuncu listesi göndermesine izin vermez. Önceki annual yayın oyuncuları ve hedef sezonun `<D` roster gözlemleri beklenen evreni oluşturur; dışlanmış maçların roster kimlikleri korunur.

`HistoricalDatasetJobInfo`, iş kimliği/anahtarı, status, parent/progress/zaman/hata alanları ve bağlı `HistoricalDatasetInfo` döndürür. Kaynak, annual yayın, profil ve dataset kimlikleri bu sabit zarf üzerinden görülebilir. Beklenen günler ve oyuncu sayıları frozen katalogdan türetilir; güncel canonical takvim veya latest yayın kullanılmaz.

## 3. Atomik kayıt akışı

Kuyruğa alma tek yazılabilir `READ COMMITTED` transaction'ında yürür:

1. İstek biçimi doğrulanır ve mevcut annual/daily hizmetlerle ortak admission kilidi alınır: `pg_advisory_xact_lock(186872682, 2)`.
2. Aynı anahtarla saklanmış iş varsa istek kimliği karşılaştırılır; özdeş tekrar aynı işin bilgisini döndürür.
3. Annual, daily veya historical kuyruğunda aktif başka iş bulunmadığı doğrulanır.
4. Kaynak/sezon/annual/aralık önkoşulları doğrulanır. `PrepareInCurrentTransactionAsync` aynı transaction içinde günlük profili ve dataset zarfını hazırlar veya yeniden kullanır.
5. Dataset'in yeni bir asıl işe uygun `building` durumda olduğu ve bu dataset için başka asıl iş bulunmadığı doğrulanır.
6. Kaynak, dataset, önceki yayın, profil ve aralığa bağlı `queued` iş yazılır. Profil, yeni dataset ve iş birlikte commit edilir.

İş insert'i, sonraki doğrulama veya iptal hata verirse bu çağrının oluşturduğu profil/dataset/iş birlikte geri alınır. Önceden var olan frozen kaynak veya dataset silinmez. Kuyruğa alma yeni raw snapshot, maç kataloğu, hesap günü, oyuncu-gün, pencere, sonuç veya yayın üretmez.

### Neden READ COMMITTED?

Admission kilidini bekleyen işlem, kilidi aldıktan sonra önceki işlemin commit ettiği diğer tür işi görmelidir. `REPEATABLE READ` görünümü kilit beklenmeden önce açılırsa diğer tablodaki yeni iş eski görünümde kalabilir. Ortak kilit altındaki `READ COMMITTED` okumalar bu kabul kararının güncel commit'leri görmesini sağlar.

Dataset hazırlama yalnız sealed kaynak ve değişmez annual/profil bağımlılıklarını okuduğundan bu transaction'a katılabilir. Standalone `PrepareAsync` kendi `REPEATABLE READ` davranışını korur. Caller-owned helper transaction açmaz, commit etmez ve çağıranın tracker'ını temizlemez. Salt okunur iş incelemesi de aynı transaction'a katılan dataset okuma yolunu kullanır.

## 4. Tekrar isteği ve çakışma kuralları

| Durum | Sonuç |
| --- | --- |
| Aynı anahtar + aynı sezon/kaynak/yayın/aralık | Aynı job ID ve sabit bağımlılıklar döner; yeni iş veya dataset oluşturulmaz |
| Aynı anahtar + farklı seçim | Anahtar başka istek için kullanılmış sayılır; çakışma hatası |
| Farklı anahtar + aynı dataset için mevcut asıl iş | İkinci asıl iş oluşturulmaz; çakışma hatası |
| Aynı anahtarın işi terminal durumda | Eski iş aynı terminal durumuyla döner; enqueue sessizce yeniden kuyruğa almaz |
| Durdurulmuş iş için yeni anahtar | Teknik retry yerine yeni asıl iş açılmaz; açık retry protokolü 10. görevdedir |
| Published veya failed dataset için yeni asıl iş | Kabul edilmez; yeni işin hedefi uygun building zarf olmalıdır |
| Kaynak/review/hesap kuralı değişmiş yeni sürüm | Yeni frozen kaynak/dataset kimliğiyle ayrı açık istek gerekir; eski bağımlılıklar değiştirilmez |

Farklı anahtara sessiz alias verilmez. İstemci, yanıtın kaybolması gibi belirsiz bir tekrar durumunda aynı anahtarı korumalıdır. DB'deki anahtar tekilliği ve tarihsel kuyrukta tek aktif iş indeksi servis doğrulamasını destekler. Teknik SQL çakışmalarında (`23505/40001/40P01`) bütün kayıt transaction'ı en fazla üç denemeyle yürütülür; kısmi transaction devam ettirilmez.

## 5. Mevcut üretimlerle ortak kabul güvenliği

Üç türün aktif durumları:

| İş türü | Aktif durumlar |
| --- | --- |
| Annual | `queued`, `capturing`, `running`, `cancel_requested` |
| Daily | `queued`, `running`, `cancel_requested` |
| Historical | `queued`, `capturing`, `running`, `cancel_requested` |

Tarihsel enqueue, annual/daily aktif işi varken reddedilir. Mevcut annual/daily `StartAsync` ve `RetryAsync` yollarının idle kontrolleri de tarihsel aktif işleri hesaba katar. Bütün yollar aynı admission kilidini aldığı için farklı türlerden eşzamanlı istekler birlikte kabul edilmez.

Bu uygulama yeni bir worker liderlik kilidi kurmaz. Mevcut tek worker/lease düzeni korunur; tarihsel tüketici henüz bağlanmadığından sıradaki tarihsel iş üzerinde gerçek üretim başlamaz. Ortak admission güvenliğinin tamamlanması, tarihsel checkpoint/kurtarma protokolünün de tamamlandığı anlamına gelmez.

## 6. Kapsam ve sonraki görev

Mevcut `historical_dataset_jobs`, `historical_player_datasets` ve profil tabloları yeniden kullanılır; yeni migration veya hesap profili sürümü gerekmez. Yeni çağrılabilir hizmetin DI kaydı kendi başına iş oluşturmaz. Uygulama [HistoricalDatasetQueue.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetQueue.cs), transaction paylaşan dataset yolları [HistoricalPlayerDatasetStore.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalPlayerDatasetStore.cs) içindedir.

Bu teslim tarihsel üretim consumer'ı, checkpoint, iptal, retry, set yayını, model okuma API'si, UI veya cron eklemez. Gerçek kaynak, dataset, job ya da oyuncu-gün üretimi geliştirme sırasında başlatılmaz; doğrulamalar izole sentetik veritabanlarında çalışır. Sonraki görev 10, kalıcı işi güvenle çalıştırma/kesinti sonrası devam ve iptal/tekrar deneme sınırlarını bağlamaktır.

## 7. Doğrulama kaydı

31 Ekim 2026'da aşağıdaki doğrulamalar tamamlandı:

| Kontrol | Sonuç |
| --- | --- |
| Solution build | Başarılı; 0 uyarı, 0 hata |
| EF model/migration uyumu | Son migration'dan beri model değişikliği yok; yeni migration gerekmedi |
| `HistoricalDatasetQueueVerification` | 78 izole PostgreSQL kontrolü geçti; ayrıca tek başına ve bütün backend paketi içinde çalıştırıldı |
| Atomik ilk kayıt | Başlangıçta günlük profil/dataset/job yokken profil, bir building dataset ve bir queued iş birlikte oluşturuldu; gün/oyuncu/pencere/sonuç/yayın yazılmadı |
| Sabit kapsam | Üç frozen maç gününün oyuncu sayıları 1/2/2, toplam 5 oyuncu-gün; source/ref/profile/range/hash kimlikleri aynı kaldı |
| Geçersiz seçim | Eksik/unsealed kaynak, eksik/draft annual yayın, geçersiz sezon/tarih/anahtar ve maçsız aralık reddedildi; fingerprint değişmedi |
| Replay ve kalıcılık | Eşzamanlı aynı istek tek job/dataset döndürdü; özdeş tekrar, yeni DI provider ile Get ve terminal replay yeni veri yazmadı |
| Terminal ve çelişki | Başka tarihsel veya annual iş aktifken eski terminal istek aynı kaydı döndürdü. Farklı seçimle aynı anahtar ve durmuş dataset için yeni anahtar reddedildi |
| İki yönlü admission | Historical aktif durumlarında annual/daily Start ve Retry reddedildi. Annual/daily aktifken yeni historical istek reddedildi; bütün retlerde veri aynı kaldı |
| Eşzamanlı tür yarışı | Historical–annual ve historical–daily yarışlarının her birinde yalnız bir istek kabul edildi; üç tablo toplamında tek aktif iş kaldı |
| Hata ve iptal | Kontrollü job insert hatası ve job insert'inde devam eden enqueue iptali, yeni profil ve dataset dahil bütün çağrıyı geri aldı |
| Frozen okuma ve worker sınırı | Canonical maç tarihi sonradan değişince işin frozen takvimi aynı kaldı. Mevcut annual/daily processor'lar tarihsel işi almadı; enqueue/okuma üretim başlatmadı |
| Mevcut uygulama kontrolleri | 97 saf kart, 478 timeline, 77 annual üretim, 103 günlük üretim, 153 persistence, 55 tarihsel saklama, 41 kaynak, 2.140 oyuncu-gün, 64 günlük yönetim, 22 worker ve 49 annual yönetim kontrolüyle birlikte tüm backend/API paketi geçti |
| Gerçek DB'nin korunması | 32 NBA ve 22 ML tablosunun bütün satır fingerprint'leri ve EF migration geçmişi değişmedi; gerçek günlük durum sayısı 0 kaldı. Test veritabanları kaldırıldı; gerçek kaynak/dataset/job/oyuncu-gün üretimi yapılmadı |

Fixture, gerçek store ile snapshot/annual yayın hazırlayıp mevcut DB guard'larından geçen sentetik frozen kaynak kataloğu kurar. Kuyruk testleri raw box-score üretimi veya kaynak katalog hash hesaplamasını yeniden sınamaz; bunlar önceki kaynak hizmetleri testlerinin kapsamındadır. Aktif/terminal durum senaryoları test DB'sinde kontrollü güncellemelerle kurulur; bu, 10. görevin lifecycle API veya consumer'ının teslim edildiği anlamına gelmez.

Çalıştırılan ana komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Odaklı test için doğrulama uygulamasına `--historical-queue-only` seçeneği eklendi. `NBA_SCRAPE_TEST_CONNECTION_STRING` gerektirir; fixture yalnız `nba_scrape_workflow_test_` önekli parent DB kabul eder ve kendi geçici DB'sini oluşturup temizler. Gerçek bağlantıyla çalıştırılmamalıdır.

Uygulama: [HistoricalDatasetQueue.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetQueue.cs). Test: [HistoricalDatasetQueueVerification.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalDatasetQueueVerification.cs). Ortak transaction helper'ları [HistoricalPlayerDatasetStore.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalPlayerDatasetStore.cs) içindedir.

Tam sezon performans/depolama ölçümü bu görevin çıktısı değildir. Sıradaki görev 10, bu kalıcı işi güvenli biçimde çalıştırıp checkpoint/kurtarma/iptal/retry davranışlarını tamamlamaktır.
