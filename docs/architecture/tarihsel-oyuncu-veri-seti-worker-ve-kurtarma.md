# Tarihsel oyuncu veri seti: worker, checkpoint, iptal ve kurtarma

Tarih: 31 Ekim 2026

Durum: 10. görev tamamlandı. 48 runtime ve 14 iki-host/lease kontrolü ile mevcut backend/API paketi geçti. Migration yerel DB'ye veri korunarak uygulandı; gerçek tarihsel iş veya sezon üretimi başlatılmadı.

14. görevin [üretim API/capture uzantısı](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md), worker'a kalıcı `capture_expected` isteklerini işleme aşaması ekler. Kaynak/set henüz oluşmadığında capturing, iptal ve recovery desteklenir; bağlandıktan sonra aşağıdaki frozen hesap/checkpoint akışı kullanılır. Bu belgedeki capturing durumunun kullanılmadığı ifadeler 10. görevin ilk teslim sınırını kaydeder.

11. görevde [atomik dataset yayını](tarihsel-oyuncu-veri-seti-atomik-yayin.md) eklendi. Hesap işlemcisinin sonucu yine `prepared` olur; ortak worker ayrı yayın işlemcisini çağırarak tam seti `published`, sahibi işi `succeeded` yapar. 12. görevde [toplu model okuması](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) da tamamlandı. Aşağıdaki yayının sonraki görev olduğu ifadeleri 10. görevin teslim sınırını kaydeder; güncel ilerleme [checklist'tedir](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md).

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 10. görevinin uygulama mantığını açıklar. Kalıcı isteğin kaynak/ref/profil/dataset bağları [kuyruk belgesinde](tarihsel-oyuncu-veri-seti-kalici-kuyruk.md), saf kronolojik hesap ve tipli gün yazımı [hesaplama belgesindedir](tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md).

Bu teslim, açıkça kuyruğa kaydedilmiş tarihsel işleri mevcut worker ile çalıştırır. Yeni istek oluşturan zamanlayıcı eklenmez. Gerçek sezon üretimi geliştirme sırasında başlatılmaz; doğrulamalar geçici veritabanlarında yapılır. API/UI, veri setini yayımlama ve cron ayrı görevlerdir.

## 1. Mevcut worker ve tek lider

[`DailyCardJobWorker`](../../src/NbaBetMotor.Api/Services/DailyCardJobWorker.cs), annual/daily işlere ek olarak `IHistoricalDatasetJobProcessor` çağırır. Yeni bir paralel worker veya ayrı lider seçimi kurulmaz.

- Liderlik aynı PostgreSQL session kilidine bağlıdır: `pg_try_advisory_lock(186872682, 1)`.
- Lider bağlantısı düzenli denetlenir. Bağlantı kaybı veya host kapanışı, çalışan üretime iletilen ownership token'ını iptal eder.
- Liderlik alınınca üç iş türünün recovery işlemleri çalışır; ardından sıradaki iş aranır.
- Her tur ilk iş bulunana kadar annual, daily ve historical işlemcileri bu sırayla sorgulanır. Kuyruğa kabulde ortak admission kilidi `(186872682, 2)` ve üç türün aktif iş kontrolleri korunur.
- Yedek host lider olana kadar iş tüketmez. Tarihsel işlemcinin `RecoverAsync/ProcessNextAsync` portları host liderine yöneliktir; kullanıcı API'si değildir.

Bu düzen bellekte tek yürütme varsayımına dayanmaz. Eski worker daha geç callback üretse de, gün yazımı için DB'de hâlâ çalışan ve doğru dataset'e bağlı bir job sahibi olması gerekir.

## 2. Hesap tamamlanması ve yayın ayrımı

`succeeded` durumunun mevcut DB anlamı, bağlı dataset'in yayımlanmış olmasıdır. 10. görev yalnız hesaplama ve kurtarmayı tamamladığından **`prepared`** durumu eklenir.

| Durum | Anlam |
| --- | --- |
| `queued` | Kalıcı istek var; henüz bu job tarafından çalıştırılmadı |
| `running` | Worker isteği aldı; eksik günler frozen girdilerden hesaplanıyor |
| `cancel_requested` | Çalışan job'un ilerleme izni iptal edildi; işlem durduruluyor |
| `cancelled` | Kullanıcı iptali tamamlandı; önceden hazır günler saklı |
| `interrupted` | Host/token/bağlantı veya teknik kesinti; hazır günler saklı, açık retry mümkün |
| `failed` | İşlemcinin `ArgumentException` olarak yakaladığı geçersiz hesap girdisi gibi bir hata; başarılı günler korunur |
| `prepared` | Bütün beklenen günler tamamlandı; dataset hâlâ `building`, yayınlanmış sayılmaz |
| `succeeded` | Mevcut yayın sözleşmesinin durumudur; dataset yayını 11. görevde bağlanır |

`capturing` ve `partial` durumları mevcut şema ile uyumluluk için kalır; bu frozen-source işlemci yeni raw capture başlatmaz. Normal claim `queued → running` olur. Tamamlanmış `prepared` iş tekrar çalıştırılmaz, iptal edilmez veya hesap eksikmiş gibi retry edilmez. `prepared → succeeded` yayın geçişi bu teslimde açılmaz; 11. görevde yayın protokolüyle birlikte ele alınmalıdır.

## 3. Frozen kaynakla çalışma ve bellek durumunu yeniden kurma

[`HistoricalDatasetJobProcessor`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetJobProcessor.cs) ortak admission altında sıradaki queued job'u running yapar. Kaynak, önceki annual yayın, profil, tarih aralığı ve dataset kimliklerini kalıcı zarfla karşılaştırır.

Dataset'in gerçek gün durumları okunur; yalnız `ready` olmayan günler sıraya konur. Eksik gün varsa pinned kaynak ve annual kartlar tek paket halinde yüklenir, yeni bir `HistoricalPlayerDayTimeline` kurulur. İlk eksik gün sezon ortasındaysa timeline o kesime kadar geçmişi bir kez tüketir; daha sonra kronolojik ilerler.

Hazır günlerin istatistikleri yeniden hesaplanıp yazılmaz. Timeline bir sonraki eksik güne doğrudan ilerlerken gerekli önceki raw gözlemleri bellekte tüketebilir; bu, tamamlanmış gün kayıtlarının yeniden üretilmesi değildir. İş kesildiğinde mutable timeline belleği kalıcılaştırılmaz. Yeni retry, aynı immutable kaynak paketinden bellek durumunu yeniden kurar ve korunmuş ready satırlarını atlar.

Bütün günler zaten ready ise raw girdi paketi yeniden yüklenmeden son durum normalize edilebilir. Sayısal sonuçlar, oyuncu-gün ID'leri, sonuç hash'leri ve ilk hesap zamanları korunur. Dataset yayınına veya current head değişikliğine dokunulmaz.

## 4. Sahiplik, atomik gün yazımı ve checkpoint

`IHistoricalPlayerDatasetStore.WriteJobDayAsync(jobId, day)` günlük yazımın runtime yoludur. Kilit sırası **job → dataset → gün/oyuncu/pencere** olur:

1. Job satırı `FOR UPDATE` ile alınır. Durumun `running`, dataset/source/reference bağlarının doğru olması gerekir.
2. Transaction içinde `nbm.historical_job_id` yerel ayarı yazılır. Ayar transaction bittiğinde kalmaz.
3. Dataset kilitlenir; mevcut typed gün yazıcısı bütün oyuncuları, dört pencereyi ve sekiz yarıyı aynı transaction'da yazar.
4. Tamlık guard'ları geçince gün `ready` olur.
5. Job'un `last_completed_date` değeri kesintisiz ready prefix'inden hesaplanır ve **aynı transaction'da** yazılır.

Hata, iptal veya checkpoint yazım hatası, yeni günün tamamını ve checkpoint güncellemesini birlikte geri alır. Bir gün commit edilmişken checkpoint'in o gün için geride kalacağı ayrı bir başarı transaction'ı bırakılmaz.

Yeni SQL owner trigger'ları ad sıralamasıyla eski shape guard'larından önce çalışır. `historical_dataset_days`, `historical_player_days`, `historical_player_windows` ve `historical_player_window_halves` yazımlarında owner ayarı ile job satırını doğrular ve kilitler. Job iptal edilmiş, kesilmiş veya terminal olmuşsa eski üretici yazamaz. Parent job'dan gelen geç callback yeni retry job'una sahiplik kazanmaz.

Bir dataset herhangi bir historical job'a bağlandıktan sonra eski sahipsiz `WriteDayAsync` portu reddedilir. Job bağlı değilken önceki tek-gün/pilot yolu korunur. Böylece runtime sahibini kontrol etmeyen alternatif port üzerinden koruma atlanamaz.

### Checkpoint, en büyük hazır tarih değildir

`ml.historical_contiguous_checkpoint(datasetId)`, frozen takvimde ilk eksik günden önceki en son ready tarihi verir. Daha ileride tek başına ready bir gün bulunması aradaki boşluğu tamamlanmış göstermez.

Örnek: beş beklenen günde yalnız D4 hazırsa checkpoint null kalır. D2'nin yazılması bunu değiştirmez; D1 de hazır olunca checkpoint D2'ye ulaşır. D3 tamamlandığında önceden korunmuş D4 sayesinde checkpoint D4 olur. D5 tamamlanınca bütün takvim hazırdır.

Worker yalnız checkpoint'e bakarak gün atlamaz; DB'deki gerçek ready gün kümesini kullanır. Retry child'ı ilk oluşturulurken checkpoint null olabilir; mevcut ready kayıtlar yine korunur ve ilk owned yazım/son normalizasyonla kesintisiz prefix hesaplanır.

## 5. İptal, kesinti ve recovery

`IHistoricalDatasetQueue.CancelAsync(jobId)` admission ve job kilidi altında çalışır:

- Queued job doğrudan `cancelled` olur; hesap başlamaz, hazır dataset verileri silinmez.
- Çalışan/capturing job, henüz eksik gün varsa `cancel_requested` olur. Monitor yürütme token'ını durdurur; sonraki owned yazım da DB'deki durum nedeniyle reddedilir.
- Running job'un bütün günleri çoktan ready olmuşsa geç gelen iptal `prepared` olarak normalize edilir; tamamlanmış iş geri çevrilmez.
- Hazırlanmış veya başka terminal job için yeni iptal isteği reddedilir.

Worker token'ı kapanış veya lease kaybıyla iptal edilirse iş kesintisi olarak ele alınır. Yeni lider `RecoverAsync` sırasında running/capturing/cancel_requested işleri job kilidiyle inceler. Bütün günler hazırsa prepared, kullanıcı iptali istenmişse cancelled, diğer kesintilerde interrupted durumuna geçilir. Hazır günler güncellenmez veya silinmez.

Eski worker sonradan bitiş callback'i gönderirse terminal parent üzerinde işlem yapılmaz. Son günün commit'inden sonra exception veya iptal gelmesi, hazır veriyi cancelled/interrupted durumuna geri götürmez; son normalizasyon tamlığı esas alır. DB erişilemediği sırada terminal durum yazımı da tamamlanamayabilir; kalıcı ready günler ve atomik checkpoint sonraki liderin recovery'si için durur.

Loglar job ID ve exception türü taşır. Kalıcı kullanıcı mesajları kontrollü `job_cancelled` veya `historical_failed/historical_interrupted` kodları ve sabit açıklamalardır; ham exception metni, SQL veya kaynak payload'ı UI mesajına yazılmaz.

## 6. Açık ve idempotent retry

`RetryAsync(parentJobId, RetryHistoricalDatasetRequest(key))` durmuş `cancelled/interrupted/failed/partial` job için yeni child kaydı oluşturur. Aynı job tekrar queued/running yapılmaz.

| Korunan bağ | Retry davranışı |
| --- | --- |
| SourceId / raw snapshot | Aynı frozen sürüm kullanılır; yeni canonical capture yapılmaz |
| ReferencePublicationId / kişisel annual bağı | Bugünkü latest yayına geçirilmez |
| ProfileId / dataset hash / tarih aralığı | Parent'ın tam bağımlılık zarfı korunur |
| DatasetId ve ready sonuçlar | Aynı dataset devam eder; satır kimlikleri/hash'leri/tarihçesi korunur |
| ParentJobId | Yeni yürütme eski job'a audit bağıyla bağlanır |

Aynı retry anahtarı ve aynı parent önceki child'ı döndürür. Anahtar başka iş için kullanılmışsa reddedilir. Parent için child zaten oluşturulmuşsa farklı anahtarla kardeş deneme açılmaz; sonraki retry en son durmuş child üzerinden ilerler. Bu kararlar ortak admission kilidi altında alınır ve aynı anda iki retry talebi iki aktif yürütme yaratmaz.

Kaynak/review veya hesap kuralı yenilenecekse bu teknik retry değildir; yeni kaynak/dataset sürümüyle ayrı bir asıl istek gerekir. Hazır veya yayımlanmış işi eksik hesapmış gibi tekrar başlatma bu protokolün parçası değildir.

## 7. Migration ve kapsam sınırı

[`20261031180808_AddHistoricalDatasetRuntime`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/20261031180808_AddHistoricalDatasetRuntime.cs) yeni tablo eklemez. Job durumuna `prepared` ve tamlık check'i, runtime sahiplik trigger/fonksiyonları, kesintisiz checkpoint fonksiyonu ve job runtime guard'ını ekler. Eski migration dosyalarının kuralları yerinde değiştirilmez.

Runtime guard, prepared durumuna yalnız bütün beklenen gün/oyuncu kapsamı hazır ve checkpoint son frozen tarihteyse izin verir. Prepared parent'tan hesap retry'si ve aynı job üzerinde geri dönen yürütme izni reddedilir. Mevcut terminal audit değişmezliği ve dataset/day/typed sonuç korumaları devam eder.

`Down`, herhangi bir historical job audit kaydı varsa reddedilir. Boş job altyapısında runtime trigger/fonksiyonları kaldırılıp önceki durum kısıtları geri alınabilir; migration veri silerek geri dönmez. Gerçek DB kurulumu ve öncesi/sonrası veri koruma kanıtı ayrıca doğrulama kaydında belirtilmelidir.

Bu teslim tarihsel API/UI rotası, veri seti yayını, model eğitimi, otomatik job/cron veya kullanıcı adına gerçek sezon üretimi eklemez. Sonraki görev 11, tamamlanmış dataset'in değişmez yayın manifest'ini atomik oluşturma ve yayın başarı durumuna bağlanmadır.

## 8. Doğrulama kaydı

31 Ekim 2026'da aşağıdaki doğrulamalar tamamlandı:

| Kontrol | Sonuç |
| --- | --- |
| Solution build | 0 uyarı, 0 hata |
| EF model/migration uyumu | Yeni migration ve model aynı; bekleyen model değişikliği yok |
| Runtime grubu | `HistoricalDatasetRuntimeVerification`: 48 izole PostgreSQL kontrolü geçti |
| Normal üretim | Beş günün 2/3/3/3/4 oyunculu, toplam 15 oyuncu-gün kapsamı `prepared` oldu; dataset `building`, yayın alanları null kaldı |
| Frozen retry | Commit edilmiş ilk günün ID/hash/hesap zamanı değişmedi; yeni child aynı source/ref/profile/dataset bağlarını kullandı; kalan sonuçlar kesintisiz baseline ile eşitti |
| İptal ve recovery | Queued iptalinde hesap başlamadı. Running iptali ve kesintide hazır günler korundu. Repeated recovery terminal/prepared sonuçları geriye çevirmedi |
| Eski üretici | Recovery ile parent yetkisi kaldırılıp child tamamlandıktan sonra geç parent callback'i sonuçları değiştirmedi; sahipsiz servis yazımı reddedildi |
| Doğrudan SQL korumaları | Terminal parent ayarıyla veya owner olmadan gün insert'i, eksik dataset'i prepared yapma ve terminal job'u running'e döndürme `23514` ile reddedildi; durum değişmedi |
| Son commit yarışı | Son gün commit'inden sonraki exception, token/user iptali ve recovery tamlığı prepared olarak tanıdı; tamamlanan günler bozulmadı |
| Atomik checkpoint | Kontrollü checkpoint update hatası yeni gün/player/window/half satırlarını da geri aldı; explicit retry temiz biçimde tamamladı |
| Boşluk içeren prefix | Önceden ready D4 ve sonra yazılan D2, D1 eksikken checkpoint'i ilerletmedi; D1'den sonra checkpoint D2'ye ulaştı. Korunmuş D4 yeniden yazılmadı |
| Host/lease grubu | `HistoricalWorkerVerification`: iki gerçek HTTP host'u ve gerçek PostgreSQL liderlik kilidiyle 14 kontrol geçti |
| Liderlik sırası ve kaybı | Historical recovery ready'den önce; standby historical polling yapmadı. Annual/daily önceliği korundu. Lider bağlantısı sonlandırılınca eski ownership token iptal edildi; yedek recovery sonrası lider oldu ve tek lease kaldı |
| Migration rollback | Boş altyapının runtime/foundation rollback ve reapply yolu geçti; job audit varken geri alma reddedildi. Eski test, belirli foundation-öncesi migration'a hedeflenerek sonraki migration'lardan bağımsız tutuldu |
| Mevcut uygulama | 97 saf kart, 478 timeline, 77 annual üretim, 103 günlük üretim, 153 persistence, 55 tarihsel saklama, 41 kaynak, 2.140 oyuncu-gün, 78 kuyruk, 64 günlük yönetim, 22 eski worker ve 49 annual yönetim kontrolüyle birlikte bütün backend/API paketi geçti |
| Test sırasında gerçek DB | 32 NBA + 22 ML tablosunun tüm satır fingerprint'leri ve EF migration geçmişi aynı kaldı; test DB'leri kaldırıldı |
| Yerel runtime kurulumu | Migration uygulandı; 54 mevcut tablonun satırları ve 14 NBA view tanımı aynı. Eski migration kayıtları korundu, yalnız beklenen bir kayıt eklendi; 5 runtime owner/job trigger'ı doğrulandı |
| Gerçek üretim sınırı | Kaynak/dataset/job/oyuncu-gün 0/0/0/0, günlük durum 0; 2.892 annual kart ve 4 yayın korundu. Kurulum öncesi historical job bulunmadığı da kontrol edildi; consumer kullanıcı adına iş üretmedi |

Runtime grubu gerçek frozen kaynak, annual kartlar, işlemci ve owned yazıcı kullanır. Kontrollü store decorator'ı yalnız commit sonrası hata/iptal/bekleme senaryoları üretir. Host grubu gerçek HTTP/PG lease üzerinde kontrollü processor'larla liderlik/token sınırını sınar; gerçek sayısal hesap ve checkpoint eşitliği runtime grubundadır. İki host üzerinde gerçek sezon üretimi yapıldığı ileri sürülmez.

Çalıştırılan ana komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
dotnet ef database update 20261031180808_AddHistoricalDatasetRuntime --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
```

Odaklı doğrulama uygulamasındaki `--historical-runtime-only` seçeneği runtime ve host gruplarını birlikte çalıştırır. `NBA_SCRAPE_TEST_CONNECTION_STRING` gerekir ve yalnız `nba_scrape_workflow_test_` önekli test DB kabul edilir. Tam backend komutu da aynı grupları çalıştırır. Yeni runtime fixture'ı EF iç servis sağlayıcısını mevcut bağlantı tabanlı test kurulumu ile paylaşır; üretim DbContext ayarları ve uyarı politikası değiştirilmez.

Tam sezon süre/bellek/depolama kazancı ölçülmedi; 18–19. görevlerin pilotları ayrı kalır. Sonraki [atomik yayın](tarihsel-oyuncu-veri-seti-atomik-yayin.md) ve [toplu model okuma](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) teslimleri tamamlandı; güncel sıradaki görev [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir.

Uygulama dosyaları: [işlemci](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetJobProcessor.cs), [iptal/retry](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetQueue.Lifecycle.cs), [owned gün yazımı](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalPlayerDatasetStore.Ownership.cs), [runtime DB korumaları](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalDatasetRuntimeGuards.cs).
