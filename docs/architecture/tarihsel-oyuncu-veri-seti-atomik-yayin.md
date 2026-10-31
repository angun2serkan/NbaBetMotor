# Tarihsel oyuncu veri seti: atomik yayın manifest'i

Tarih: 31 Ekim 2026

Durum: 11. görev tamamlandı. 60 yayın ve 16 host/lease kontrolü dahil tam backend/API paketi geçti; build 0/0, EF model uyumlu. Yayın migration'ı yerel DB'ye mevcut satırlar ve view'lar korunarak kuruldu. Gerçek kaynak/dataset/job/oyuncu-gün üretilmedi.

12. görevde yayımlanmış sürümden [toplu model okuma yolu](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md), 13. görevde [salt okunur tarihsel API'ler](tarihsel-oyuncu-veri-seti-salt-okunur-api.md) eklendi. Aşağıdaki okumanın sonraki görev olduğu ifadeleri 11. görevin teslim sınırını kaydeder. Güncel ilerleme [checklist'tedir](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md).

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 11. görevinin uygulama mantığını açıklar. Kalıcı istek [kuyruk belgesinde](tarihsel-oyuncu-veri-seti-kalici-kuyruk.md), `prepared` sonucuna ulaşan hesap/iptal/retry akışı [worker ve kurtarma belgesindedir](tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md).

Bu aşama, hazırlanmış sonuçları tek ve değişmez bir dataset sürümü olarak yayımlar. Hesaplama işlemcisi `prepared` sonucunu üretir; ortak worker ardından yayın işlemcisini otomatik çalıştırarak işi `succeeded` durumuna taşır. Kullanıcının açık kuyruk isteği hazırlama ve yayın akışını birlikte başlatır; ayrıca bir yayın onayı veya butonu gerekmez. Gerçek sezon veya veri seti üretimi geliştirme sırasında başlatılmaz. Toplu model okuma, API/UI ve cron sonraki görevlerdir.

## 1. Hazırlama ile yayın başarısı

| Kayıt | Yayından önce | Yayından sonra |
| --- | --- | --- |
| İş | `prepared` | `succeeded` |
| Dataset | `building` | `published` |
| Dataset yayın kanıtı | `PublishedAt=null`, `ManifestHash=null` | Yayın zamanı ve kararlı manifest hash'i |
| Gün ve oyuncu sonuçları | Tamamı `ready`, 4 pencere/8 yarı | Aynı sayısal kayıtlar, kimlikler ve hesap zamanları |

`prepared`, bütün beklenen günlerin hesaplandığını belirtir. `published`, bu kapsamın ve bağımlılıkların son kez doğrulandığını ve tek dataset kimliğiyle kullanılabilecek yayın kanıtının kaydedildiğini belirtir. Hesaplama günleri yayın sırasında yeniden üretilmez.

İşin `CompletedAt` alanı hesaplamanın tamamlanma zamanı olarak korunur. Yayın zamanı dataset'in `PublishedAt` alanına yazılır; önceki iş audit alanları yeniden tarihlenmez. Yayın için yeni dataset veya ayrı bir latest head oluşturulmaz.

## 2. Çağrılabilir sözleşme

[`IHistoricalDatasetPublicationService`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalDatasetPublicationContracts.cs) iki işlem sunar:

| İşlem | Davranış |
| --- | --- |
| `PublishAsync(jobId)` | Tam `prepared` işin bağlı dataset'ini yayımlar; aynı başarılı işin özdeş tekrarında mevcut yayını döndürür |
| `GetAsync(datasetId)` | Yalnız yayımlanmış sürümün manifest kanıtını salt okunur okur ve doğrular |

Sonuç `HistoricalDatasetPublicationInfo` olur: `DatasetId`, gerçek yayın sahibi `JobId`, `ManifestHash`, `PublishedAt`, gün ve oyuncu-gün sayıları ile tarih/oyuncu sayısı/gün hash'i listesi. Bunlar oyuncuların sayısal özelliklerini toplu okuma sözleşmesi değildir; o yol 12. görevde hazırlanacaktır.

