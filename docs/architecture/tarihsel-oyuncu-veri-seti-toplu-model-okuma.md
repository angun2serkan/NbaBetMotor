# Tarihsel oyuncu veri seti: toplu model okuma yolu

Tarih: 31 Ekim 2026

Durum: 12. görev tamamlandı. 2.213 izole okuma kontrolü ve bütün backend/API paketi geçti. Derleme 0 uyarı/0 hata; EF model uyumlu. Yeni migration veya gerçek üretim yok; gerçek 32 NBA + 22 ML tablosunun satırları ve migration geçmişi korundu.

13. görevde bu okuyucuyu ve metadata sorgularını kullanan [salt okunur tarihsel API'ler](tarihsel-oyuncu-veri-seti-salt-okunur-api.md) eklendi. Bu belgedeki test sayıları 12. görevin teslim kanıtıdır; güncel ilerleme [checklist'tedir](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md).

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 12. görevinin geliştirme mantığını açıklar. Kaynağın dondurulması [kaynak hizmetleri](tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md), oyuncu-gün sonuçlarının hazırlanması [hesaplama ve saklama](tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md), setin kullanılabilir sürüm haline gelmesi [atomik yayın](tarihsel-oyuncu-veri-seti-atomik-yayin.md) belgesindedir.

Bu aşama, yayımlanmış bir setin hazır sayısal oyuncu-gün sonuçlarını model hazırlama koduna sınırlı partiler halinde sunar. Model geliştirilmeden önce hesaplanan sezon/5/10/20 pencereleri tekrar hesaplanmaz. Okuma yeni kaynak, iş, oyuncu durumu veya yayın oluşturmaz. Tarihsel API/UI, model eğitimi, hedef maç örneklerinin kurulması ve gerçek sezon üretimi sonraki görevlerdir.

## 1. Kullanım amacı

Örneğin bir model denemesi şu seçimi yapabilir:

```text
DatasetId = seçilmiş 2023–2024 yayını
FromDate = 2024-01-01
ToDate = 2024-01-31
PlayerIds = bütün oyuncular veya seçili canonical kimlikler
```

Servis, o aralıktaki saklanmış oyuncu-gün kayıtlarını `(AsOfDateExclusive, PlayerId)` sırasıyla getirir. Bir partide en fazla belirlenen sayıda oyuncu-gün ve bunların hazır pencere/yarı sonuçları bulunur. Sonraki parti, önceki yanıtın cursor'ı ile devam eder; aynı gün birden fazla partiye bölünebilir.

`PlayerDayId`, `DatasetId`, `PlayerId` ve `AsOfDateExclusive` birlikte model örneğinin geçmiş durumuna bağlanmak için kullanılabilir. Aynı günün birden fazla maçı, ilgili oyuncunun aynı gün başı durumuna bağlanabilir. Hedef maçın hangi frozen kaynak tarihine ait olduğunu belirleme, maç içi veriyi ekleme ve hedef değişkeni kurma bu okuma portunun dışındadır.

## 2. Application sözleşmesi

[`HistoricalModelReadContracts.cs`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalModelReadContracts.cs), `IHistoricalModelReader.ReadAsync(request, cancellationToken)` portunu ve değişmez yanıt tiplerini tanımlar. Okuma sözleşmesinin sürümü `historical-model-read-v1` olur; saklanan hesap profilinin sürümüyle aynı kavram değildir.

Infrastructure uygulaması [`HistoricalModelReader.cs`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalModelReader.cs), tipli sonuç eşlemesi [`HistoricalModelReader.Projection.cs`](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalModelReader.Projection.cs) içindedir. Port DI üzerinden scoped kaydedilir.

### 2.1 İstek

| Alan | Anlam / sınır |
| --- | --- |
| `DatasetId` | Pozitif, belirli bir yayımlanmış set kimliği; latest veya otomatik sezon seçimi yapılmaz |
| `FromDate`, `ToDate` | Saklanmış gün kesimlerini kapsayıcı tarih aralığı; başlangıç bitişten sonra olamaz, aralık dataset sınırlarının içinde kalır |
| `PlayerIds` | `null` bütün oyuncular; verilirse boş olamaz, en fazla 500 girdi ve yalnız pozitif canonical kimlikler. Tekrarlar kaldırılır, kimlikler sıralanır |
| `BatchSize` | Varsayılan 100; 1–250 oyuncu-gün. Pencere veya yarı sayısı değil, ana kayıt sayısıdır |
| `After` | Önceki yanıtın devam cursor'ı; ilk istekte `null` |
| `ExpectedManifestHash` | İsteğe bağlı, beklenen yayının 64 karakterlik küçük harfli hex hash'i; farklı yayın kabul edilmez |

