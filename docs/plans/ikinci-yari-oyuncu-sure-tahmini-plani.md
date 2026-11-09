# İkinci yarı oyuncu süre tahmini — geliştirme planı

Tarih: 9 Kasım 2026 · Durum: Planlandı

Bu belge, [oyuncu kartları ve devre arası modelleme planındaki](oyuncu-kartlari-ve-devre-arasi-modelleme-plani.md) Model 1'in uygulama sırasını belirler. İlk teslim, devre arasında her oyuncunun Q3+Q4 süresini tahmin eden ve geçmiş normal sezon maçlarını UI'dan tek tek incelemeye açan bir sistemdir. Başarı, aynı maçlarda basit referanslara karşı ölçülür. Atış, skor ve uzatma tahmini ayrı işlerdir.

**Başlangıç kararı:** Önce sızıntısız maç replay'ini ve basit referansları çalıştır. Ardından kart ve kadro bilgilerinin bu referanslara ne kadar katkı verdiğini ölç. Eğitim ve ayar döngüsü, ilk denemeden itibaren UI'da kayıtlı ve tekrarlanabilir olsun.

## 1. Tahmin sözleşmesi

- Bir satır `(GameId, TeamSeasonId, PlayerId)` anahtarını taşır. Hedef `H2Seconds = Q3.seconds_played + Q4.seconds_played`. Uzatmaya giden maçın Q3+Q4'ü geçerlidir; uzatma süreleri ve `scope_no=0` çıkarımı kullanılmaz. [NBA süre ve saha kadrosu kuralları](https://official.nba.com/rule-no-5-scoring-and-timing/), [oyuncu ve yedek kuralları](https://official.nba.com/rule-no-3-players-substitutes-and-coaches/).
- Saklama ve hesap saniye, UI gösterimi dakikadır. Her takımın nokta tahmini ve her ortak senaryosu **7.200 saniye (120 oyuncu-dakika)** paylaşır. Oyuncu başına sınır **0–1.440 saniye (24 dakika)**. Kaynak hedeflerindeki yuvarlama sapması ayrıca ölçülür; bütçeyi tutturmak için gerçekleşen süreler değiştirilmez.
- Devrede uygun olduğu bilinen veya aday sayılan ama H1'de hiç oynamamış yedekler de tahmin alır. Her aday için beklenen süre, `P(kayıtlı H2 süresi = 0)` ve kalibrasyon aşamasından sonra P10/P50/P90 ile ortak takım senaryoları gösterilir. `0:00` kaydı, oyuncunun oyuna girmediğini tek başına kanıtlamaz; katılım ayrı alandır.
- Her seçili sezon maçı listede kalır. Tahmin durumu (`model`, `referans`, `atlandı`, `hata`) ve etiket durumu (`geçerli`, `eksik`, `inceleme dışı`) ayrıdır. Skorlanamayan maçın neden kodu görünür. Veri yetersizse model tahmini uydurulmaz.

## 2. Mevcut altyapı ve ilk envanter

