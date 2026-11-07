# Tarihsel çalışmaların kalıcı ve partili temizlenmesi

4 Kasım 2026. Tarihsel üretim ekranında durmuş, yayımlanmamış çalışmaların hesap kayıtları kalıcı bir temizleme işiyle silinir. Kullanıcı kapsamı ve gerçek satır sayılarını görüp yazılı onay verir. API işi kabul ettikten sonra tarayıcı kapansa veya backend yeniden başlasa da kaydedilen ilerleme korunur.

## Kullanım ve kapsam

Durmuş bir çalışma seçilip **Verileri kalıcı sil** açılır. Önizleme, aynı yarım veri setini paylaşan bütün denemeleri ve çalışma, veri seti, maç günü, oyuncu-gün, pencere ve devre sayılarını birlikte gösterir. Ortak veri setinin tek bir denemesi silinip hesap kayıtları geride bırakılmaz. Veri setine bağlanmamış tekil başarısız kaynak isteğinin, kapsam dışına uzanan parent/child ilişkisi yoksa yalnız çalışma kaydı temizlenebilir.

Onay metni veri seti için `VERİ SETİ #… SİL`, tekil çalışma için `ÇALIŞMA #… SİL` biçimindedir. Yayımlanmış/manifest taşıyan veri setleri, başarılı veya hazırlanmış çalışmalar ve hedef kapsamdaki aktif üretim temizlenemez. Başka bir veri setinin üretimi temizlemeyle birlikte ilerleyebilir.

Ham kaynaklar, snapshot ve gözlemler, yıllık referans yayınları, profiller, kanonik NBA verileri ve diğer veri setleri korunur. Temizlenen sonuçların payload'ları denetim kayıtlarına kopyalanmaz.

**İlk silme partisi commit edildikten sonra toplu geri alma yoktur.** Bu aşamadan sonra duraklatma ve aynı işe devam etme kullanılır. Hiç silme commit edilmemiş iş iptal edilebilir; iptal ve ilk silmenin yarışı sunucuda çözülür. Kısmen silinmiş kapsam, hata veya duraklama sırasında da üretime/yayına kapalı kalır.

## API sözleşmesi

Bütün yanıtlar `no-store` kullanır. Temizleme, üretim worker'ının hazır olmasını gerektirmez.

| İstek | Davranış |
| --- | --- |
| `GET /api/player-cards/historical-jobs/{jobId}/cleanup-preview` | Salt okunur kesin kapsam, fingerprint, engeller ve onay metni |
| `POST /api/player-cards/historical-jobs/{jobId}/cleanup` | `idempotencyKey`, `expectedFingerprint`, `confirmation`; yeni/tekrar bulunan kalıcı iş için `202` + `Location` + doğrudan iş DTO'su |
| `GET /api/player-cards/historical-cleanups` | `seasonEndYear`, `datasetId`, `status`, `limit` filtreleriyle iş dizisi |
| `GET /api/player-cards/historical-cleanups/{cleanupId}` | Kalıcı durum, aşama, sayaçlar, heartbeat, hata ve izin verilen eylemler |
| `GET /api/player-cards/historical-cleanups/by-request-key?key=…` | Yanıtı kaybolmuş kabul isteğini aynı anahtarla salt okunur uzlaştırma |
| `POST /api/player-cards/historical-cleanups/{cleanupId}/pause` | Parti sınırında duraklatma; sıradaki iş hemen duraklatılabilir |
| `POST /api/player-cards/historical-cleanups/{cleanupId}/resume` | Duraklamış/başarısız aynı işi checkpoint'inden yeniden kuyruğa alma |
| `POST /api/player-cards/historical-cleanups/{cleanupId}/cancel` | Yalnız hiç silme commit edilmemişse iptal ve kapsam korumasını kaldırma |

Geçersiz onay `400`, bulunmayan kayıt `404`, değişen/korunan kapsam veya izin verilmeyen durum geçişi `409` verir. Eski sürümde tamamlanmış silme isteğinin tekrarı `200` ve eski receipt'i döndürür. Eski senkron SQL silme fonksiyonu yeni silme başlatamaz; yalnız tamamlanmış receipt tekrarını sunar.

İş DTO'sunda `expectedCounts` ile `deletedCounts`, `status`, `phase`, `checkpoint`, `destructiveStartedAt`, `heartbeatAt`, `canPause`, `canResume`, `canCancel` ve başarıda `receipt` bulunur. Polling kalıcı sayaçları okur; her istek büyük tabloları yeniden saymaz. Aynı anahtar başka hedef/fingerprint/onay ile kullanılamaz.

## DB korumaları ve transaction sınırları

`20261104122422_AddDurableHistoricalCleanupJobs`, `ml.historical_cleanup_jobs` tablosunu, veri setinde `cleanup_job_id` bağlantısını ve `deleting` durumunu ekler. Envanter 32 NBA + 24 ML tablosudur. Önceki receipt'ler korunur. Migration mevcut yarım çalışmaları kuyruğa almaz ve kullanıcı verisi temizlemez.