Tarih filtresi `FromDate <= AsOfDateExclusive <= ToDate` olur. Bu alanın kapsayıcı filtrelenmesi, geçmiş gözlemlerin `<D` kuralını değiştirmez. İstenen tarih aralığında maç günü veya oyuncu kaydı yoksa boş parti ve `NextCursor=null` döner; eksik satır için sıfır özellik üretilmez. Dataset sınırlarının dışına taşan istek sessizce daraltılmaz.

### 2.2 Yanıt

`HistoricalModelBatch`, okuma sözleşmesi sürümünü, `HistoricalModelDataset` başlığını, istenen tarih aralığını, `Items` listesini ve varsa `NextCursor` değerini taşır.

Başlıkta aşağıdaki sabit bağımlılıklar bulunur:

- Dataset kimliği, dataset hash'i, manifest hash'i, yayın zamanı ve tam yayın sahibi iş kimliği.
- Sezon, dataset tarih kapsamı, beklenen gün/oyuncu-gün sayıları ve saklama sözleşmesi sürümü.
- Sealed hedef sezon kaynağı, snapshot kimliği ve source hash'i.
- Seçili önceki sezon annual yayın kimliği ve manifest hash'i.
- Günlük profil kimliği/hash'i, profil sürümü, hesaplayıcı sürümü ve sayısal sözleşme sürümü.

Bu başlıklar tekrarlanabilir okumanın ve işletim kapsamının kanıtıdır; modelin sayısal özellik vektörüne eklenmez. Özellikle dataset'in sezon tarih aralığı, `ExpectedDayCount` ve `ExpectedPlayerDayCount` bütün frozen sezon/aralık kataloğunu tanımlar ve analiz gününden sonraki kapsamı da içerebilir. Bunlar oyuncunun `D` gününde bilinen geçmişi değildir. Tarihsel oyuncu özellikleri `Items` içindeki saklanmış prefix pencerelerinden seçilir; bütün yanıt otomatik olarak tek özellik satırına düzleştirilmez. Her parti aynı dataset/manifest bağını taşır; tüketici sonradan oluşturulan başka bir sezon sürümüne kendiliğinden geçmez.

## 3. Sunulan oyuncu özellikleri

`HistoricalModelPlayerDay`, kalıcı `PlayerDayId` ile birlikte oyuncu/tarih, kişisel nullable `AnnualCardId`, referans durumu/yılı, durum ve kalite alanlarını sunar. `InputHash`, `ResultHash` ve hesap zamanı kaynak bağını korur. Dahil/dışlanmış oyuncu gözlemi sayıları, son roster gözleminden ve son doğrulanmış katılımdan geçen gün sayıları ayrıca taşınır. Takım dönemleri ve sorunlar mevcut sınırlı açıklama metadata'sından okunur.

`PlayerDayId`, teknik hesap zamanı ve hash'ler eşleme/audit alanlarıdır; oyuncunun geçmiş performans özelliği değildir. Model tüketicisi sayısal özelliklerini açıkça seçecek, bütün DTO'yu otomatik özellik vektörüne dönüştürmeyecektir.

| Grup | Sunulan değerler |
| --- | --- |
| Pencere | `0=season-to-date`, `5`, `10`, `20`; yarı ömür, roster/oynanan/bilinen katılım sayıları, gözlem tarihleri |
| Global oranlar | Katılım, ilk beş sıklığı, H2 süre payı |
| Her pencerenin yarıları | Ayrı H1 ve H2 özetleri |
| Metrikler | Mevcut 20 metrik: saniye/dakika, FG/2P/3P/FT isabet-denemeleri, ribaundlar, asist, top çalma, blok, top kaybı, faul, sayı ve roster dakika |
| Atışlar | `ft`, `fg2`, `fg3`: ham/ağırlıklı oran, dengelenmiş değer, annual oran, yalnız annual bayrağı, eksiklik nedeni, 20 denemelik başlangıç desteği |
| Yardımcı oranlar | `fg2AttemptShare`, `fg3AttemptShare`, `ftAttemptRatio`, `efg`, `astTov`, `courtTimeShare`, `teamFgaShare`, `teamFtaShare`, `teamFg3aShare` |