| Girdi | Depodaki dayanak | İlk iş |
| --- | --- | --- |
| Q1/Q2 özellikleri ve Q3/Q4 hedefi | [DB şeması](../../../database/tables.sql): `game_scopes`, `player_box_scores`, `team_box_scores`, `line_scores`, `box_score_coverage`; [kart girdi okuyucusu](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardInputReader.cs) | Takım × çeyrek × alan kapsamını, süre birimini, katılımı, review durumunu ve ham süre toplamı farkını say. Line score'un varlığı oyuncu box-score kapsamı değildir. |
| Maç öncesi oyuncu kartı | [`IHistoricalModelReader`](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalModelReadContracts.cs): yayımlanmış seti ID ve manifest ile toplu okur; gün D için `GameDate < D`, sezon/5/10/20 pencereleri ve sabit önceki sezon referansı | Her sezon için `published` durumunu, sahibi olan işi, profil ve manifesti, gün kapsamını doğrula. Model okuyucusunun üst bilgisi ve audit alanları özellik listesine girmez. Eksik oyuncu kartı `missing` olarak kalır. |
| Takım, maç kadrosu ve depth chart | [Depth chart planı](depth-chart-gelistirme-plani.md), [DB görünümleri](../../../database/views.sql) | `season_summary` farklı kadro dönemlerini birleştirir. Son alınan chart veya UI yerleşimi geçmişe uygulanamaz. Çeyrek görünümleri maç sonu `game_players` kadrosunu taşıyabildiği için H1 görünümünde satır bulunması tek başına devrede bilinen oyuncu kanıtı değildir. |
| Zamanı gözlenmiş devre snapshot'ı | [`HalftimeObservation`](../../src/NbaBetMotor.Domain/Entities/HalftimeObservation.cs), [NBA devre parser'ı](../../src/NbaBetMotor.Infrastructure/Scraping/Nba/NbaHalftimePageParser.cs) | Devrede kaydedilmiş gerçek gözlemi varsa kaynak, saat, Q2 sonu ve oyuncu istatistiği kapsamıyla doğrula. İlk yarı istatistikleri tam olsa bile yedek listesinin tam olduğunu varsayma. |

**9 Kasım 2026, yerel API ve PostgreSQL salt okunur envanteri:**

| Sezon | Final normal sezon maçı | Açık review dışı bırakılan | Q1–Q4 ilk oyuncu verisi kontrolünü geçen | Yayımlanmış tarihsel kart seti / önceki annual yayın |
| --- | ---: | ---: | ---: | --- |
| 2022–23 | 1.230 | 1 | 1.229 | Yok; ısınma ve önceki sezon referansı |
| 2023–24 | 1.230 | 6 | 1.224 | `#1` / `#1` · `daily-state-v2` |
| 2024–25 | 1.230 | 3 | 1.227 | `#3` / `#2` · `daily-state-v3` |
| 2025–26 | 1.230 | 7 | 1.221 | `#4` / `#3` · `daily-state-v3` |

İlk kontrol, review dışındaki maçlarda iki takımın dört çeyreğinde `player_basic=available` aradı. Ham takım-çeyrek gruplarında katılımı belirsiz satır, oynayan oyuncuda eksik veya 720 saniyeyi aşan süre, ya da oynamayan oyuncuda pozitif süre bulunmamasını da kontrol etti. Bu sayı tam etiket veya kadro kabulü değildir. Q3/Q4 takım-çeyrek toplamları 3.600 saniyeden sapabiliyor; 2024–25'te Q3/Q4 ilk kontrolünden geçen maçlarda ölçülen en büyük mutlak sapma **279 saniye**. Küçük yuvarlama toleransını kaynağa göre belirle, büyük sapmaları nedenleriyle ayır; sapmayı otomatik olarak süre dağıtarak kapatma.

Tamamlanmış sezonların her birinde 30 takım depth chart'ı var; bunlar sonradan alınmış `season_summary`. Geçmiş maç için zamanlı kadro kanıtı sayılmaz. Yerel NBA devre gözlemlerinde istatistikli üç kayıt var; tamamlanmış geçmiş sezon maçlarıyla eşleşen kayıt bulunmadı. Tarihsel rekonstrüksiyon pilotu bu nedenle öncelikli; doğrulanmış replay kapsamı ancak zaman kanıtı olan kaynakla genişler.

Her koşuda seçilen setin manifestini sabitle; 2023–24 ve sonraki sezonlar arasında kart profili farkını raporla ve ortak alanların anlamını doğrula. Eşdeğer değilse ortak uyumlu profil kullan veya uyumlu özellik alt kümesine dön. Eksik set gerekirse mevcut **Oyuncu kartları → Tarihsel veri setleri** ekranından üretilir; `prepared` set eğitime alınmaz. [Aynı gün `Inactive` düzeltmesi](../architecture/gunluk-ve-tarihsel-ayni-gun-inactive.md) için eski v2 işe `retry` vermek yerine düzeltilmiş profille yeni üretim seçilir.