Uygulama mevcut [`HistoricalPlayerDatasetStore.Publications.cs`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalPlayerDatasetStore.Publications.cs) partial sınıfındadır. Store'un metadata, calendar ve envelope doğrulamaları yeniden kullanılır. Gün yazıcısı ile yayın doğrulamasının oyuncu `InputHash` hesabı aynı özel helper'dan gelir; ikinci bir bağımlılık kodlaması geliştirilmez.

[`IHistoricalDatasetPublicationProcessor`](../../src/NbaBetMotor.Application/PlayerCards/Historical/IHistoricalDatasetPublicationProcessor.cs), `ProcessNextAsync` ile henüz yayımlanmamış en eski `prepared` job'u seçer ve bu servisin `PublishAsync` işlemini çağırır. [`HistoricalDatasetPublicationProcessor`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalDatasetPublicationProcessor.cs) oyuncu özelliklerini hesaplamaz ve yeni üretim isteği oluşturmaz.

## 3. Yayın öncesi doğrulama

Yayın yalnız istenen job kimliğine bağlı hazırlanmış dataset için yapılır. Aynı dataset'i paylaşan eski retry parent'ının `interrupted/cancelled/failed` durumu yayın başarısı gibi sunulmaz. Çalışan, kuyrukta veya eksik iş kendiliğinden hazırlanmış kabul edilmez.

Doğrulanan bağlar:

- Sealed hedef sezon kaynağı, snapshot/source hash'i ve frozen maç/roster kataloğu.
- Tam ve yayımlanmış önceki sezon annual manifest'i, üyeleri ve kişisel kart kimlikleri/sonuç hash'leri.
- Onaylı günlük profil, hesaplayıcı ve sayısal sözleşme sürümü.
- Dataset contract/hash, sezon, tarih aralığı ve beklenen gün/oyuncu-gün sayıları.
- Frozen takvimdeki bütün seçili günlerin bulunması, her günün `ready` ve zaman damgalı olması.
- Her günün tam oyuncu evreni, kişisel annual kart bağı ve oyuncu input dependency hash'i.
- Her oyuncu-gün için dört pencere, sekiz yarı ve geçerli sonuç hash'i.

Oyuncu evreni aynı tarih kuralını korur:

```text
U(D) = seçili önceki annual yayın oyuncuları
       ∪ frozen katalogda GameDate < D tarihinde gözlenen roster oyuncuları
```

Sezon ortası aralıkta önceki günlerin roster geçmişi de kullanılır. Dışlanmış maçların kimlik evreni korunur; aynı gün veya geleceğin yeni oyuncuları geçmiş günlere eklenmez. Sayılar kadar oyuncu kimliklerinin tam eşleşmesi de denetlenir.

Yayın, raw box-score veya sayısal pencere payload'larını yeniden okumaz; hesaplayıcıyı çalıştırmaz. Oyuncu kimliği/bağımlılık hash'leri dar projeksiyonla, pencere/yarı sayıları SQL'de oyuncu-gün bazında gruplanarak okunur. Ready gün ve alt sonuçların mevcut DB değişmezlik korumaları esas alınır. Bu doğrulama, saklanan `ResultHash`'in her sayısal kolon üzerinden yeniden hesaplandığı iddiası değildir. Sayısal hesap eşitliği önceki hesap/saklama testlerinin kapsamındadır.

## 4. Manifest hash sözleşmesi

Manifest sürümü `historical-dataset-publication-v1` olur. Alanlar canonical JSON düzeniyle hash'lenir; günler tarih, oyuncular canonical oyuncu kimliği sırasındadır.

| Katman | İçerik |
| --- | --- |
| Gün hash'i | Manifest sürümü, exclusive gün kesimi, beklenen oyuncu sayısı; her oyuncunun `PlayerId`, nullable `AnnualCardId`, `InputHash`, `ResultHash` değerleri |
| Dataset manifest hash'i | Manifest sürümü, dataset ID/hash/contract, kaynak/snapshot kimlik ve hash'leri, önceki yayın ID/manifest hash'i, profil kimlik/hash/sürümleri, sezon/aralık, beklenen sayımlar ve sıralı gün manifest'leri |

`PublishedAt`, `ReadyAt`, `CalculatedAt`, iş kimliği ve çalışma süreleri içerik hash'ine eklenmez. Retry farklı job kimliğiyle aynı dataset'i tamamlasa da içerik kimliği değişmez. Dataset'in kendi kimliği manifest'e dahildir; model denemesi değişebilen latest seçimine bağlanmak zorunda değildir.