Mevcut `CardMetricSummary`, `CardRatioSummary`, `CardShootingSummary` ve `CardScopeSummary` tipleri yeniden kullanılır. Toplam/maç başı, ağırlıklı değerler ve geçerli/eksik gözlem desteği birlikte korunur. Sayısal kolonlar `decimal?` olarak okunur; yuvarlama, ölçek daraltma, null değerini sıfıra çevirme veya yeni isabet dengelemesi yapılmaz. Özellikle hazır `minutesPlayed` sonucu aynen okunur; saniye toplamından tekrar türetilmez.

Sezon penceresinin `PlayedGameIds` ve `RosterGameIds` alanları **null** kalır: bu uzun listeler depolamada da her güne kopyalanmamıştır. Null, boş geçmiş iddiası değildir; sayımlar ve tarihler hazır kolonlardadır. Yakın 5/10/20 pencerelerinin ayrı roster ve oynanan maç listeleri mevcut sınırlı dizilerden döner. Sezonun bütün ham geçmişi bu listeleri doldurmak için yeniden okunmaz.

Bu port pencere farklarını yeniden üretmez. Kısa ve uzun pencerenin hazır değerleri birlikte sunulur; rol/form karşılaştırmaları bu değerlerden sonraki tüketici projeksiyonlarında kurulabilir. Infrastructure içinde ikinci bir hesaplama veya fark formülü ailesi eklenmez. Yaş, per-36 ve yeni bir birleşik güç puanı eklenmez.

## 4. Yayımlanmış seti dar doğrulama

Her parti, seçilmiş dataset için yayımlanmış başlığı ve bu yayınla tam eşleşen `succeeded` sahibi doğrular. Kaynak/ref/profil bağları ve sözleşme sürümleri başlıkla birlikte okunur. `building/failed` set, eksik yayın kanıtı veya başarılı yayın sahibi olmayan eski unbound sentetik set model okumasına kabul edilmez.

Desteklenen saklama sözleşmesi `historical-player-day-v1`, sayısal sözleşme `decimal-mathpow-v1` olur. Profil türü `daily`, referans ise önceki sezonun tam ve yayımlanmış `annual` sürümü olmalıdır. Saklanmış profil/hesaplayıcı sürümleri yanıt başlığında aynen korunur; hazır sayısal sonuçları okumak için bugün kullanılan statik profil sürümüne eşit olmaları zorlanmaz. Böylece okuma, hesaplayıcının yeni sürümünü çalıştırarak eski yayını yeniden yorumlamaz.

Burada her parti için `IHistoricalDatasetPublicationService.GetAsync` çağrılmaz. O servis bütün yayın manifest'ini dar oyuncu metadata'sından tekrar kurarak doğrular; model okumada bunu her sayfada yapmak bütün sezonu tekrar taratır. Yayının tam kapsamı 11. görevde doğrulanmıştır; ready alt sonuçlar ve published başlıklar mevcut DB guard'larıyla değişmezdir. Okuma bu yayın kanıtı ve kalıcı değişmezlik sınırını kullanır.

Model okuyucu manifest'i bütün sezondan yeniden hesaplamaz ve her sayısal kolon üzerinden `ResultHash` üretmez. Bu, SQL korumaları devre dışı bırakılarak değiştirilen veriyi denetleyen bir audit aracı değildir. Saklanan sayılarla hesap sonucu eşitliği hesap/saklama doğrulamalarında, okuma projeksiyonunun eşitliği bu teslimin testlerinde sınanır.

## 5. Sınırlı ve tutarlı sorgu akışı

Her `ReadAsync` kendi `REPEATABLE READ` transaction'ını açıp `READ ONLY` yapar. Açık bir dış transaction altında çağrı reddedilir; okuyucu kendi tutarlı görünümünü kurar ve tamamlar. Başlık, oyuncu-gün sayfası ve sayısal alt sonuçlar aynı görünümden okunur. EF sorguları `AsNoTracking` kullanır; tüketiciye EF entity'si veya izlenen değiştirilebilir domain nesnesi verilmez. Takım dönemlerinin içindeki takım-sezon listeleri dahil dönen koleksiyonlar salt okunur kopyalardır.