## 3. Replay: Maçtan önce ne biliniyordu?

Üç ayrı zaman sınırı tut:

| Sınır | Kullanım |
| --- | --- |
| **Kaynak maç günü D'nin başlangıcı** | İlk sürümde oyuncu kartları, geçmiş maç özetleri ve model eğitim kesimi. Yalnız `GameDate < D`; önceki maç bitmiş ve eğitim etiketi o kesimde kullanılabilir olmalı. Aynı günün erken maçı, geç maçın geçmişine girmez. Kaynak takvim günü kullanılır; TSİ gösterim içindir. |
| **Hedef maçın başlangıcı** | Maç öncesi kadro, aktiflik, takas, ilk beş ve depth chart bilgisi. O maç için geçerli ve başlangıçtan önce erişilebilir kaynak sürümü gerekir. Planlanan saat gerçek başlangıç kanıtı sayılmaz; güvenilir saat yoksa gün başı sınırına dön. |
| **Q2 sonu, Q3 başlamadan önce** | Hedef maçtan izin verilen tek yeni bilgi: Q1+Q2 süre, katılım, faul, skor/fark ve diğer doğrulanmış devre gözlemleri; varsa o ana kadar yayımlanmış durum değişikliği. Q3'ten, finalden ve sonradan girilen düzeltmelerden özellik alınmaz. |

Her girdi için olay/geçerlilik zamanı ile kaynağın erişilebilir olduğu zamanı ayır. Sonradan hesaplanan bir kartın hesaplanma tarihi tek başına sızıntı değildir: kartın her girdisinin kesimden önce erişilebilir olduğu kanıtlanabilmelidir. Hedef sezonun yıl sonu kartını, bugünün `latest` kaydını, hedef maçın maç sonu katılım durumunu, bütün sezonun maç/kadro sayısını ve gelecek kayıtlara göre hazırlanmış sıralamaları özellik olarak alma. Üst plandaki karar gereği yaş ve doğum tarihi de model girdisi değildir. `source_snapshot_id`, sürüm, zaman kanıtı ve `input_hash` iz sürmek içindir.

İki replay kalitesi ayrı raporlanır:

1. **Zamanı doğrulanmış:** Önceki geçmiş ve hedef maçın H1 girdileri için devreye kadar erişilebilir sürüm kanıtlanır. Gerekli kanıt eksikse bu maç bu koşuda skora girmez; listede neden görünür.
2. **Tarihsel rekonstrüksiyon:** Arşivdeki Q1/Q2’den devre durumu kurulur. Adaylar için maç sonu katılımından bağımsız aktif kadro üyeliği kullanılabilir. Geçmiş kartlar yalnız önceki tarihlerin olaylarıyla kurulur. Arşiv sonradan düzeltilmiş olabilir ve eski yayın/etiket erişim anları bilinmeyebilir. Bu mod yararlı bir geliştirme ölçümüdür; devrede birebir neyin bilindiğini kanıtlamaz ve doğrulanmış sonuçlarla tek skor halinde birleştirilmez.

