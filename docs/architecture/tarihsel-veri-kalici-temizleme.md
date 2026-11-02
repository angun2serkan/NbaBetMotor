# Tarihsel çalışmaların hesap verilerini kalıcı temizleme

2 Kasım 2026. Tarihsel üretim ekranından eski ve tamamlanamamış çalışmaların oluşturduğu hesap kayıtları veritabanından silinebilir. Bu işlem liste filtresi veya arşivleme değildir. Gerçek silme, kullanıcının kapsamı inceleyip yazılı onay verdiği POST ile çalışır.

## Kullanım ve kapsam

Tarihsel çalışma listesinden durmuş bir deneme seçilir, **Verileri kalıcı sil** açılır. Önizleme aynı yarım veri setini paylaşan tüm denemeleri ve gerçek çalışma, veri seti, maç günü, oyuncu-gün, pencere ve yarı sonucu sayılarını gösterir. Örneğin #2–#5 denemeleri ortak veri seti #2'yi kullanıyorsa birlikte temizlenir; bir denemeyi kaldırıp ortak hesap verisini geride bırakmaz.

Kullanıcı gösterilen `VERİ SETİ #… SİL` metnini aynen yazdıktan sonra **Onaylanan kayıtları kalıcı sil** etkinleşir. Veri setine bağlanmamış, dışarıda parent/child bağlantısı olmayan tek bir başarısız kaynak isteği için `ÇALIŞMA #… SİL` kullanılır; sayısal kayıt sayıları sıfırdır. Başka kapsama uzanan retry bağlantıları olan istekler temizlenmez.

Yayımlanmış veri seti, yayın manifest'i taşıyan sonuç, başarılı veya prepared iş silinemez. Annual/daily/historical üretim sırada, çalışıyor, iptal bekliyor veya yayımlanmayı bekliyorsa temizleme engellenir. Önizleme engelin nedenini açıklar.

Ham sezon kaynakları, snapshot ve ham gözlemler, annual referans yayınları, hesap profilleri, canonical NBA verileri ve diğer veri setleri korunur. Temizleme makbuzu küçük bir denetim kaydıdır; silinen sonuç payload'larını içermez.

## API

- `GET /api/player-cards/historical-jobs/{jobId}/cleanup-preview`: READ ONLY / REPEATABLE READ önizleme; hiçbir üretim veya silme oluşturmaz.
- `POST /api/player-cards/historical-jobs/{jobId}/cleanup`: `idempotencyKey`, `expectedFingerprint`, `confirmation` alır. Worker liderinin hazır olmasını gerektirmez. Aynı başarılı isteğin tekrarı aynı makbuzu `reused=true` ile döndürür.

Önizleme job/dataset kimlikleri, bağımlılıklar, iş durumları ve gerçek kayıt sayımlarını SHA256 parmak iziyle bağlar. Kapsam değişmişse POST 409 verir; kullanıcı yeniden önizleme alır. Geçersiz onay 400, bulunmayan hedef 404'tür. Yanıtlar `no-store` kullanır.

## Atomiklik ve silme korumaları

`20261102200123_AddHistoricalDatasetCleanup`, `ml.historical_cleanup_receipts` tablosunu ve SQL protokolünü ekler. Envanter 32 NBA + 23 ML tablosudur. Önceki tabloların kolonları ve ilişkileri değişmez.

Silme işlemi ortak admission kilidini, ilgili iş kilitlerini ve dataset yazma kilidini sırayla alır. Güncel scope ve koruma koşulları yeniden doğrulanır. Ardından küçük makbuz ve yalnız o transaction'a ait yetki oluşturulur. Yarılar, pencereler, oyuncu-günler, günler, retry yapraklarından parent'lara işler ve dataset aynı transaction'da silinir. Gerçek silinen sayılar önizlemeyle karşılaştırılır; fark veya hata varsa makbuz dahil bütün işlem rollback olur.

Mevcut değişmezlik trigger'ları genel olarak devre dışı bırakılmaz. DELETE istisnası yalnız aynı transaction ID'sine sahip makbuzun tam dataset/job kapsamına uygulanır. Tahmini session setting veya önceki transaction makbuzu başka bir kaydı silme izni vermez. Yayımlanmış dataset koruması ve full-review dışlama kuralları değişmez. Geç kalmış üretici, silinmiş iş sahibi üzerinden sonuç yazamaz.