Akış:

1. İstek sınırları ve oyuncu filtresi doğrulanır/normalize edilir.
2. Dataset ve yayın bağımlılıklarının dar başlığı okunur; yayın kabulü ve varsa beklenen hash doğrulanır.
3. Cursor varsa sürüm, dataset/manifest, filtre kapsamı, tarih/oyuncu konumu ve gerçek anchor kaydı doğrulanır.
4. Oyuncu-gün metadata'sı tarih/oyuncu sırasıyla `BatchSize + 1` sınırıyla okunur. Fazladan kayıt yalnız devam olduğunu belirlemek içindir.
5. Döndürülecek oyuncu-gün kimlikleri için bütün pencere kayıtları tek toplu sorguda, bütün yarı kayıtları ikinci toplu sorguda okunur.
6. Dört pencere ve her birinin iki yarısı değişmez DTO'lara projekte edilir; varsa devam cursor'ı son döndürülen kayıt üzerinden kurulur.
7. Salt okunur transaction tamamlanır; hata/iptalde eksik parti döndürülmez.

Her oyuncu için ayrı DB sorgusu çalışmaz. Pencere ve yarıları tek büyük çoklayan join'e eklemek yerine iki sınırlı alt sorgu kullanılır; böylece bir oyuncunun dört penceresi sekiz yarıyla gereksiz çarpılmaz. `COUNT(*)`, offset/`Skip`, bütün sezonu belleğe alma veya her parti için hesaplayıcı çalıştırma gerekmez. Oyuncu-gün bulunmayan partide alt sayısal sorgulara ihtiyaç yoktur.

Mevcut uygulamada dolu ilk parti dört veri sorgusu kullanır: başlık, sınırlı oyuncu-günler, pencereler ve yarılar. Geçerli cursor ile devamda gerçek anchor kontrolü için bir veri sorgusu eklenir. Boş partide yalnız başlık ve oyuncu-gün sorguları gerekir; cursor varsa anchor kontrolü yine yapılır. `SET TRANSACTION READ ONLY` komutu bu veri sorgularından ayrıdır. Sorgu adedi parti içindeki oyuncu sayısıyla artmaz; sayısal satır hacmi en fazla `BatchSize × 4` pencere ve `BatchSize × 8` yarıdır.

Mevcut indeksler bu yolu karşılar:

| İndeks / anahtar | Kullanım |
| --- | --- |
| `(dataset_id, as_of_date_exclusive, player_id)` unique | Tarih filtresi, kararlı sıralama ve tam cursor konumu |
| `(player_id, dataset_id, as_of_date_exclusive)` | Seçili oyuncuların tarih kapsamı |
| Pencere PK `(player_day_id, window_size)` | Sayfadaki ID'lerin dört penceresini toplu okuma |
| Yarı PK `(player_day_id, window_size, scope)` | Sayfadaki ID'lerin sekiz H1/H2 satırını toplu okuma |

Bu teslim için yeni tablo, indeks veya migration tasarlanmamıştır. Parti sınırı aynı çağrıdaki oyuncu-gün ve sayısal alt satır adetlerini sınırlar. Bu bir ölçülmüş byte, bellek veya süre garantisi değildir; açıklama metadata'sının büyüklüğü de toplam yanıt hacmini etkiler. Tam sezon sorgu süresi, byte ve bellek ölçümleri 18–19. görevlerin pilotlarında ayrıca belirlenecektir.

## 6. Devam cursor'ı ve tekrar üretilebilirlik

`HistoricalModelReadCursor` şu alanları içerir: `ReadContractVersion`, `DatasetId`, `ManifestHash`, `SelectionHash`, `AsOfDateExclusive`, `PlayerId`.

`SelectionHash`, normalize tarih ve oyuncu filtresinin kimliğidir. Aynı oyuncu listesinin farklı sırası veya tekrar eden kimlikleri aynı seçimi temsil eder. Parti boyutu seçimin parçası değildir; tüketici aynı devam noktasından daha küçük/büyük geçerli parti boyutuyla ilerleyebilir.