**Aday kadroyu etiketleri açmadan dondur.** Öncelik maç için zamanlı aktif liste + H1 katılım kanıtı. Arşiv box-score’u maç kadrosunu ve çeyrek katılımını ayrı gösterir. Aktif kadro üyeliği maçta sonradan kimin oynadığından bağımsız belirlenebiliyorsa arşiv kadrosundaki oyuncu kimliklerini aday olarak kullan ve kaynağı belirt. O maçın final `played`/DNP ayrımı veya Q3/Q4 verisi aday seçimine girmez. Üyelik kanıtı yetersizse o güne kadar bilinen takım üyeleri, yakın dönem kadroları, zamanlı işlem kayıtları ve H1 katılımından aday üret, `inferred` olarak işaretle. Tarihli depth chart varsa rol sinyali olabilir; tek başına aktiflik kanıtı sayılmaz. Yeni oyuncu H1'de görülüyorsa kartı olmasa da adaydır; rol/takım/lig önbilgisiyle tahmin alabilir. Pozisyonu bilinmeyen oyuncuya yapay pozisyon atama. Resmen oynayamayacağı doğrulanmış oyuncuya sıfır ver; statüsü belirsiz yedeği silme. Faul sayısını kural istisnaları nedeniyle tek başına kesin dışlama olarak kullanma. Aday havuzu uygulanabilir bir takım süre dağılımı sağlayamıyorsa nedeni kaydet; gerçekleşen oyuncularla havuzu tamamlama.

**H1 satırının varlığını özellik yapma.** [Tarihsel ayrıştırıcı](../../src/NbaBetMotor.Infrastructure/Scraping/Parsing/BoxScoreHtmlParser.cs), maç sonunda `played` görünen oyuncu için H1'de oynamadığı çeyreğe `participated=false` satırı yazabilir; final DNP'de aynı satır olmayabilir. Dolayısıyla arşiv H1'de yalnız gerçek katılım (`participated=true`, `0:00` dahil) oyuncu kanıtıdır. Önceden dondurulmuş adayların kalanını, H1 kapsamı tamsa aynı şekilde `H1 görünmedi`, kapsam eksikse `bilinmiyor` olarak kodla. İlk beş bilgisini ancak maç önü, devre veya doğrulanmış Q1 kanıtıyla kullan. Çeyrek bazlı özellikler ileride canlı kullanılacaksa canlı kaynağın aynı ayrıntıyı verdiğini kontrol et.

**Etiketi ayrı kanaldan üret.** Q3/Q4'ü kapsam ve `participated_in_scope` kanıtıyla birleştir. Açıkça katılmadığı bilinen çeyrek 0 katkı; açık katılım ve `0:00` kayıtlı 0 katkı; kapsam/katılım/süre çözülmüyorsa `null`. Maç sonu DNP, çelişen katılım kanıtı olmadığında etiket kanalında sıfırı doğrulayabilir. Q3'teki bilinen süreyi, Q4 eksikken tam hedef diye yazma. Maç sonu kayıtları etiket/aday kapsamı denetiminde kullanılabilir. Mevcut [tam review dışlama politikasına](../architecture/tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md) uygun olarak ilgili review maçlarının istatistiği ve kimlikleri model girdilerine veya eğitim hedeflerine alınmaz. Bu maçlar kapsam tablosunda kalır. Zamanı doğrulanmış modda eğitim için kaynak ve review sürümünün kesimde erişilebilir olması gerekir. Sonradan oluşan review/etiket kararı tahmin satırını veya aday listesini geriye dönük değiştirmez.

## 4. Uygulama sırası ve teslim ölçütleri

