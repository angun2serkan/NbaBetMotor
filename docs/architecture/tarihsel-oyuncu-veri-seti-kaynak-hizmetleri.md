# Tarihsel oyuncu veri seti: kapsam önizlemesi ve ortak sezon kaynağı

Tarih: 29 Ekim 2026

14. görevde [üretim yönetimi API'leri](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) için `CaptureExpectedAsync` eklendi: kalıcı işteki önizleme hash'ini dondurur veya aynı sealed sürümü tekrar kullanır; farklı güncel içerik commit edilmez. Önceki bağımsız `CaptureAsync(year)` ve salt okunur önizleme sözleşmeleri korunur.

Durum: [Tarihsel geliştirme checklist'inin](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 4–5. görevlerinin geliştirme kaydı. Bu belge, [oyuncu-gün sözleşmesini](tarihsel-oyuncu-veri-seti-sozlesmesi.md) ve [saklama altyapısını](tarihsel-oyuncu-veri-seti-veritabani.md) tamamlayan kaynak hazırlama hizmetlerini açıklar. Sonuç hesaplama, iş kuyruğu, yayın, API ve UI sonraki görevlerdir.

30 Ekim'de 6–8. görevlerin tek gün/ilerlemeli hesap ve atomik günlük saklama altyapısı tamamlandı; [ayrı belgede](tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md) açıklanır. Bu kaynak hizmetinin sorumluluğu aynı kaldı; kalıcı iş, set yayını ve tarihsel API/UI halen sonraki görevlerdir.

**1 Kasım 2026 güncellemesi:** Yeni tarihsel kaynaklar `exclude_review_games_v2` politikasını kullanır: review maçının sayımları ve roster kimlikleri birlikte dışlanır, katalogda yalnız audit bilgisi kalır. Boş excluded roster geçerli; dahil roster boş olamaz. Bu belgedeki dışlanan kimlikleri koruma anlatımı ve önceki test sayıları legacy v1 teslim kaydıdır. Güncel davranış, migration ve doğrulama [tam dışlama belgesindedir](tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md).

## 1. İki ayrı bağımlılık

Örnek hedef sezon `SeasonEndYear=2024`, yani 2023–2024 sezonudur:

| Bağımlılık | Kaynak | Kullanımı |
| --- | --- | --- |
| Önceki sezon referansı | 2022–2023'ün seçilmiş, tam yayımlanmış annual manifest'i | Oyuncu evreninin başlangıcı ve sonraki hesaplarda sabit kart/atış öncülü |
| Hedef sezon ham kaynağı | 2023–2024'ün tamamlanmış normal sezon katalog/roster/çeyrek girdileri | Tarihe göre kesilecek sezon içi geçmiş |

Hedef sezonun raw snapshot'ının `kind=annual` olması, hedef sezonun hesaplanmış annual kartlarının kullanılacağı anlamına gelmez. Burada bütün sezon ham girdisini bir kez dondurmak için mevcut snapshot biçimi kullanılır. Hedef sezona ait sabit kartların üretilmiş olması gerekmez. Önceki annual referansın sayımları hedef sezonun sayımlarına eklenmez.

Ortak sezon kaynağı önceki yayından ve hesap profilinden bağımsızdır. Aynı frozen kaynak, sonradan farklı geçerli referans veya hesap sürümü kullanan setlerce paylaşılabilir. Kaynak bu aşamada oyuncu-gün sonucu üretmez.

## 2. Görev 4: salt okunur kapsam önizlemesi

[`IHistoricalCardSourceService.PreviewAsync(HistoricalSourceSelection)`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalCardSourceContracts.cs) seçilen geçmiş hedef sezonu, isteğe bağlı tarih aralığını ve tam önceki sezon annual yayınını doğrular. `HistoricalSourceSelection`, `SeasonEndYear`, `ReferencePublicationId`, `FromDate?`, `ToDate?` taşır. Varsayılan aralık önceki yıl 1 Ekim–hedef yıl 30 Eylül'dür; açık seçimde üst sınır hedef yıl 1 Ekim olabilir. Aralık sınırları kapsayıcıdır; yalnız doğrulanmış normal sezon maç günleri sayılır. Lig genelinde maç olmayan günler için durum satırı planlanmaz. Review nedeniyle sayısal dışlanan maçın günü takvimde kalır.

Kullanılacak mevcut parçalar:

- `ISeasonCardManifestBuilder`: retained takvim belgelerinin hash'ini, bağlı ay zincirini, postseason sınırını ve canonical normal sezon maçlarıyla birebir eşleşmeyi doğrular. Uzak kaynaktan veri çekmez.
- `ICardInputReader`: canonical oyuncu/roster/çeyrek girdilerini ve güncel review kanıtını salt okunur okur. Eksik sayısal alanları sıfır yapmaz; nullable kalite sözleşmesini korur.
- Mevcut yayımlanmış annual manifest ve item kayıtları: seçilen önceki sezon referansını doğrular. Değişebilen latest head, verilen yayın kimliğinin yerine geçirilmez.

Her maç günü `D` için beklenen oyuncu evreni:

```text
U(D) = seçilmiş önceki annual yayındaki oyuncular
       ∪ hedef sezonun GameDate < D roster gözlemlerindeki oyuncular
```

DNP, inactive ve bilinmeyen katılım gözlemleri kimlik evrenine dahildir. Review nedeniyle dışlanan maçların roster kimlikleri de korunur; bu, dışlanan maçın katılım/oynanan sayımlarına eklenmesi değildir. İlk kez `D` günü görülecek yeni oyuncu o günün önceden hazırlanmış evrenine alınmaz; sonraki günlerde görünebilir. Önceki annual yayında olup hedef sezonda henüz görünmeyen oyuncular ilk günden itibaren evrendedir.

Önizlemenin oyuncu-gün toplamı `Σ |U(D)|` olur. Bütün sezon oyuncu sayısını gün sayısıyla çarpmak, erken günlere gelecekteki oyuncuları taşır ve doğru kapsam hesabı değildir. Günlük sayımlar aynı günün ilk maç sonucundan etkilenmez; kesim her zaman katı `<D` koşuludur.

`HistoricalSourceCoverage`, bütün sezonun dahil/dışlanmış maç ve gözlem sayılarını, sezon roster oyuncu sayısını, seçilen aralığın maç günü ve beklenen oyuncu-gün toplamını verir. `Days` içinde her tarih için maç, dışlanan maç ve oyuncu sayıları vardır. Bu kapsam, ileride hesaplanacak oyuncunun `<D` istatistik desteğinin yerine geçmez: önizlemenin sezon sayısı tam kaynak kapsamını, oyuncu-gün hesaplarının kapsamı ise ilgili tarihe kadar geçmişi açıklar.

`HistoricalSourcePreview`, hazır olma durumu, `CanCapture`, kapsam, uyarı ve hata koduyla birlikte içerik hash'ini ve varsa aynı hash'li `ExistingSnapshotId/ExistingSourceId` kimliklerini döndürür. Mevcut snapshot'ı bulmak için hesaplanan hash, kalıcı capture'ın kullandığı aynı kararlı sözleşmeden gelir; önizleme snapshot oluşturarak kimlik aramaz.

Önizleme profil, snapshot, historical kaynak, set, job, gün veya oyuncu sonucu oluşturmaz. Beklenen kapsam üretimin planıdır; sonuçların hesaplanmış veya yayımlanabilir olduğu iddiası değildir. Kaynak/review hataları üretime hazır durumundan ayrılır; iptal ve beklenmeyen teknik hatalar başarı gibi dönmez.

| Önizleme durumu | Anlamı |
| --- | --- |
| `ready`, `CanCapture=true` | Kaynak ve seçimin kapsamı doğrulandı; oyuncu-gün sonucu bulunması gerekmez |
| `waiting_source`, `CanCapture=false` | Önceki referans, katalog, kapanış veya seçili maç günü gibi bir bağımlılık doğrulanamadı; `ErrorCode` nedenini taşır |
| `blocked_quality`, `CanCapture=false` | Kaynağın kalite durumu kabul edilmedi |

Geçersiz yıl/aralık/pozitif olmayan yayın kimliği istek hatasıdır; kullanıcı seçimi düzeltilmelidir. Var olmayan ya da yanlış sezon/eksik/uyumsuz profilli önceki yayın `historical_reference_missing` olarak döner. Aynı oyuncunun aynı kaynak tarihinde birden fazla gözlemi varsa önizleme uyarı verir; bunların günlük hesap sırasında sıralanabileceği iddiasında bulunmaz. Mevcut hesaplayıcının belirsizlik kuralı sonraki görevlerde korunacaktır.

## 3. Görev 5: ortak sezon kaynağını dondurma

`IHistoricalCardSourceService.CaptureAsync(int seasonEndYear)` hedef sezonun tamamını dondurur. Önceki annual yayın veya tarih aralığı parametresi almaz; bunlar daha sonra kurulacak veri setinin bağımlılıklarıdır. Hedef sezonun tam ham snapshot'ı, mevcut store'un transaction paylaşan capture yolu üzerinden alınır. Snapshot'ta bütün maç kimlikleri, player universe, kaynak/hash/katalog kanıtı ve review dışlamaları bulunur. Sayısal olarak kullanılan roster gözlemleri `card_input_rows` içinde saklanır; dışlanan maçın roster kimlikleri `excluded_games_json` içinde tutulur.

Yeni tarihsel kaynak iki tablo kullanır:

| Tablo | Saklanan bilgi |
| --- | --- |
| `ml.historical_card_sources` | Hedef sezon, ortak snapshot, snapshot input hash'i, gözlem/maç sayısı ve seal zamanı |
| `ml.historical_card_source_games` | Maç kimliği/tarihi, dışlanma bilgisi, dondurulmuş roster oyuncuları ve satır hash'i |

`SourceHash`, snapshot'ın `InputHash` değeriyle aynıdır. Her güne ham geçmişin kopyası yazılmaz. Yeni kaynak `capturing` olarak başlar; tam katalog eklendikten ve sayımlar doğrulandıktan sonra `ready` olarak seal edilir. Veritabanı guard'ları yanlış sezon/tarih, eksik katalog, yanlış roster/dışlama bağı veya yanlış gözlem sayısıyla seal'i reddeder. Hazır kaynak ve katalog kayıtları değiştirilemez.

Aynı kararlı içerik aynı snapshot hash'ini verir. Mevcut uyumlu snapshot ve hazır historical kaynak tekrar kullanılır; yeni kaynak kart hesaplamasını veya yıllık yayın üretimini tetiklemez. Kaynak/roster/review/katalog kanıtındaki değişiklik yeni hash ve yeni kaynak sürümü gerektirir. Teknik tekrar deneme, bir kez seçilmiş frozen kaynağı sessizce güncellemez.

`HistoricalSourceCaptureResult`, hazır `StoredHistoricalCardSource` ve `Reused` bilgisini döndürür. Önceden oluşturulmuş, aynı hash'li raw snapshot varsa yeniden kullanılır; hazır historical kaynak da varsa aynı `SourceId` döner. Yalnız snapshot'ın yeniden kullanılması ile hazır historical kaynağın yeniden kullanılması ayrı durumlardır.

## 4. Tek transaction ve tekrar deneme sınırı

Önizleme kendi `REPEATABLE READ READ ONLY` transaction'ında çalışır. Manifest doğrulaması, input reader ve previous publication/kapsam okumaları aynı tutarlı DB görünümünü kullanır.

Capture ise kendi yazılabilir `REPEATABLE READ` transaction'ında manifest doğrulamasını, snapshot'ı ve tarihsel kaynak/katalog seal'ini birlikte tamamlar. Manifest'in tarihleri capture satırlarıyla ve aynı transaction'daki canonical tarihlerle eşleştirilir. Dışlanan maçın roster listesi frozen exclusion kanıtından gelir. Yeni kaynak ekleme ve son seal aynı transaction'dadır; katalog yazımı başarısızsa bu çağrının yeni snapshot'ı da commit edilmez.

Mevcut manifest/store kullanıcılarının transaction davranışı korunur: normal `BuildAsync/CaptureAsync` kendi transaction'larını yönetmeye devam eder; bu hizmet için `BuildInCurrentTransactionAsync/CaptureInCurrentTransactionAsync` yolları kullanılır. Raw snapshot input hash'i ve tarihsel kaynak source hash'i tekildir. Tekillik, serialization veya deadlock çakışmasında (`23505/40001/40P01`) yalnız son insert değil, transaction'ın bütün okuma/doğrulama/capture zinciri en fazla üç denemeyle yürütülür. Eski okuma görünümü yeni transaction'a taşınmaz; change tracker her deneme sonunda temizlenir. Bu hizmetler dışarıdan açık transaction kabul etmez.

## 5. Değişmez kaynakla tekrar çalışma

`GetAsync(sourceId)` hazır kaynağı kimliğiyle okur; bugünkü canonical roster veya review durumunu eski kaynağın yerine geçirmez. Eski kaynak eski kanıtını korur. Güncel kaynakları yeniden incelemek ve dondurmak ayrı bir işlemdir; değişiklik varsa yeni sürüm üretir.

Okuma, source/snapshot yıl ve hash bağlantısını, sealed durumunu, tam katalog kimliklerini, katalog satırlarının kararlı hash'lerini ve raw gözlem sayısını doğrular. Katalog `RowHash` içeriği maç kimliği, kaynak tarihi, dışlanma bilgisi ve sıralı roster oyuncularıdır; kaynak sürümünün tam hash'i ayrıca `SourceHash` ile bağlıdır. Raw JSON satırlarının her byte'ını tekrar hash'lemek yerine mevcut değişmez snapshot/row DB korumaları ve sayım/soy bağı kontrolleri kullanılır. `GetAsync` bu aşamada ham oyuncu gözlemlerini ya da sayısal günlük sonuçları döndürmez; kaynak kimliği ve dondurulmuş kataloğu sunar.

Bu aşamada dondurulan tam sezonun içinde ilerideki maçlar da bulunur. Sonraki görevlerde adaptör hem sayısal geçmişe hem oyuncu evrenine `GameDate < D` uygular. Kaynak paylaşılması, bu zaman sınırını gevşetmez. Günlük hazır oyuncu özetleri 6–8. görevlerde eklenecektir.

Tarihsel reconstruction bugün eldeki kaynak sürümünü geçmiş tarih kesimiyle kullanır. `SourceCapturedAt` ve seal zamanı teknik zamandır; geçmişte o bilginin aynen yayımlandığının kanıtı olarak sunulmaz. Kaynak düzeltmesi araştırılacaksa eski setin kaynağı değiştirilmez, yeni kaynak/set sürümü kullanılır.

## 6. Kapsam dışı işler

Bu teslim 5/10/20 hesaplamaz, mevcut hesap matematiğini değiştirmez, hesap profili oluşturmaz ve oyuncu-gün sayısal sonuçlarını yazmaz. Tarihsel dataset/day/window/job tablolarına üretim başlatmaz. Hosted worker, cron, API rotası veya UI düğmesi eklenmez. Gerçek sezon kaynağı ya da veri seti geliştirme sırasında kendiliğinden üretilmez; doğrulama izole sentetik veritabanlarında yapılır.

Servis [HistoricalCardSourceService.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalCardSourceService.cs) ve [HistoricalCardSourceService.Catalogue.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalCardSourceService.Catalogue.cs) içindedir. DI yalnız çağrılabilir scoped hizmeti kaydeder; kendiliğinden üretim başlatmaz. 3. görevdeki sekiz tarihsel tablo yeniden kullanılır; bu teslim yeni migration gerektirmez.

## 7. Doğrulama kaydı

29 Ekim 2026'da aşağıdaki kontroller tamamlandı. Test fixture'ı üç maç günü, iki dahil maç, bir review dışlaması ve üç ham oyuncu gözlemi kullanır; gerçek sezon kaynağı dondurulmadı.

| Kontrol | Sonuç |
| --- | --- |
| Solution build | Başarılı; 0 uyarı, 0 hata |
| EF model/migration uyumu | Son migration'dan beri model değişikliği yok; yeni migration gerekmedi |
| Yeni kaynak hizmetleri | `HistoricalDatasetSourceVerification`: 41 izole PostgreSQL kontrolü geçti |
| Önizlemenin salt okunur olması | Geçerli, geçersiz, eksik referans, kalite ve değişen kanıt senaryolarından sonra DB fingerprint'i aynı |
| Kronolojik evren ve alt aralık | Üç gün için 2/2/3 oyuncu, toplam 7 oyuncu-gün; ikinci–üçüncü gün aralığı 5 oyuncu-gün. Gelecekteki yeni oyuncu erken günlere taşınmadı; dışlanan maçın kimliği/tarihi korundu |
| İlk kurulum ve eşzamanlı tekrar | Önceki yayın veya profil olmadan boş ML'den capture; iki eşzamanlı çağrı tek `SourceId` kullandı, bir sonuç `Reused=true` döndü; sonraki tekrar veri yazmadı |
| Mevcut snapshot ve yeni kanıt | Ayrı capture edilmiş aynı ham snapshot tekrar kullanıldı; değişen katalog kanıtı yeni source hash/sürümü verdi |
| Hata ve iptal | Kontrollü katalog insert hatasında ve devam eden capture iptalinde yeni snapshot, kaynak ve katalog satırları bütünüyle geri alındı |
| Frozen okuma | Canonical tarih ve review durumu sonradan değiştirildiğinde eski `GetAsync` aynı tarih/roster/dışlama kanıtını döndürdü; eski katalogla yeni capture reddedildi |
| Mevcut kart ve uygulama testleri | 97 saf hesap, 77 annual üretim, 103 günlük üretim, 153 persistence, 55 tarihsel saklama, 64 günlük yönetim, 22 worker ve 49 annual yönetim kontrolüyle birlikte bütün backend/API paketi geçti |
| Gerçek DB'nin korunması | 32 NBA ve 22 ML tablosunun bütün satır fingerprint'leri ve EF migration geçmişi değişmedi; günlük durum sayısı 0 kaldı; izole test DB'leri kaldırıldı |

Çalıştırılan komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Hizmet testleri gerçek `CardInputReader`, store, PostgreSQL guard'ları ve transaction'ları kullanır; manifest attestation'ı sentetiktir. Saklanmış HTML/kapanış doğrulaması mevcut manifest builder ve backend testlerinin kapsamında kalır. Yeni hizmet gerçek sezon üzerinde çalıştırılmadığı için gerçek sezon capture süresi/depolama sonucu ölçülmedi. Performans/depolama kazancı için sayısal iddia bu görevlerin sonucu değildir; haftalık ve aylık pilotlar checklist'in 18–19. görevleridir.