Cursor konumundan sonraki kayıt koşulu:

```text
AsOfDateExclusive > cursor.AsOfDateExclusive
veya
(AsOfDateExclusive = cursor.AsOfDateExclusive ve PlayerId > cursor.PlayerId)
```

Yalnız tarih saklanması, bir gün parti ortasında bölündüğünde oyuncu atlamaya neden olurdu; iki alan birlikte kullanılır. Cursor aynı dataset ve manifest'te, aynı filtreye ait gerçek bir oyuncu-gün konumuna bağlanır. Başka dataset, başka tarih aralığı, başka oyuncu filtresi, eski/bilinmeyen okuma sürümü veya değişmiş hash ile devam kabul edilmez.

Bu cursor Application portunun devam verisidir; API taşıma biçimi sonraki API görevlerinde belirlenecektir. Aynı istek/cursor'ın tekrarı yeni veri üretmez ve aynı immutable yayından aynı kayıtları döndürür.

## 7. Tarihsel özellik ile hedef maçın sınırı

Bir `D` gününün kaydı yalnız `GameDate < D` gözlemleriyle zaten hazırlanmıştır. Okuyucu `D` gününün H1 sonucunu, maç sonu katılımını veya H2 hedefini bu geçmişe eklemez. Yanıttaki H1 ve H2 alanları **önceki maçların yarı özetleridir**.

İleride model örneği üç ayrı katmanı bağlayacaktır:

```text
Seçili annual sabit kart bağı
+ DatasetId / PlayerId / D tarihli hazır geçmiş durumu
+ Analiz edilen maçın devrede bilinen H1 verileri
→ Ayrı saklanan H2 hedefiyle eğitim veya değerlendirme
```

Son iki katmanın kurulması bu okuma portunun kapsamında değildir. Source sürümünde bütün sezonun bulunması, tüketiciye gelecekteki maç verilerinin özellik olarak açıldığı anlamına gelmez. Güncel canonical kadro, bugünkü takım ilişkisi, latest annual kart veya sonradan düzelen maç tarihi üzerinden fallback yapılmaz.

Oyuncu seçili annual yayında yoksa `AnnualCardId=null` ve eksik referans durumu korunur. Oyuncu henüz `D` gününden önce gözlenmediyse o gün için satır bulunmayabilir; sonraki günün kaydı geçmişe taşınmaz. `empty_current_season`, `no_played_games`, `no_usable_history` ve `ready` oyuncu durumları ayrı kalır. Dataset'in yayımlanmış olması, bütün oyuncuların geçmişinin dolu veya bütün metriklerinin biliniyor olduğu anlamına gelmez.

## 8. Doğrulama kaydı

31 Ekim 2026'da [`HistoricalModelReadVerification`](../../tests/NbaBetMotor.Scraping.Verification/HistoricalModelReadVerification.cs) grubundaki **2.213 izole PostgreSQL kontrolü** geçti. Fixture gerçek migration, frozen kaynak hizmeti, hazırlama kuyruğu/hesap işlemcisi ve atomik yayın servisiyle kurulmuştur. Testler kullanıcının gerçek veri setlerini okumaya/üretmeye ihtiyaç duymaz; test DB'si sonunda kaldırılır.

