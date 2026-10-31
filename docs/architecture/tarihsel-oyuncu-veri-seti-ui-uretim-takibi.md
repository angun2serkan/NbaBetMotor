# Tarihsel oyuncu veri seti: UI üretim takibi

Tarih: 1 Kasım 2026

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 16. görevinin geliştirme mantığını ve doğrulama sonuçlarını tutar. [Seçim ve önizleme ekranı](tarihsel-oyuncu-veri-seti-ui-secim-ve-onizleme.md), mevcut [üretim yönetimi API'lerine](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) bağlanır. Backend hesap kuralları, worker, kuyruk veya veritabanı şeması bu teslimin kapsamı değildir.

Temel dosyalar: [HistoricalProductionPanel.jsx](../../../ui/src/components/HistoricalProductionPanel.jsx) görünümü; [useHistoricalProduction.js](../../../ui/src/useHistoricalProduction.js) okuma/takip ve eylem entegrasyonunu; [historicalProduction.js](../../../ui/src/historicalProduction.js) yaşam döngüsü, ilerleme ve kalıcı istek koordinasyonunu içerir. [API istemcisi](../../../ui/src/api.js), [rotalar](../../../ui/src/routes.js), [tarihsel sayfa](../../../ui/src/pages/HistoricalPlayerCardsPage.jsx) ve [CSS](../../../ui/src/historicalCards.css) bunları mevcut ekrana bağlar.

## 1. Açık üretim ve sabit kaynak seçimi

`#/player-cards/historical` üzerinde sezon, önceki sezonun tam sabit yayını ve tarih aralığı seçilir. Kullanıcı kapsamı kontrol ettikten sonra aynı seçime ait başarılı önizlemeyle üretimi başlatabilir. Sayfa açılışı, URL değişimi, yeniden bağlantı veya polling üretim başlatmaz.

| İşlem | API | Kaynak anlamı |
| --- | --- | --- |
| Hazır kaynakla başlatma | `POST historical-jobs` | Önizlemedeki exact `SourceId`, seçili sabit yayın ve tarih aralığı |
| Kaynak hazırlayarak başlatma / güncel kaynağı kullanma | `POST historical-jobs/refresh-source` | Önizlemedeki `InputHash`, `ExpectedSourceHash` olarak sabitlenir |
| İptal talebi | `POST historical-jobs/{jobId}/cancel` | Ekranda izlenen exact iş |
| Kaldığı yerden yeniden deneme | `POST historical-jobs/{jobId}/retry` | Durmuş denemenin frozen kaynak, referans, profil ve aralığı; child job |

Kaynak yenileme, yalnız metadata yenileme değildir: kaynak hazırlığı ve veri seti üretimini başlatan açık eylemdir. Kaynak içeriği değişmişse ayrı sürüm hazırlanır; önceki yayın korunur. İçerik değişmemişse backend aynı immutable kaynağı/veri setini tekrar kullanabilir. Yenileme her tıklamada zorunlu kopya üretir iddiası yoktur.

Formdaki sezon veya referans değiştirilmesi, seçili eski işin bağımlılıklarını değiştirmez. Üretim paneli izlenen işin kendi sezonunu, referansını ve tarih aralığını gösterir. Retry bugünkü önizleme veya latest kaynakla yeni hesap başlatmaz.

## 2. İş yaşam döngüsü ve ilerleme

| Durum | UI anlamı |
| --- | --- |
| `queued` | Kalıcı kabul edildi, worker sırası bekleniyor |
| `capturing` | Beklenen kaynak sürümü hazırlanıyor; source/dataset ve hedef sayımları henüz null olabilir |
| `running` | Frozen kaynakla günler hesaplanıyor ve kaydediliyor |
| `cancel_requested` | İptal istendi, worker'ın güvenli durması bekleniyor |
| `prepared` | Hesaplar hazır; atomik yayın henüz tamamlanmadı |
| `succeeded` | İş başarılı; model kullanımı için dataset yayın durumu da gösterilir |
| `failed`, `partial`, `interrupted`, `cancelled` | Durmuş deneme; uygun ise aynı bağımlılıklarla retry |

İlerleme, backend'in kaydedilmiş `ReadyDayCount` ve `ReadyPlayerDayCount` değerlerinden gösterilir. Null hedefler sıfır veya yüzde 100 yapılmaz. İlerleme sayıları, son tamamlanan gün, hata mesajı ve hata kodu birlikte okunabilir. `prepared` durumunda polling sürer; hazırlama ile yayın başarısı aynı duruma indirgenmez.

## 3. Okuma, URL ve görünür sayfada takip

İş geçmişi sayfalı `GET historical-jobs`; seçili iş `GET historical-jobs/{jobId}` üzerinden okunur. Liste filtreleri ile seçili iş kimliği ayrı tutulur. Başka sayfadaki bir işin kimliği yalnız mevcut listede görünmüyor diye değiştirilmez.

Tarihsel rotada mevcut seçim alanlarına ek olarak `jobId`, `jobPage`, `jobPageSize` ve `jobStatus` saklanır. Referans yayını, önizleme günleri ve iş geçmişi birbirinden bağımsız sayfalanır. İş kimliğiyle derin bağlantı yeni POST gerektirmez.

Polling yalnız görünür ve bağlı sayfada yürütülür. Bekleyen istekler iptal edilebilir; eski istek/filtre/iş kimliğine ait yanıt yeni paneli değiştiremez. Tekrarlanan zamanlayıcılar üst üste GET üretmez. Sayfa yeniden görünür olduğunda güncel durum tekrar okunur. Ağ hatası önceki ilerlemeyi yeni başarılı okuma gibi sunmaz.

Görünür sayfada ilk okuma hemen, aktif listelenen veya seçili iş varsa sonraki okuma önceki tur tamamlandıktan 3 saniye sonra yapılır. `visibilitychange` ve bağlantı değişimi zamanlayıcı/AbortController yaşam döngüsünü yönetir. Kabul edilmiş POST veya GET ile uzlaştırılmış istek, eski GET neslini hemen geçersizleştirir; daha önce yola çıkan okuma iptal talebini ya da yeni child seçimini geriye alamaz. Listede görülmeyen annual/daily veya başka sayfadaki işler için ortak admission denetimi backend'in `409` yanıtında kalır.

İptal/retry düğmeleri ilgili iş aşamasında görünür kalır; durum okunurken veya işlem gönderilirken geçici olarak devre dışı olur. Her polling turunda kaldırılıp yeniden oluşturularak klavye odağı kaybettirilmez. İş başlığına odak taşıma yalnız seçili iş kimliği değiştiğinde yapılır; her ilerleme güncellemesi ekranı yeniden kaydırmaz.

## 4. Yanıtı belirsiz kalan işlemler

Başlatma ve retry anahtarları HTTP isteğinden önce üretilir ve exact payload ile birlikte aynı tarayıcı sekmesinin oturum deposunda tutulur. Kullanıcı eylemi sürerken ikinci eylem başlatılmaz.

Bağlantı kopması veya sonucu belirsiz sunucu yanıtı, backend'in işi kabul etmediğini kanıtlamaz. Böyle bir durumda yeni anahtar üretilmez ve POST kendiliğinden tekrar edilmez. Kullanıcı saklanan aynı isteği açıkça yeniden gönderebilir; backend idempotency aynı işe veya aynı retry child'ına bağlar. Sayfa yenileme ve seçim değişimi saklanan isteğin kaynağını değiştirmez.

İptal, exact job kimliğine bağlıdır; belirsiz sonuç işin GET durumuyla uzlaştırılabilir. İptal talebi görülmeden iş durmuş sayılmaz. Depoda tutulan veri oyuncu istatistiği veya kimlik bilgisi değildir; işlem türü, kapsam, kaynak kimliği/hash ve istek anahtarıdır.

Depolanan intent sürümlenir, alanları doğrulanır ve en fazla 16 KiB okunur. Depo kullanılamazsa veya eski intent bozuksa yeni POST gönderilmez; kullanıcıya açıklama gösterilir. HTTP 400/404/409 gibi kesin retlerde intent temizlenebilir; ağ hatası, 5xx, 408/429 veya isteğe uymayan başarılı yanıtta aynı intent korunur. GET ile uzlaştırma da exact anahtar/kapsam/hash ve retry soy bağını ister; rastgele benzer iş yeterli değildir.

Sayfadan ayrıldıktan sonra eski POST tamamlanabilir. Eski koordinatör, depoyu temizlemeden önce hâlâ kendi intent'inin kayıtlı olduğunu karşılaştırır. Böylece yeniden açılan ekranın daha sonra sakladığı yeni isteği silemez. Aynı koordinatörde eşzamanlı ikinci send/resend ve işlem devam ederken GET uzlaştırması engellenir. Otomatik POST tekrarı veya belirsiz isteğe yeni anahtar atama yapılmaz.

## 5. Kapsam sınırı

Bu adım üretimi yönetir ve iş metadata'sını izler. Veri seti → gün → oyuncu seçimi, H1/H2 ve sezon/5/10/20 sayısal incelemesi 17. görevde kalır. Gerçek haftalık/aylık/sezonluk pilotlar 18–20. görevlerdir. Geliştirme sırasında gerçek sezon üretimi kullanıcı adına başlatılmaz.

## 6. Doğrulama kaydı

Son kaynaklarla 1 Kasım 2026 tarihinde aşağıdaki kontroller tamamlandı. Ortamda kurulu Node **24.11.1** kullanıldı; yeni npm bağımlılığı kurulmadı.

```sh
node --test tests/*.test.js
node node_modules/vite/bin/vite.js build
```

| Kontrol | Sonuç |
| --- | --- |
| Tüm UI testleri | **146/146 geçti**; 0 hata, 0 skip. Önceki 128 teste 18 üretim kontrolü eklendi. |
| Sözleşme/yaşam döngüsü | Bağımsız job URL alanları; GET filtreleri ve iptal edilebilir okumalar; dört POST'un exact alanları; frozen/capture seçimi; null/0 ve ilerleme; `prepared` durumunda takip; iptal/retry aşamaları. |
| İstek koordinasyonu | Kayıp kabul yanıtından sonra yeniden açılan koordinatör aynı payload/anahtarla tek işi buldu. GET uzlaştırması POST üretmedi. Yanlış anahtar/hash, farklı parent/profile/source/dataset retry bağı ve uyuşmayan başarılı yanıt kabul edilmedi. Depo hatası POST'u engelledi; 409 ile 503/ağ belirsizliği ayrıldı. |
| Yarışlar | Eşzamanlı send/resend ve işlem devam ederken uzlaştırma ikinci POST oluşturmadı. Eski koordinatörün gecikmiş K1 sonucu, yeniden açılmış koordinatörün sakladığı K2 intent'ini silemedi. |
| Üretim derlemesi | Vite 8.3.4, **72 modül**, başarılı ve chunk boyutu uyarısı yok. Ana JS **478,03 kB / gzip 130,74 kB**; tarihsel ekran JS **43,65 kB / gzip 11,85 kB**, CSS **5,12 kB / gzip 1,32 kB**. |
| İlk açılış | Sentetik API'de ilk 7 isteğin tamamı GET; iş/POST sayısı **0**. Önizleme açık kullanıcı eylemiyle alındı. |
| İlk üretim ve yayın | UI'ın kaynak yokken yalnız bir `refresh-source` POST'u gönderdiği, expected hash'i taşıdığı doğrulandı. İlk `#1001` yanıtında source/dataset ve dört sayaç bilinmeyen kaldı; takip sonunda **3/3 gün, 1.743/1.743 oyuncu-gün** ile `succeeded/published` gösterildi. |
| İptal | Seed `#1001` capturing durumunda UI'dan iptal edildi: önce `cancel_requested` ve bekleme açıklaması, sonraki GET'te `cancelled` gösterildi. İptal isteği anında tamamlanmış sayılmadı. |
| Frozen retry | Interrupted `#1001` için yalnız `idempotencyKey` gövdeli retry POST'u gönderildi. `#1002` child seçimi URL'ye geçti; **1 hazır gün / 580 oyuncu-gün** korundu ve parent bağlantısı gösterildi. |
| Kayıp POST yanıtı | Backend'in kabul edip 502 döndürdüğü sentetik senaryoda yeni başlatma kapandı ve aynı isteği gönderme alanı çıktı. Açık tekrarın yol/gövdesi ilk POST ile birebir aynıydı; **2 POST, 1 iş**. |
| Yayın beklemesi | Held `prepared` işte **3/3 ve 1.743/1.743** gösterilmesine rağmen yayımlandı denmedi; atomik yayın uyarısı ve GET takibi sürdü. Ayrı bu kontrol grubunda 87 GET'in 28'i seçili iş okumasıydı; POST **0**. |
| Liste/geç yanıt | 31 iş 25+6 sayfalandı. İlk sayfada görünmeyen `#1002` seçili kalabildi. 1.100 ms geciken `#1001`/ikinci sayfa okumasından sonra daha yeni `#1002` seçimi korunarak ikinci geçmiş sayfası gösterildi. |
| Masaüstü/mobil | 1280×720 ve 390×844 kontrolü geçti. Mobil belge genişliği **390 px**, özetler iki kolon; seçili iş başlığı menü altında kalmadan yaklaşık 74 px üst payla açıldı. İki progressbar'ın max/now değerleri 3/3 ve 1743/1743; etiketleri görünür. Geçici viewport sıfırlandı. |
| Konsol/doküman | Kontrol edilen sekmede warn/error kaydı yok. Yerel Markdown bağlantıları ve iki reponun whitespace kontrolü tamamlandı. |

Tarihsel ekran [App.jsx](../../../ui/src/App.jsx) içinde `lazy/Suspense` ile yalnız rotasına girilince ayrı JS/CSS olarak yüklenir. İlk ortak derlemede 500 kB chunk uyarısı oluştuğu için bu sınır sayfa bazında ayrıldı; limit artırılarak uyarı gizlenmedi. Son build ve mobil tam sayfa yenilemesi bu yükleme yoluyla doğrulandı.

Test dosyası: [historical-production.test.js](../../../ui/tests/historical-production.test.js). [Sentetik fixture](../../../ui/tests/mock-historical-cards.mjs) için `/__test` senaryoları: `historical-production-ready`, `frozen`, `long-running`, `capturing`, `prepared`, `retry`, `history`, `delayed`, `ambiguous`, `conflict`, `unavailable` (`historical-production-` öneki her birinde kullanılır). Önceki seçim/önizleme senaryoları GET-only olarak kalır. Her kontrol grubunda log sıfırlandığından yukarıdaki sayılar ayrı gruplara aittir; tek bir toplam olarak sunulmaz. Fixture yalnız sentetik iş metadata'sı taşır; gerçek sayısal sonuç veya kaynak satırı üretmez.

Tarayıcı kontrolleri `127.0.0.1:5097` mock API ve `127.0.0.1:5178` Vite ile yapıldı. Gerçek backend/veritabanına bağlanılmadı; migration, gerçek kaynak/dataset/job/oyuncu-gün üretimi veya cron başlatılmadı. Backend kodu değişmediği için backend test paketi yeniden çalıştırılmadı; yeni DB fingerprint veya gerçek worker/pilot kanıtı iddia edilmez.

Görünürlükte zamanlayıcı temizliği, abort ve eski yanıt engelleri kod incelemesinde doğrulandı. Kullanılan sanal tarayıcı, başka sekme açıldığında da test sayfasını `visible` tuttuğundan gerçek bir `document.hidden=true` sekme geçişi tarayıcı üzerinden doğrulanamadı. Görünür durumdaki polling, prepared takibinin sürmesi ve terminal durumda durması sınandı; gizli sekme geçişi için gerçek tarayıcı kontrolü ayrıca yapılabilir.

16. görev tamamlandı. Sıradaki 17. görev veri seti ve oyuncu-gün inceleme ekranıdır; gerçek pilotlar sonraki görevlerde kalır.
