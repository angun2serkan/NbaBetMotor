# Oyuncu kartları: ilk kurulum ve sabit sezon üretiminin UI yönetimi

Tarih: 29 Ekim 2026

İlgili belgeler: [Geliştirme planı](../plans/oyuncu-kartlari-gelistirme-plani.md), [annual hesap ve kaynak mantığı](oyuncu-kartlari-sezon-uretimi.md), [günlük üretim ve güvenlik](oyuncu-kartlari-gunluk-uretim-yonetimi.md).

## Başlangıç sorunu ve çözüm

Sabit sezon kartı yalnız kendi tamamlanmış sezonunun ham box-score verilerinden üretilir. Önceki sezon kartına bağımlı değildir. Günlük sezon içi durum ise hedef sezondan önceki sezonun yayımlanmış sabit kartlarını referans alır. İlk UI yalnız günlük akışı açtığından, boş ML veritabanında başlangıç yapmak mümkün değildi. Annual hesaplama hizmeti CLI'da mevcut olsa da kullanıcı onu arayüzden başlatamıyordu.

Yeni akış:

```text
Tamamlanmış sezonun ham verisi
→ Sabit sezon kartları: sezon seç / kapsam kontrolü / açık başlatma / tam yayın
→ Sonraki sezonun günlük ekranında kullanılabilir sabit referans
→ Seçilen günlük kesimlerin kullanıcı tarafından üretilmesi
```

Örneğin 2025–26 sabit kartını hazırlamak için 2024–25 kartı gerekmez. Bu sabit yayın oluştuktan sonra 2026–27 günlük ekranının referans listesinde görünür. Sistem hiç kart yokken başlayabilir; sahte/boş önceki sezon yayını, zincirleme eski sezon üretimi veya yaş temelli başlangıç değeri gerekmez.

Bu teslimde gerçek kart veya günlük durum üretimi kullanıcıya bırakılır. İşlemler yalnız UI'da açık **Üretimi başlat** isteğiyle sıraya girer. Cron etkinleştirilmez.

## UI akışları

**Oyuncu kartları** menüsünün ilk girişi `#/player-cards/annual` olur. İki görünüm arasında geçiş bulunur:

| Görünüm | Girdi | Sonuç |
| --- | --- | --- |
| Sabit sezon kartları | Tamamlanmış sezon; hash doğrulanmış kaynaklar ve o sezonun ham istatistikleri | Aynı sezondaki bütün oyuncuların sabit H1/H2 kartları |
| Günlük sezon içi veriler | Hedef sezon, kesim/aralık ve önceki sezonun tam sabit yayını | Hedef sezona ait tarihli sezon/5/10/20 durumları |

Sabit görünümde kullanıcı sezonu seçer, **Kapsamı kontrol et** ile kaynağı doğrular ve **Üretimi başlat** ile işi kuyruğa alır. Sezon seçenekleri canonical sezonlardan gelir; kart/yayın tablosunun boş olması seçenekleri yok etmez. Devam eden sezon açıklaması görünür ve sabit üretime açılmaz. Geçmiş sezon olmak kapanış kanıtı değildir; kaynak kapanışını önizleme ve frozen capture doğrular.

Önizleme maç, oyuncu, inceleme nedeniyle dışlanan maç ve varsa mevcut yayın bilgisini gösterir. GET, ekran yenileme veya sekme geçişi profile/snapshot/kart/iş oluşturmaz. Mevcut bir sezon yayını varsa yeni çalışma eski kayıtları silmez; aynı girdiler tekrar kullanılır, kaynak düzeltmesi yeni immutable sürüm olur.

Üretim geçmişi, kaynak durumu, başarılı/hatalı oyuncu sayıları, iptal ve frozen retry görünür. Yayımlanmış oyuncular aynı publication ID'ye sabit sayfalanır. Kart ayrıntısında ilk/ikinci yarı, toplam/maç başı sayımlar, ham FT/2P/3P yüzdeleri, gözlenen katılım ve takım dönemleri vardır. Günlük 20 denemelik dengeleme annual kartın kendi yüzdesi gibi gösterilmez.

Günlük ekranda referans eksikse **Sabit kartları hazırla** bağlantısı önceki sezonu annual görünümde seçer. Bu geçiş kendi başına üretim başlatmaz. Önceki sezonun ham verisi de yoksa ayrıca veri toplamak gerekir; mevcut en eski sezon sabit referans olarak hazırlanıp takip eden sezondan test yapılabilir.