Makbuz, eski üretim istek anahtarlarının yalnız SHA256 hash'lerini tutar. Silinen Start/Capture/Retry isteğinin daha sonra tekrar gönderilmesi 409 ile engellenir; yeni bir idempotency anahtarıyla açık yeni üretim yapılabilir. Silme isteğinin kendi anahtarı sonuç kaybından sonra makbuzu güvenle yeniden okumak için korunur. Makbuz bulunan şemanın downgrade edilmesi denetim bilgisini silmemek için reddedilir.

## UI tutarlılığı

Silme, üretim komutlarıyla aynı kalıcı oturum koordinatörünü kullanır. Önizleme veya sonucu belirsiz POST varken çakışan üretim/iptal/retry işlemleri gönderilmez. Onaylı isteğin exact gövdesi ve anahtarı ağ hatası veya sayfa yenilemesinden sonra korunur; otomatik POST tekrarı yapılmaz. **Aynı isteği yeniden gönder** aynı makbuzu alır.

Başarıda yalnız gerçekten silinen URL seçimleri kaldırılır; çalışma geçmişi, dataset incelemesi ve sezon seçenekleri yenilenir. Geç gelen önizleme yeni seçime uygulanmaz. Başka bir çalışmaya geçmiş kullanıcı eski POST yanıtıyla yanlış çalışmaya yönlendirilmez.

![Sentetik kalıcı temizleme önizlemesi](../verification/historical-cleanup-preview.png)

## Doğrulama

`HistoricalCleanupVerification` yalnız `nba_scrape_workflow_test_` önekli geçici PostgreSQL veritabanında fiziksel satır silmeyi, korunan verilerin tam satır eşitliğini, rollback'i, gerçek admission-lock yarışlarını, idempotent tekrarı, eski isteklerin geri dönüşünü, worker gerektirmeyen HTTP ve migration down/up kurallarını sınar. Genel backend paketinde EF'in süreç genelindeki servis sağlayıcı önbelleğini paylaşmaması için ayrı süreçte çalışır.

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:BuildInParallel=false
# Bağlantı yalnız izole workflow DB'ye işaret etmelidir:
dotnet tests/NbaBetMotor.Scraping.Verification/bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll --historical-cleanup-only
```

UI fixture'ında `historical-production-cleanup` senaryosu #1001–#1002 / dataset #801'i silinebilir, #1003 / #802'yi yayımlanmış olarak sunar. Bu senaryo gerçek backend veya veritabanına erişmez. UI ve gerçek veritabanına dokunmadan yapılan testler, kurulum ve koruma kanıtı `docs/verification/historical-cleanup.json` dosyasında kaydedilir.

Son doğrulama: 72 yeni izole PostgreSQL/API kontrolü dahil tam backend paketinin 49 doğrulama grubu, 172 UI testi ve üretim derlemesi geçti. Solution derlemesi 0 uyarı / 0 hata verdi; EF model ile migration eşleşti. Tarayıcıda ortak kapsam/sayımlar, tam onay metniyle etkinleşme ve eksik onayla kapalı kalma sentetik veriyle doğrulandı.

Migration gerçek yerel DB'ye kuruldu. Önceki **54 tablonun tüm satır/sütun hash'leri ve 14 view tanımı aynı kaldı**; yalnız beklenen migration kaydı ve boş 23. ML makbuz tablosu eklendi. Gerçek silme çağrısı yapılmadı. Salt okunur gerçek önizlemede #5, #2–#5 / dataset #2 için 102 gün, 70.402 oyuncu-gün, 281.608 pencere ve 563.216 yarı satırı gösterdi. Başarılı #6 / yayımlanmış dataset #3 temizlemeye kapalı kaldı. Backend yeni kodla yeniden başlatıldıktan sonra kullanıcı bu kapsamı UI'da onaylayabilir.

PostgreSQL satırları gerçekten DELETE edilir. Bu özellik `VACUUM FULL` çalıştırmaz veya işletim sistemindeki veritabanı dosyasının anında küçüleceğini iddia etmez; boşalan alan PostgreSQL tarafından yeniden kullanılabilir.