| Adım | Yapılacak iş | Adım ne zaman biter? |
| --- | --- | --- |
| **1. Veri ön kontrolü** | Sonuç hesaplamadan seçili sezonlar için H1/H2, kart yayını, review, zamanlı kadro ve depth chart kapsamını ölç. İlk gün, sezon ortası, takas, H1'de oynamayıp H2'de giren yedek ve uzatma örnekleri seç. | Her sezon için maç toplamı, alan/kadro/zaman kanıtı kapsamı ve neden sayıları UI önizlemesinde görülebilir. Modelleme ve kilitli test için gerekli veri eksiği açıkça görünür. |
| **2. Maç örneği ve replay** | Feature allowlist, aday seçici ve ayrı truth okuyucu yaz. Tek maç replay'i ve kaynak günü sırasıyla toplu replay aynı girdiyi üretir. Tahmini etiketle eşleştirmeden önce sabitle. | Gelecek değişikliği testi, aynı gün sınırı, H1/H2 ayrımı ve tekrar çalıştırma kontrolleri geçer. Envanterdeki her maç bir sonuç veya gerekçe satırı alır. |
| **3. Referanslar ve ilk UI akışı** | B0: H1 süresini başlangıç al, uygun yedekler için küçük rol önbilgisi ekle. B1: yalnız geçmiş H2 rol/dakika ortalaması, küçük örneklemde takım/lig rol ortalamasına yaklaştır. B2: H1 ve B1'in doğrulamada seçilen ağırlıklı karışımı. Ortak dakika bütçesini hepsine uygula. | UI'dan ön kontrol → referans koşusu → maç/oyuncu ayrıntısı tamamlanır. En güçlü referans ve metrik eşikleri geliştirme döneminde kaydedilir. |
| **4. İlk öğrenen model** | Düzenlileştirilmiş regresyonla başla; karşılaştırma için sığ ağaç tabanlı model dene. Sırasıyla H1 → kart → kadro/rol → zamanlı depth chart ekle. İlk sette H1 dakika, faul, ilk beş, devre farkı; kartta geçmiş H2 dakika/pay, oynama sıklığı, trend, örneklem; kadroda güvenilir eksik oyuncular ve rol değişimi öne çıkar. | Her özellik grubunun etkisi aynı doğrulama maçlarında ölçülür. Daha karmaşık model ancak istikrarlı kazanım sağlıyorsa kalır. |
| **5. Süre bütçesi ve belirsizlik** | Ham süreleri uygun oyunculara `0–1.440` sınırı ve takım toplamı `7.200` ile kısıtlı projeksiyonla dağıt. Sıfır hata kaynağıysa iki aşamalı modeli dene: `P(H2Seconds > 0)` ve pozitif koşullu süre. Geçmiş doğrulama tahminlerinden ortak süre senaryoları ve aralıklar üret. | Son çıktılar ve senaryolar bütçeye uyar; sıfır olasılığı ile P10/P50/P90 son senaryolardan hesaplanır ve kalibrasyon son çıktıda ölçülür. |
| **6. Ayar ve kilitli test** | UI'dan bir koşuyu kopyala, ayarları değiştir, sınırlı taramayı yalnız geliştirme bölmelerinde çalıştır. Kapsam, hatalar ve referans farkını karşılaştır. Model/ayar, yeniden eğitim protokolü, metrik ve kabul eşiklerini kilitle. | Bir onaylanmış konfigürasyon kilitli sezonu maç maç tamamlar. Geçemezse referans kullanılır; yeni aday geliştirmeye döner ve bağımsız değerlendirme için yeni dönem ayrılır. |
| **7. Ölçek ve işletim** | Tek maç → bir hafta → bir ay → bir tam sezon → seçili bütün sezonlar. Süre, RAM, sorgu sayısı, kuyruk bekleme ve tekrar maliyeti ölç. Model/paket sürümlerini kayıt altına al. | Yenileme ve servis restart'ında ilerleme geri gelir; iptal/tekrar sağlamdır. Sonraki modellere yalnız maç öncesi/devre girdilerinden üretilmiş örnek dışı dakika senaryoları verilir. Canlı kullanım istenirse doğrulanmış devre snapshot'ıyla gölge çalışma ayrı kabul aşamasıdır. |

Projeksiyon, ham vektöre en yakın geçerli dakika dağılımını bulur; yuvarlama sonrası da takım toplamı korunur. Kesin uygunsuz oyuncuyu veya senaryoda sıfır seçilmiş oyuncuyu pozitif dakikaya yükseltme. Örneklenen aday kümesinde 7.200 saniye tahsis edilemiyorsa yeniden örnekle veya önceden belirlenmiş geçerli bir geri dönüş kullan. Oyuncu aralıkları marjinaldir; P10/P50/P90 sütunlarının ayrı ayrı 120'ye toplanması gerekmez. Senaryo aşamasında nokta tahmini senaryo ortalamasıdır ve takım bütçesine uyar. Bu tahsis, kısıtlı optimizasyon problemi olarak uygulanır (*Mathematics for Machine Learning*, §7.2–7.3).