## Backend ve ortak iş kuyruğu

`IAnnualCardManagementService` seçenek, salt okunur önizleme, iş yönetimi ve yayımlanmış sonuç okumalarını sağlar. `IAnnualCardJobProcessor`, shared worker'ın çağırdığı kalıcı iş yürütme portudur. `SeasonCardGenerationService` sayısal annual hesapları yürütmeye devam eder; ikinci bir hesap algoritması eklenmez.

Kaynak akışı: `SeasonCardManifestBuilder.BuildAsync` → `ICardInputReader.ReadAsync` ile önizleme → kullanıcı POST'u → worker'da yeniden manifest doğrulaması → `CaptureAsync` → frozen annual generation → atomik tam yayın. Yalnız capture aşaması sayısal girdileri dondurur. Önizleme ile üretim arasında kaynak değişebilmesi nedeniyle worker önizleme sonucunu körlemesine kabul etmez.

Takvim zinciri, normal sezon kapanışı, final maçlar, Cup ayrımı, canonical maç/takım bağları ve HTML hash'leri mevcut annual mantığıyla doğrulanır. Eksikler `SeasonCardSourceNotReadyException.Code` üzerinden güvenli Türkçe açıklamaya çevrilir. Dosya yolu, SQL veya ham exception API'ya verilmez. `exclude_pending_reviews_v1` ve nullable alan kuralları korunur.

Yeni `ml.annual_card_jobs` tablosu, tek sezona ait kullanıcı isteğini ve snapshot/run/yayın bağlarını saklar. Annual işte **reference_publication_id yoktur**. Önceki annual/daily yayın, işin başlatılması veya tamamlanması için gereksinim değildir. Mevcut 13 ML tablosuna bir iş tablosu eklenir; sayısal kartlar mevcut `player_season_cards` tablosunda kalır.

Annual ve daily işleri aynı PostgreSQL liderlik ve admission kilidini kullanır. Aynı anda tek etkin kart üretimi kabul edilir; iki akışın aktif iş kontrolü çift yönlüdür. Yedek API GET okumalarını sunar, yeni üretim/retry için 503 verir. Mevcut `DailyCardJobWorker` sınıfı uyumluluk için adı korunarak annual ve daily işlerini birlikte yürütür. Scrape kuyruğundan ayrıdır ve kendiliğinden yeni kart işi oluşturmaz.

## Sahiplik, yayın ve retry

Annual run oluşturma ve yayınlama, owning annual job satırını kilitleyip aktif durumu, aynı sezonu ve snapshot'ı denetler. Run `annual-job:{jobId}` anahtarıyla kendi işine bağlanır; farklı anahtar daha run açılmadan reddedilir, işin run bağı değişmez. Run'da reference manifest null olmalıdır. Yayımlanan tam oyuncu kümesi ve annual kart ID'leri successful run item'larıyla aynı olmalıdır.

Manifest/head ile annual job'un `succeeded`, run ID, publication ID ve tamamlanma zamanı tek transaction'da kaydedilir. Böylece yayın tamamlanıp HTTP/son callback kaybolduğunda kullanıcı başarısız iş görmez. İptal/recovery job satırını önce kilitler; terminal eski worker işi tekrar açamaz veya başarılı yayını bozamaz. Başarılı staging kartları retry'de korunur.

İş kabul edilirken mevcut annual head ID'si CAS beklentisi olarak sabitlenir. Arada başka düzeltme yayımlanırsa otomatik üzerine yazılmaz. Kaynak değişimi için yeni açık üretim, teknik retry için aynı frozen snapshot/profil kullanılır. Annual kaynağın kapanışı veya kalitesi eksikse mevcut yayın korunur.

## API

| Uç | İşlev |
| --- | --- |
| `GET /api/player-cards/annual-options` | Boş ML veritabanında da canonical sezon seçenekleri |
| `GET /api/player-cards/annual-jobs/preview?seasonEndYear=2026` | Kapanış/kapsam/kalite önizlemesi; üretim yapmaz |
| `POST /api/player-cards/annual-jobs` | Yalnız `seasonEndYear` ve `idempotencyKey` ile açık üretim isteği |
| `GET /api/player-cards/annual-jobs` ve `/{jobId}` | İş geçmişi ve oyuncu ilerlemesi |
| `POST /api/player-cards/annual-jobs/{jobId}/cancel` | Tamamlanan kartları koruyarak durdurma |
| `POST /api/player-cards/annual-jobs/{jobId}/retry` | Yeni idempotency anahtarıyla frozen yeniden deneme |
| `GET /api/player-cards/annual-batches?seasonEndYear=2026` | Mevcut/yeni sabit yayın sürümleri |
| `GET /api/player-cards/annual-batches/{publicationId}/players` | Aynı immutable yayına sabit oyuncu sayfaları |
| `GET /api/player-cards/annual-cards/{cardId}` | Yayımlanmış sabit kart ve kalite ayrıntısı |