Tam manifest JSON'u, bütün oyuncu girdileri veya uzun sezon geçmişi tekrar saklanmaz. Mevcut dataset başlığındaki `ManifestHash` ve `PublishedAt` kalıcı yayın kanıtıdır; gün manifest'leri değişmez kayıtların dar metadata'sından tekrar türetilebilir. Her `Get` ve replay, bu sözleşmeyle hesaplanan hash'i saklanmış değerle karşılaştırır.

## 5. Tek transaction ile dataset ve iş başarısı

`PublishAsync` bir `READ COMMITTED` yazım transaction'ında yürür:

1. İstenen job `FOR UPDATE` ile kilitlenir; `prepared` veya aynı yayın sahibinin `succeeded` durumu gerekir.
2. Job'a bağlı dataset `FOR UPDATE` ile kilitlenir; bütün zarf bağları karşılaştırılır.
3. Frozen kapsam ve manifest doğrulanır.
4. Transaction-local `nbm.historical_publication_job_id` ayarı doğru job kimliğine bağlanır.
5. Dataset `published` yapılır; hash ve yayın zamanı yazılır.
6. Aynı job'un yalnız status alanı `prepared → succeeded` yapılır.
7. DB'den yayın zamanı yeniden okunur ve transaction commit edilir.

Kilit sırası job → dataset olur. Pencere/yarıların tam sayısal içeriklerini kilitlemek gerekmez; ready kayıtlar zaten değişmezdir. Teknik SQL çakışmasında store'un mevcut `23505/40001/40P01` kuralı bütün transaction'ı en fazla üç denemeyle yeniden çalıştırır.

Dataset güncellemesinden sonra iş güncellemesi hata verirse veya devam eden işlem iptal edilirse bütün yayın transaction'ı geri alınır: dataset building, iş prepared ve eski yayınlar olduğu gibi kalır. Commit tamamlandıktan sonraki iptal yayını geriye çeviremez. Yanıtın kaybolması gibi belirsiz bir sonuçta aynı job ile replay yapılır.

PostgreSQL timestamp hassasiyeti ile .NET saat değeri arasındaki son basamak farkını önlemek için başarılı yanıtın `PublishedAt` değeri DB'den okunur. Sonraki replay aynı kaydedilmiş zamanı döndürür.

## 6. DB yayın korumaları

[`20261031183954_AddHistoricalDatasetPublication`](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/20261031183954_AddHistoricalDatasetPublication.cs) yeni tablo veya sayısal kolon eklemez; yayın protokolünü güçlendirir:

- Hazır job'un `succeeded` geçişinde yalnız status değişebilir; source/ref/profile/aralık ve hesap audit alanları korunur.
- Job bağlı dataset'in publish geçişi, transaction'da tanımlanmış tam eşleşen `prepared` yayın sahibini gerektirir.
- Deferred constraint trigger'ları commit anında aynı dataset'in published, doğru sahibin succeeded olmasını birlikte zorunlu kılar.
- Bir dataset için yalnız bir succeeded yayın sahibi bulunabilir; retry parent'ları kendi eski terminal durumlarında kalır.
- Önceki ready gün, oyuncu/pencere/yarı ve published dataset değişmezliği devam eder.

Dataset tek başına published bırakılıp transaction commit edilemez. Sıradan çalışan/terminal başka bir job başarıya yükseltilemez. İlk task'ların job bağlı olmayan sentetik/manuel saklama yolu geriye uyumluluk için korunur; yeni yayın servisi ise job sahipliğini zorunlu tutar.

Migration geri alınırken succeeded iş veya job bağlı published dataset varsa audit kaybını/koruma gevşemesini önlemek için işlem reddedilir. Henüz job bağlı yayın kanıtı bulunmayan durumda yayın trigger/index'leri kaldırılır ve önceki job guard tanımı geri getirilir; eski migration kaynakları yerinde değiştirilmez.

## 7. Worker, yeniden başlama ve tekrar okuma