## 5. Kronolojik eğitim, karşılaştırma ve kabul

**Önerilen ilk bölümleme, güncel kapsama bağlı:** 2022–23 önceki sezon kartı/ısınma; 2023–24 eğitim ve ilk replay; 2024–25 ileri doğru kayan doğrulama blokları; 2025–26 daha önce yöntem seçimi için kullanılmadıysa kilitli test. 2022–23 ve erken 2023–24 maçları da tek tek listelenir; yeterli geçmişi olmayan maçlar, geçerli H1/aday verisi varsa B0 gibi eğitimsiz referansla gösterilir veya `insufficient_history` olarak işaretlenir. Sonradan seçilen ayarla erken maç tekrarları bağımsız başarı kanıtı değildir.

Her maçın iki takımı ve bütün oyuncuları aynı bölmede kalır. İlk protokolde kilitli sezon boyunca model ve kalibrasyon sabit, kartlar gün gün ilerler. Haftalık/aylık yeniden eğitim ayrı bir protokol olarak UI'dan önceden seçilebilir; her fit yalnız kendi kesiminden önce bitmiş ve kullanılabilir etiketleri görür. İmputasyon, ölçekleme, kategori kodlama, önbilgi ve kalibrasyon geçmiş eğitim/iç doğrulama bloklarında öğrenilir. Parametre araması kilitli test skoruna erişmez. Bir dönem görülüp yöntem ayarlanırsa o dönem artık geliştirme verisidir. [Kayan tahmin başlangıcıyla değerlendirme](https://otexts.com/fpp3/toolbox.html#time-series-cross-validation) ve [önişlemede veri sızıntısını önleme](https://scikit-learn.org/stable/common_pitfalls.html#data-leakage).

| Ölçüm | Kullanım |
| --- | --- |
| **Ana ölçüt: oyuncu başına MAE (dakika)** | Aynı maçlar, adaylar ve truth sürümünde güçlü referansla eşleştirilmiş fark. Maç başına ortalama hatayı da göster. UI'da ±2 dk içindeki tahmin oranı, yanlılık ve büyük hatalar için P90 mutlak hata ekle. |
| **Kadro ve kapsam** | Bütün maçlar → tahmin üretilen → skora uygun. Ayrıca aday dışında kalmış gerçek H2 oyuncu sayısı ve H2 saniyesi. Uçtan uca denetimde, aday dışı gerçek oyuncuya 0 tahmin varsayımıyla hatayı ayrıca ölç; bu oyuncuyu sonradan modelin tahmin listesine ekleme. Doğrulanmış/türetilmiş aday ve replay kalitesi ayrı gösterilir. |
| **Olasılık ve aralık** | Kayıtlı sıfır süre için Brier ve güvenilirlik grafiği; P10–P90 için kapsama ve aralık genişliği. Nokta tahmini ve aralıklar için projeksiyon öncesi/sonrası farkı ölç. |
| **Sorun dilimleri** | İlk beş/yedek, H1 süresi 0, az geçmiş/çaylak/yeni takım, devre farkı, faul yükü, kadro kaynağı ve sezon. Oyuncu/maç sayısını her dilimde yaz. Gerçek H2'de süre alanlar ayrı teşhis dilimidir; özellik veya maç seçimi değildir. |