Listeler üst sınırlarla okunur; unpublished staging kartı bu UI okuma uçlarından açılmaz. 400 geçersiz sezon/seçim, 404 bilinmeyen kayıt, 409 aktif iş/idempotency çakışması, 503 hazır olmayan worker/depo anlamındadır.

## Doğrulama ve kurulum kaydı

İzole PostgreSQL doğrulaması boş ML ile başlar. Sentetik tamamlanmış sezonun canonical maç/katılım kayıtları ve kontrollü kaynak manifesti kullanılır; gerçek kaynak sitesine istek gönderilmez. Gerçek kaynak manifestinin takvim/hash/kapanış doğrulamaları mevcut annual generation paketinde ayrıca sınanır.

Annual yönetim testinde gerçek controller, DI, paylaşılan hosted worker ve PostgreSQL ile eşzamanlı HTTP gönderimleri aynı işe bağlandı; önceki annual olmadan ilk tam yayın üretildi ve sonraki sezonun günlük referans listesinde hemen görüldü. Options/GET/önizleme hiçbir profil, snapshot, iş veya kart yaratmadı. Devam eden/gelecek sezon, geçersiz anahtar, sayfalama ve unpublished kart okuması reddedildi. İki yönlü daily/annual busy, çalışan iş iptali, frozen snapshot ile retry, yayın hatasında eski head/kartların korunması ve yayın sonrası callback hatasında atomik başarı doğrulandı.

Son tam backend doğrulaması: 97 saf hesaplama, 77 annual generation, 103 daily generation, 153 persistence, 64 daily management, 22 iki-host worker ve **49 annual management** kontrolü geçti; yanlış owning-job anahtarının run/kart/yayın veya iş bağını değiştirmeden reddedilmesi de kapsandı. Mevcut diğer backend/workflow/API kontrolleri ile gerçek API entry point health/Swagger ve salt okunur kart uçları da geçti. EF doğrulaması 32 NBA + 14 ML tablo ve 14 view, kurulum/geri alma/tekrar uygulama ve model snapshot uyumunu kontrol etti. Kaynak NBA verileri, mevcut gerçek annual kartlar ve migration geçmişi test sırasında korunup geçici test veritabanları kaldırıldı. Çözüm derlemesi **0 uyarı/0 hata**; `has-pending-model-changes` bekleyen model değişikliği olmadığını doğruladı.

UI: **116 otomatik kontrol**, 8 SSR render kontrolü ve üretim derlemesi geçti; diff/whitespace kontrolü temiz. Annual sekme/URL, referanssız başlangıç, mevcut yayın inceleme, 31 oyunculu sayfalama, raw yüzde/null gösterimi, source/current engeli, cross-flow busy, iptal/retry ve yeni yayının daily referansına geçişi sentetik fixture ile doğrulandı. `capturing` kaynak hazırlama aşamasının aktif sayılması; durum takibinin sürmesi ve iki akışta üretim engelinin korunması regresyon kontrolüne eklendi. SSR başlangıç görünümü, iki sekme, önceki referans alanının bulunmaması ve ilk render'ın API/üretim çağrısı yapmamasını doğruladı. Sentetik API/Vite sunucuları kapatıldı. **Görsel tarayıcı QA tamamlanamadı:** tarayıcı aracı kullanılabilir değildi ve native Chrome için Computer Use izni verilmemişti. Otomatik test/build sonucu görsel onay olarak sunulmaz.

Testlerden sonra `20261029140337_AddAnnualCardManagement` yerel geliştirme DB'sine uygulandı. Önceki 45 NBA/ML tablosunun tam satır fingerprint'leri ve 14 NBA view tanımı değişmedi; migration geçmişine yalnız beklenen kayıt eklendi. 2.892 `player_season_cards` satırı ve 4 yayın korundu. Yeni `annual_card_jobs` boş; daily state/job/job-day kayıtları 0/0/0 kaldı. Bu teslimde gerçek kart, günlük durum veya üretim işi oluşturulmadı; cron etkinleştirilmedi.