[`DailyCardJobWorker`](../../src/NbaBetMotor.Api/Services/DailyCardJobWorker.cs) mevcut ortak liderlik kilidi altında çalışır. Her turda annual/daily/tarihsel hesaplama sırasından sonra yayın işlemcisini çağırır. O turda bir hesaplama işi bulunması yayın aşamasını atlatmaz; yalnız hem hesaplama hem yayın tarafı boşsa kısa bekleme yapılır. Böylece yeni hesaplama isteklerinin varlığı hazırlanmış dataset'lerin yayınını sürekli ertelemez.

Hesaplama ve yayın ayrı transaction'lardır. Hesaplama tamamlandıktan sonra uygulama durursa kalıcı `prepared` job sonraki worker turunda veya yeniden başlatmada yeniden seçilir. Kurtarma sırasında bütün hazır günleri tamamlanmış bir hesaplama işi `prepared` yapılırsa aynı yayın yolu kullanılır. Yayın aşaması günleri yeniden hesaplamaz ve yeni bir retry job'u açmaz.

Servis kapanışı veya liderlik bağlantısının kaybı aynı cancellation token'ını yayın işlemine de iletir. Commit öncesi kesinti, `prepared`/`building` durumunu korur; commit sonrası job `succeeded` olduğundan sonraki seçimden çıkar. Teknik hata worker'ın mevcut hata ve yeniden deneme döngüsüne gider. Kaynak/kapsam doğrulama hatası başarı gibi işaretlenmez: hatalı en eski `prepared` iş saklanır ve düzeltilene kadar sonraki yayınları bekletebilir. Otomatik atlama, bozuk sonucu değiştirme veya yeni hata kuyruğu bu aşamanın kapsamına eklenmez.

Aynı başarılı job ile eşzamanlı veya sonraki publish çağrısı yeni kayıt, yeni zaman ya da yeni head oluşturmaz. `GetAsync` kendi `REPEATABLE READ READ ONLY` transaction'ında yalnız published sürümü ve tek succeeded sahibini okuyup manifest'i doğrular; okuma yayın yapmaz.

Kaynak/review/takvim sonradan değişse de eski yayın bugünkü canonical veriyle yeniden kurulmaz. Yeni bir kaynak, referans veya hesap sürümü yeni dataset kimliği gerektirir. Önceki yayın değiştirilmez ve yeni yayının hata alması önceki sürümü ortadan kaldırmaz.

Bu teslim toplu model okuma yolunu, tarihsel API/UI rotalarını veya cron'u eklemez. Model eğitimi ve gerçek sezon veri seti üretimi başlatılmaz. Sıradaki görev 12, yayımlanmış dataset kimliğine bağlı toplu sayısal model okumasıdır.

## 8. Doğrulama kaydı

31 Ekim 2026'da [`HistoricalDatasetPublicationVerification`](../../tests/NbaBetMotor.Scraping.Verification/HistoricalDatasetPublicationVerification.cs) grubundaki **60 izole PostgreSQL kontrolü** geçti. Her fixture gerçek migration, frozen kaynak, hesap işlemcisi ve yayın servisini kullanır; veritabanı test sonunda kaldırılır.

| Alan | Doğrulanan sonuç |
| --- | --- |
| Tam yayın | Beş günün 2/3/3/3/4 oyunculu toplam 15 oyuncu-gün kapsamı doğru tarih sırasıyla yayımlandı; dataset ve tam sahibi iş birlikte başarılı oldu |
| Eşzamanlılık/replay | İki eşzamanlı yayın, tekrar yayın ve salt okunur `Get` aynı hash, dataset/job ve kalıcı yayın zamanını döndürdü; yeni sonuç veya head oluşmadı |
| Eksik/geçersiz iş | Queued, running, cancelled, interrupted, bulunmayan iş ve yayımlanmamış set okuması reddedildi; reddedilen çağrılarda satır fingerprint'i aynı kaldı |
| Audit ve sonuçlar | Hesap tamamlanma zamanı, checkpoint, ready kimlik/zamanları, numeric pencere/yarılar ve önceki kaynak/annual/yayın/head/günlük sonuçlar korundu |
| Hata sonrası devam | Dataset yazımından sonraki job güncellemesine kontrollü hata verildi; her iki durum rollback oldu. Gerçek yayın işlemcisi aynı en eski prepared işi tekrar alıp başarıyla yayımladı; sonraki prepared iş tüketilmedi |
| İşlem içi iptal | Dataset güncellendikten sonra job güncellemesi kontrollü bekletildi ve token iptal edildi; tüm transaction geri alındı. Aynı hazırlanmış veri sonraki çağrıda yayımlanabildi |
| SQL korumaları | Owner olmadan/yanlış owner ile yayın, dataset'i tek başına commit etme, yayınsız job başarısı ve status yanında audit değiştirme reddedildi; eski yayın değiştirilemedi/silinemedi |
| Retry parent | Interrupted parent'ın child'ı yayımlandı; parent kendi başarısı gibi replay yapamadı. Dataset okuması doğru child job'u döndürdü, parent audit'i değişmedi |
| Frozen sürüm | Canonical maç tarihi ve review kararı değiştikten, yeni DI provider açıldıktan sonra da eski set aynı manifest'i verdi; okuma satır yazmadı |
| Migration | Boş DB'de son sürüm → runtime migration → son sürüm turu geçti. Yayın audit'i varken runtime'a dönüş `23514` ile reddedildi; bütün satırlar ve migration geçmişi aynı kaldı |