| Alan | Doğrulanan sonuç |
| --- | --- |
| Sayısal eşitlik | Beş günün 15 oyuncu-gün kaydındaki dört pencere, H1/H2, 20 metrik/3 atış/9 oran ve bütün destek alanları aynı frozen girdinin saf hesap sonucuyla birebir eşleşti; decimal toleransı veya yuvarlama kullanılmadı |
| Geçmiş ve kalite | İlk gün boş geçmiş, dışlama nedeniyle kullanılamayan geçmiş, eksik kişisel annual, null/gerçek sıfır ve gelecekte görülen oyuncunun erken günde bulunmaması korundu |
| Kimlik ve sürüm | Dataset, manifest, kaynak/snapshot, exact önceki yayın, profil/hesaplayıcı/sayısal sürüm, yayın sahibi ve yayın zamanı doğru kaldı |
| Kronolojik partiler | 1/2 kayıtlık değişen partiler aynı günü bölerek ilerledi; bütün oyuncu-günler aynı sırada, atlama/çoğalma olmadan toplu okumayla eşleşti |
| Filtre/cursor | Oyuncu sırası ve tekrarları aynı seçime normalize edildi. Başka dataset, manifest, tarih/oyuncu filtresi veya sürüm cursor'ı reddedildi. Olmayan anchor için EXISTS kontrolü yapıldı ve oyuncu sayfasına geçilmedi |
| Yayın kabulü ve sınırlar | Prepared set, başarılı sahibi olmayan legacy unbound yayın, bilinmeyen set, hatalı kapsam/boyut/oyuncu/hash istekleri reddedildi; eşleşmeyen seçim boş kaldı |
| Gerçek SQL davranışı | Command interceptor ve doğrudan PostgreSQL kontrollerinde `transaction_read_only=on`, izolasyon `repeatable read` görüldü. Dolu ilk parti 4, devamı 5, boş parti 2 veri sorgusu kullandı; oyuncu sayısıyla sorgu adedi artmadı |
| Sınırlı okuma | Sayısal sorgular yalnız döndürülen oyuncu-gün ID dizisine bağlı kaldı. Raw/canonical kaynak, sezonun bütün oyuncu metadata'sı, latest head veya tam yayın manifest'i okumaları yapılmadı |
| Çıktı ve EF | NoTracking korundu; pencere/yarı/metrik sözlükleri, listeler ve takım dönemlerinin iç kimlik listeleri değiştirilemedi |
| İptal ve tekrar | Önceden iptal edilen çağrı reddedildi. Başlık ve oyuncu metadata'sı okunduktan sonra, pencere SQL'i gönderilmeden interceptor üzerinden token iptal edildi; transaction kapandı. Aynı DbContext sonraki çağrıda aynı partiyi başarıyla döndürdü |
| Frozen replay | Daha yeni farklı kapsamlı yayın, canonical tarih/review düzeltmesi ve yeni DI provider sonrası seçili eski set aynı yanıtı verdi |
| Veri korunumu | Okumalar, reddedilen çağrılar, iptal ve replay öncesi/sonrası izole DB'nin tam satır fingerprint'i aynı kaldı |

İptal testi, sunucuda uzun süren bir SQL sorgusuna `pg_sleep` ile müdahale edildiği iddiası değildir; çalışmakta olan okuma metodunun sayfadan sayısal alt sorguya geçişinde iptal ve transaction temizliğini sınar. Boş/dolu SQL adetlerine transaction başlatma/commit ve `SET TRANSACTION READ ONLY` komutu dahil değildir; bunlar veri sorgularından ayrı işlem komutlarıdır.

Derleme **0 uyarı / 0 hata** ile tamamlandı; EF modelinde bekleyen değişiklik yok. Komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Tam backend/API paketi son kodla geçti. Yeni 2.213 okuma kontrolüyle birlikte mevcut 97 saf kart, 478 timeline, 77 annual üretim, 103 daily üretim, 153 persistence, 55 tarihsel storage, 41 kaynak, 2.140 oyuncu-gün, 78 kuyruk, 48 runtime, 16 tarihsel host, 60 yayın, 64 günlük yönetim, 22 günlük worker ve 49 annual yönetim kontrolü başarılıdır. Parser/source/workflow, veri inceleme, sorgu/API ve gerçek API entry-point/Swagger/health kontrolleri de geçti. Geçici test DB'leri kaldırıldı.

Doğrulama sarmalayıcısı gerçek **32 NBA + 22 ML tablosunun bütün satır fingerprint'lerini ve EF migration geçmişini önce/sonra karşılaştırdı; hepsi aynı kaldı**. Gerçek günlük durum sayısı 0 olarak korundu. Yeni migration hazırlanmadı/uygulanmadı ve gerçek tarihsel kaynak, dataset, job, oyuncu-gün veya yayın üretimi başlatılmadı. UI dosyaları değiştirilmedi.

12. görev checklist'te tamamlandı; sonraki [salt okunur API teslimi](tarihsel-oyuncu-veri-seti-salt-okunur-api.md) de hazırdır. Güncel sıradaki görev [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir. Model eğitimi, hedef maçın girdi/hedef bağlantıları, gerçek sezon üretimi ve tam sezon performans pilotları bu teslimin kapsamında değildir.