**Kabul kuralı:** Sızıntı testleri ve bütün geçerli tahminlerde süre sınırları zorunlu. Tahmin kapsamı ve adayda yakalanan H2 dakika payı için alt sınır, ana MAE iyileşmesi için asgari fark, önemli dilimlerde kabul edilen kötüleşme ve aralık hedefleri; referanslar görüldükten sonra, model seçimi ve kilitli testten önce UI'da sabitlenir. Örnek başlangıç eşiği: güçlü referansa karşı en az **%5 daha düşük MAE** ve eşleştirilmiş maç günü blok bootstrap'ında %95 güven aralığının iyileşme yönünde kalması. Bu bir sonuç veya garanti değildir. Maç günleri/blokları iki takım ve tüm oyuncularıyla birlikte örneklenir. Ortak kapsamdaki kazanım, azalan tahmin kapsamını veya kaçırılan kadro dakikalarını telafi etmez. Zamanı doğrulanmış tarihsel kapsam yetersizse rekonstrüksiyon sonucu kendi statüsünde kalır; gerçek devre iddiası için yeni zamanlı snapshot'lar biriktirilir.

**İyileştirme döngüsü:** Geliştirme maçlarında hata ilk yarıda oynamayan yedeklerde toplanıyorsa önce aday kapsamına bak; sonra yakın maç penceresi ve sıfır süre modelini karşılaştır. Takas/yeni rol hatasında takım geçmişi ile lig rol önbilgisinin ağırlığını dene. Büyük devre farkında sistematik hata varsa skor farkı × rol etkileşimini test et. Aralıklar dar kalıyorsa kalibrasyon penceresi ve senaryo örneklemesini karşılaştır. UI'da koşuyu kopyala, hipotezi kaydet, bir değişkeni veya sınırlı taramayı aynı geliştirme maçlarında dene. Kalıcı kazanım yoksa önceki sürüm veya referans korunur.

## 6. UI ve uygulama sınırları