Kabul akışı pahalı önizleme/sayımı ortak admission kilidinden önce yapar. Kısa kabul transaction'ı ortak admission, hedef üretim işleri ve veri seti kilitleri altında kapsamın/durumun değişmediğini doğrular; temizleme kaydını ve `deleting` korumasını birlikte commit eder. İlk worker aşaması, artık değişmesi engellenmiş kapsamdaki sayıları onaylanan değerlerle tekrar karşılaştırır. Uyuşmazlıkta silme başlamadan hata görünür; kapsam kendiliğinden genişletilmez.

Silme partileri `(186872682, 2)` ortak admission kilidini almaz. Her parti kalıcı iş satırını, hedef üretim işlerini ve hedef veri setinin yazma kilidini alır. Silme, gerçek etkilenen satır sayısı, checkpoint, heartbeat ve lease/epoch doğrulaması aynı transaction'dadır. Transaction rollback olursa sayaç ve silme birlikte geri alınır.

Silme sırası devreler → pencereler → oyuncu-günler → günler → tekrar deneme yapraklarından ebeveynlere üretim işleri → veri setidir. Anahtar sıralı partiler `OFFSET` kullanmaz. Son transaction kalan satırları ve toplamları doğrular; üretim işleri/veri seti, nihai receipt ve `succeeded` durumu birlikte tamamlanır.

`historical_player_days_cleanup_cursor(dataset_id, player_day_id)` indeksi ve ebeveyn kimliğine konulan checkpoint alt sınırı, pencere/devre partilerinin başka veri setlerinin geniş oyuncu-gün satırlarını tekrar tekrar taramasını önler. Ebeveyn koşulu `>=`, çocuk bileşik anahtar koşulu `>` olduğundan aynı oyuncunun sonraki partide kalan sonuçları atlanmaz.

DELETE korumaları transition table üzerinden topluca kesin kapsamı doğrular. Pencere/devre başına tekrarlanan receipt/üst kayıt yetki sorguları kaldırılmıştır. Yetki geçerli iş, mevcut transaction/backend, aşama ve lease ile sınırlıdır; tahmin edilmiş session setting veya eski epoch silme yetkisi vermez. Kapsam dışı tek satır bütün partiyi rollback ettirir. Normal INSERT/UPDATE, yayımlanmış veri ve kaynak korumaları sürer.

Üretim/capture/retry isteklerinin eski anahtar hash'leri, temizleme kabul edildiği andan itibaren tekrar üretim başlatmayı engeller. Koruma duraklama ve kısmi hata sırasında sürer; başarıdan sonra receipt üzerinden kalır. Yeni bir anahtarla açık yeni üretim, eski temizleme başarıyla tamamlandıktan sonra normal kurallarla başlatılabilir.

Kalıcı işin kesin kapsamı, onayı ve beklenen sayıları değiştirilemez; sayaçlar geriye gidemez veya beklenen sayıyı aşamaz. Temizleme işlerinin silinmesi ve denetim verisini kaybettiren downgrade reddedilir. Boş kurulum için down/up yolu korunur.

## Worker ve kurtarma

`HistoricalCleanupWorker`, `DailyCardJobWorker` dışında ayrı `BackgroundService` olarak çalışır. Kendi leader kilidi `(186872682, 3)` ve iş başına lease/artan epoch kullanır. Temizleme sağlığı üretim worker'ının readiness durumunu değiştirmez. Süresi dolmuş iş yeni sahip tarafından devralınabilir; eski sahip geçerli epoch olmadan parti çalıştıramaz.

Durumlar `queued`, `running`, `pause_requested`, `paused`, `failed`, `succeeded`, `cancelled` şeklindedir. `failed` ve `paused`, aynı işi sürdürme olanağını korur. Backend kapanışı yalnız mevcut partiyi durdurur; kabul edilmiş iş HTTP isteğinin yaşam süresine bağlı değildir. Geçici parti hataları sınırlı sayıda yeniden denenir, ardından hata kaydedilir.

`HistoricalCleanup` konfigürasyonu:

| Alan | Varsayılan | Amaç |
| --- | --- | --- |
| `BatchSize` | 5000 | Parti başına azami satır; 1–10000 sınırında |
| `LeaseSeconds` | 60 | Kalıcı sahiplik süresi; worker 45–300 sınırında kullanır |
| `BatchDelayMilliseconds` | 100 | Partiler arası kaynak yükünü sınırlama |
| `IdleDelayMilliseconds` | 1000 | İş yokken sorgu aralığı |

Komutlar 30 saniye, DB statement 25 saniye ve lock bekleme 2 saniye ile sınırlıdır. Başlangıç ayarları gerçek DB yükü ve üretim gecikmesiyle ayarlanabilir. Paylaşılan disk/WAL yükü devam eder; iş kimliği, aşama, satır sayısı, süre, epoch ve checkpoint loglanır.

## UI davranışı