Gerçek ortak worker'ı iki HTTP host ile sınayan [`HistoricalWorkerVerification`](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWorkerVerification.cs) **16 kontrolle** geçti. Recovery bitmeden veya standby'da yayın polling'i başlamadı; hesap işi bulunan turda da yayın çağrıldı. Lease kaybında eski token iptal edildi, yeni lider recovery sonrasında yayına geçti ve geciken eski üretici yeniden yayın yapmadı. Hesap işlemcisinin `prepared` sınırını koruyan mevcut **48 runtime kontrolü** de geçti.

Derleme **0 uyarı / 0 hata** ile tamamlandı; EF modelinde bekleyen değişiklik yok. Kullanılan komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Tam backend/API paketi son kodla geçti. 97 saf kart, 478 timeline, 77 annual üretim, 103 daily üretim, 153 kart persistence, 55 tarihsel storage, 41 kaynak, 2.140 oyuncu-gün, 78 kuyruk, 48 runtime, 16 tarihsel host, 60 yayın, 64 günlük yönetim, 22 günlük worker ve 49 annual yönetim kontrolü başarılıdır. Mevcut parser, source/workflow, review, sorgu/API ve gerçek API entry-point/Swagger/health kontrolleri de geçti. Test veritabanları kaldırıldı; gerçek 32 NBA + 22 ML tablosu ile migration geçmişinin test boyunca değişmediği fingerprint ile doğrulandı.

### 8.1 Yerel migration ve veri koruma

`20261031183954_AddHistoricalDatasetPublication`, API/worker host'u açılmadan doğrudan EF CLI ile yerel geliştirme DB'sine uygulandı. Önce/sonra bütün mevcut tablolarda tam satırların hash'leri, 14 view tanımı ve migration geçmişi karşılaştırıldı.

| Kurulum kanıtı | Sonuç |
| --- | --- |
| Tablo envanteri ve satırlar | 32 NBA + 22 ML tablo aynı; bütün mevcut satır fingerprint'leri aynı |
| View'lar | 14 NBA view tanımı aynı |
| Migration geçmişi | Eski kayıtlar aynı; yalnız yayın migration'ının bir kaydı eklendi |
| Yayın korumaları | Üç yeni trigger ve tek başarılı yayıncı indeksi kuruldu; job guard yayın protokolüyle güçlendirildi |
| Mevcut kart/yayınlar | 2.892 annual kart satırı ve 4 yayın korundu; günlük durum 0 |
| Gerçek tarihsel üretim | Kaynak, dataset, job ve oyuncu-gün 0; published tarihsel dataset 0 |

Kaynak maç/review verileri ve mevcut kart/yayınlar değiştirilmedi. Migration kurmak yeni üretim isteği açmaz; gerçek tarihsel üretim kullanıcı tarafından ileride UI'dan başlatılacaktır.

Tam sezon performans/depolama pilotları ayrı görevlerdir; bu sentetik kontroller tam sezon hız/bellek ölçümü değildir. 11. görev checklist'te tamamlandı; sonraki [toplu model okuma](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) ve [salt okunur API](tarihsel-oyuncu-veri-seti-salt-okunur-api.md) teslimleri de hazırdır. Güncel sıradaki görev [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir.