Önerilen ayrı ekran: **Modeller → İkinci yarı süreleri** (`#/models/second-half-minutes`). Mevcut [React rotaları](../../../ui/src/routes.js), [tarihsel üretim paneli](../../../ui/src/components/HistoricalProductionPanel.jsx) ve [tarihsel üretim API'sinin](../../src/NbaBetMotor.Api/Controllers/HistoricalProductionController.cs) iş takibi örnek alınır.

| Ekran | Kullanıcının yapabileceği işlem |
| --- | --- |
| **Veri kapsamı** | Sezon ve tarih, sabit kart seti ve annual yayın, replay kanıt modu, aday/geri dönüş politikası seç. Yayın eksikliğini, dışlanan maçları, Q1–Q4 kapsamını ve kadro kaynaklarını koşudan önce gör. |
| **Deney ayarları** | Referans veya model ailesi, özellik grupları, mevcut 5/10/20/sezon pencereleri, asgari geçmiş, pencere/yeniden eğitim sıklığı, düzenlileştirme veya ağaç derinliği/öğrenme oranı, arama aralığı/deneme bütçesi, tohum, kalibrasyon ve değerlendirme eşikleri. Ön ayarlar, doğrulanmış varsayılanlar ve önceki koşudan kopyalama. |
| **Koşular** | Tek maç ya da sezon aralığı başlat, kuyruk/ilerleme ve hata nedenlerini gör, iptal et, aynı sabit koşuyu tekrar dene. Ayar değişikliği yeni koşu açar. Geliştirme koşusu, kilitleme ve test akışları ayrıdır. |
| **Karşılaştırma ve maç detayı** | Referans ile adayın ortak maçlardaki farkı ve her birinin toplam kapsamı. Sezon/takım/maç/oyuncu filtreleri, iki takımın süre toplamı, gerçekleşen H2, tahmin/aralık, mutlak hata, aday dışı oyuncular ve veri kaynağı. Maç bağlantısı ve CSV sonuç/JSON manifest dışa aktarımı. |

İşletim ayarları UI'dan yapılır; kesim kuralları, OT dışlama, etiket izolasyonu, kaynak doğrulama ve kilitli test koruması sunucu kurallarıdır. Yeni bir algoritma veya özellik tanımı kod ve sürüm gerektirir; mevcut seçenekleri denemek için kod veya SQL düzenlemek gerekmez. 5/10/20 dışı pencere istenirse UI seçiminin ayrı bir sürümlü girdi hesabı tetiklemesi gerekir; var olmayan pencere sessizce doldurulmaz.

Mevcut .NET API ve PostgreSQL deney/koşu yönetiminin sahibi olur. Model koşuları, kart üretimini bekletmeyecek ayrı ve kaynak sınırları olan bir worker kullanır. İlk referans ve dakika tahsisi mevcut .NET akışında çalışabilir; öğrenen model motoru küçük bir eğitim/çıkarım arayüzünün arkasında seçilir. Uzun işler HTTP isteği içinde çalışmaz. Sürümlü kayıtlarda kaynak/kart manifestleri, özellik ve aday hash'i, truth sürümü, konfigürasyon/seed, fit kesimleri, model artifact hash'i ve metrik tanımı tutulur. Tahminci yalnız donmuş özellikleri alır; truth ayrı okuyucuda kalır. `(RunId, GameId)` checkpoint'i ile tekrar aynı maçı çoğaltmaz; truth düzeltmesi yeni skor sürümü üretir. UI, sonuçları sayfalı okur.

## 7. Doğrulama sırası

1. **Saf hesap ve sızıntı:** H1'i sabit tutup hedef maçın Q3/Q4'ünü, final katılımını ve gelecek maçları değiştir; özellik/aday hash'i ve tahmin değişmemeli. Yalnız aynı günün erken maç sonucunu değiştir; gün başı protokolünde geç maç etkilenmemeli. Sonradan alınmış chart, finalde ilk kez görünen oyuncu, tarih/UTC sınırı, takas, `null`/0 ve uzatma örneklerini kapsa.
2. **Veri ve dakika:** Eksik çeyrek, gerçek sıfır, `0:00` katılımı, team toplam sapması, açık review, yanlış yayın/manifest, aday dışında H2 süresi ve uygulanamaz bütçe örnekleri. Kalibrasyon/projeksiyon çıktısında takım ve oyuncu limitlerini kontrol et.
3. **İzole entegrasyon:** Mevcut [backend doğrulama projesinde](../../tests/NbaBetMotor.Scraping.Verification/) ve izole PostgreSQL'de fold/fit kesimleri, idempotent kuyruğa alma, checkpoint, iptal/restart, etiket düzeltmesi, kilitli test koruması ve sayfalama. Referans ve adayın aynı veri kohortunu kullandığını doğrula.
4. **UI ve pilot:** UI testleri ve üretim derlemesi (`npm test`, `npm run build`); ekrandan tek maç, sezon, iptal/tekrar, parametre değiştirme, karşılaştırma ve dışa aktarım. Gerçek veride önce kapsam önizlemesi, ardından sabit manifestli tam sezon koşusu ve maç bazlı denetim.

## Yöntem kaynakları

- James, Witten, Hastie, Tibshirani ve Taylor, *An Introduction to Statistical Learning with Applications in Python*, bölüm 5, 6 ve 8: doğrulama, düzenlileştirilmiş regresyon ve ağaç adayları. Bu uygulamadaki maç sırası korunur; rastgele k-fold kullanılmaz.
- Chip Huyen, *Designing Machine Learning Systems*, bölüm 5, “Data Leakage”, ve bölüm 8: özelliklerin tahmin anındaki erişilebilirliği, veri kayması ve izleme.
- Deisenroth, Faisal ve Ong, *Mathematics for Machine Learning*, §7.2–7.3: dakika dağıtımının kısıtlı optimizasyon olarak kurulması.
- [NBA resmi kural kitabı, kural 3](https://official.nba.com/rule-no-3-players-substitutes-and-coaches/) ve [kural 5](https://official.nba.com/rule-no-5-scoring-and-timing/); Hyndman ve Athanasopoulos, [*Forecasting: Principles and Practice*, §5.10](https://otexts.com/fpp3/toolbox.html#time-series-cross-validation); [scikit-learn veri sızıntısı rehberi](https://scikit-learn.org/stable/common_pitfalls.html#data-leakage).