Onaydan sonra uzun POST beklemek yerine kalıcı iş paneli açılır. Durum, aşama, tablo bazında commit edilmiş silinen/toplam sayıları, son heartbeat ve sunucunun izin verdiği eylemler gösterilir. Satır yüzdesi kalan süre tahmini değildir; yalnız başarılı iş `%100` görünür.

Kabul yanıtı kaybolursa aynı gövde/anahtar korunur ve salt okunur anahtar sorgusuyla uzlaştırılır. Yeni anahtarla ikinci silme başlatılmaz. Kabul edilmiş işin polling'i üretim komutundan bağımsızdır; başka veri setinde üretim yapılabilir. Sayfa yenilendiğinde işler sunucudan tekrar bulunur.

`deleting` durumundaki veri setinin metadata'sı temizleme bağlantısıyla görünür; gün/oyuncu/model detayları `409 historical_dataset_deleting` ile engellenir. Kısmi hazır günler tutarlı sonuç gibi sunulmaz. URL ve seçimler yalnız nihai başarı/receipt sonrasında temizlenir, ilgili listeler yenilenir.

## Doğrulama

`HistoricalCleanupJobVerification` yalnız `nba_scrape_workflow_test_` önekli geçici PostgreSQL veritabanlarında çalışır. Gerçek kullanıcının kaynak veya hesap verisini kopyalamaz. Doğruluk fixture'ları gerçek saklama/üretim akışından oluşturulur; büyük hacim fixture'ında yalnız sentetik ekleme sırasında INSERT sahiplik kontrolleri atlanır, DELETE korumaları/FK/check/indexler test boyunca etkindir.

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
python3 tests/NbaBetMotor.Scraping.Verification/run_durable_cleanup_checks.py
```

Testler HTTP kabul ve uzlaştırma, gerçek bağımsız worker, lease devri/eski epoch, parti rollback'i, kısmi hatadan devam, silme öncesi iptal, kısmi iptal yasağı, veri okuma/yazma korumaları ve ham/yayımlanmış/kardeş verilerin korunmasını kapsar. Büyük hacim testi yaklaşık 915.333 satırı, eşzamanlı başka veri seti üretimini ve ortak admission kilidinin kullanılabilirliğini ölçer. Güncel sonuçlar [doğrulama raporunda](../verification/historical-cleanup-jobs.json), önceki senkron akışın tarihsel kanıtı [eski raporda](../verification/historical-cleanup.json) tutulur.

4 Kasım 2026 doğrulamasında 117 izole kontrol geçti. 915.333 satırlık kapsam 5.000 sınırıyla 191 partide 38,52 saniyede tamamlandı; kabul 726 ms, parti p95 değeri 509 ms, en uzun parti 859 ms idi. Eşzamanlı başka veri setinin gerçek üretim/yayın süresi 419 ms; ortak admission sorgularının p95 değeri 0,392 ms, en uzunu 89,54 ms oldu. Korunan kaynak/kanonik/yayımlanmış veri özetleri değişmedi. Ölçülen cluster WAL farkı 2.419.742.688 byte olup eşzamanlı üretimi de içerir.

Bu, tek yerel sentetik hacim ölçümüdür; eski senkron yol için kontrollü tam hacim süresi veya gerçek üretim p95/SLO karşılaştırması yapılmadı. Hacim döngüsü SQL partilerini doğrudan çağırır; gerçek worker'ın varsayılan 100 ms parti aralığı toplam süreye ayrıca eklenir. Gerçek veri süresi ve kaynak yükü farklı olabilir.

Gerçek veri temizliğini kullanıcı UI'da kapsamı yeniden görüp onaylayarak başlatır. Migration veya backend açılışı temizleme işi oluşturmaz.

## Yerel kurulum ve mevcut veri kontrolü

Migration 4 Kasım 2026 tarihinde yerel DB'ye uygulandı. Mevcut 55 tablonun tam satır içerik hash'leri ve satır sayıları ile 14 view tanımı aynı kaldı; yalnız yeni boş temizleme işi tablosu ve migration kaydı eklendi. Yeni nullable bağlantı kolonu için veri setlerinin eski kolonları karşılaştırıldı. [Kurulum öncesi/sonrası karşılaştırma](../verification/historical-cleanup-migration-preservation.json) tablo bazında sayıları ve hash'leri içerir.

Büyük korunmuş kardeş veri setleri bulunan gerçek DB'de son devre partisi aday SELECT'i de salt okunur ölçüldü. İndeks ve ebeveyn checkpoint sınırıyla yeni plan `historical_player_days_cleanup_cursor` indeksini kullandı; örnek süre 2,06 ms idi. Önceki aday planındaki geniş ebeveyn taraması kaldırıldı. [Sorgu planı raporu](../verification/historical-cleanup-candidate-plan.json) yalnız SELECT ölçümüdür; farklı cache koşullarındaki bu örneklerden toplam silme hızlanması çıkarılmaz.

Backend yeni derlemeyle yeniden başlatıldığında kullanıcı UI'dan temizlemeyi başlatabilir. İlk gerçek temizleme, kullanıcı onayından sonra oluşacak; ölçülen sentetik süre gerçek işin tamamlanma garantisi değildir.
