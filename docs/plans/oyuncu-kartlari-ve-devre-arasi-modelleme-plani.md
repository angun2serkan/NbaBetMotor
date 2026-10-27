# Oyuncu kartları ve devre arası modelleme planı

Tarih: 26 Ekim 2026

Son güncelleme: 27 Ekim 2026 — oyuncu bazında FT/2P/3P isabet yüzdesi tahmini Model 2 kapsamına alındı.

Durum: Planlandı. Bu belge görüşmede kesinleşen model hedeflerini, veri sözleşmelerini ve geliştirme sırasını kaydeder. Model, eğitim pipeline'ı, yeni veritabanı şeması veya canlı devre verisi akışı henüz uygulanmadı. Bu çalışma yalnız dokümantasyondur.

## Amaç ve kesinleşen kararlar

Amaç, ilk yarısı tamamlanmış bir maçın kalanını oyuncular üzerinden açıklamak ve sonunda handikaplı maç sonucu ile toplam sayının olasılık dağılımlarını üretmektir. Geliştirme sırası oyuncu kartları; ikinci yarı süre modeli; oyuncu atış hacmi, dağılımı ve isabet yüzdesi modeli; nihai sonuç modeli olacaktır.

- Ana veri birimi oyuncudur. Takım istatistikleri, oyuncu temelli açıklamayı destekleyen bağlam olarak değerlendirilir.
- Oyuncu kimliği takım değişiminden bağımsız korunur. Güncel takım, rol ve oynama fırsatı oyuncunun geçmiş yetenek profilinden ayrı ele alınır.
- Yaş ve doğum tarihi model girdisi, kart alanı veya veri tamamlama önkoşulu değildir. İlerleme, gerileme ve rol değişimi geçmişten bugüne gözlenen istatistik eğrilerinden öğrenilir.
- Birkaç sezonluk geçmiş; oyuncunun farklı rollerini, yakın dönem formunu, katkı kapasitesini ve değişkenliğini anlamak için kullanılır. Eski sezonlar eşit ağırlıklı sabit bir kariyer ortalamasına indirgenmez.
- İlk model yalnız oyuncuların ikinci yarı sürelerini hedefler. İlk modelin başarısı değerlendirilmeden atış modelinin geliştirilmesine geçilmez.
- İkinci model, her oyuncunun ikinci yarıda üreteceği FT, 2P ve 3P denemelerinin adetlerini ve dağılımını; her atış türü için isabet yüzdesini/olasılığını birlikte hedefler. Görüşmede kullanılan “tempo” ifadesinin bu belgedeki karşılığı atış hacmi ve dağılımıdır; isabet tahmini de Model 2'nin açık bir sorumluluğudur.
- Nihai model, ilk iki modelin ürettiği maç içi bilgileri; maç öncesinde bilinen bilgiler ve devre arası skor/durumuyla birleştirir.
- Tahmin anı ikinci çeyreğin tamamlandığı devre arasıdır. Bu andan sonra gerçekleşen olaylar eğitim girdisi olamaz.
- Modellerin çıktıları belirsizlik taşımalıdır. Yalnız beklenen dakika, beklenen atış sayısı veya tek bir isabet yüzdesini sonraki aşamaya geçirmek nihai dağılım için yeterli kabul edilmez.

## Model akışı

| Aşama | Girdiler | Çıktı | İlk kabul kapsamı |
| --- | --- | --- | --- |
| Oyuncu kartları | Tahmin anından önceki maç geçmişi, istatistik ve rol eğrileri | Tarihli oyuncu profili, güncel rol/form, örneklem ve belirsizlik bilgisi | Yaş kullanmadan geçmişten günümüze oyuncu durumunu temsil etmek |
| Model 1: süre | Kartlar, maç öncesi bağlam, devrede bilinen kadro, Q1+Q2 gözlemleri | Her oyuncunun Q3+Q4 süre dağılımı ve tutarlı takım süre senaryoları | Normal sürenin ikinci yarısı |
| Model 2: oyuncu atışları ve isabet | Kartlar, Model 1 tahminleri, maç öncesi ve devre bağlamı | Oyuncu bazında Q3+Q4 FTA/2PA/3PA dağılımları ve FT/2P/3P isabet olasılıkları | Oyuncu çıktıları, tutarlı takım toplamları ve hacim/isabet belirsizliği |
| Model 3: sonuç | Model 1 süre dağılımları, Model 2 oyuncu deneme/isabet tahminleri, kartlar, maç öncesi bilgiler, devre skoru ve gözlemleri | Ev/deplasman sayı senaryoları; fark ve toplam dağılımları | Önce normal süre; uzatma kapsamı ayrıca tanımlanır |

Maç öncesi ve devre bilgileri, ihtiyaç duyulan her modele doğrudan girebilir. Önceki modellerin çıktıları bu gözlemlerin yerine geçmez; nihai modelin yalnız ara tahminlere bağımlı olması zorunlu değildir. Belirli bir algoritma veya makine öğrenmesi kütüphanesi bu aşamada seçilmemiştir.

## İnceleme sırasında gözlenen veri kapsamı

26 Ekim 2026 tarihinde bu planlama görüşmesi kapsamında yerel PostgreSQL üzerinde yapılan salt okunur kontrollerin anlık sonucu:

| Sezon | Tamamlanmış normal sezon maçı | İki takımın Q1+Q2 line-score'u eksiksiz | Kontrol edilen Q1+Q2 temel takım alanları eksiksiz |
| --- | --- | --- | --- |
| 2022–23 | 1.230 | 1.230 | 1.229 |
| 2023–24 | 1.230 | 1.230 | 1.224 |
| 2024–25 | 1.230 | 1.230 | 1.227 |
| 2025–26 | 1.230 | 1.230 | 1.223 |
| 2026–27 | 35 | 35 | 34 |
| Toplam | 4.955 | 4.955 | 4.937 |

Oyuncu tablosunda 976 canonical oyuncu bulunuyordu. Oyuncu Q1 ve Q2 box-score kayıtlarının her biri 4.937 maçı kapsıyordu. `participated_in_scope=true` olan satırlarda kontrol edilen süre, sayı, faul, şut denemesi, asist ve top kaybı alanlarında eksik bulunmadı. Bu kontrol bütün oyuncuların bütün alanlarının veya Q3+Q4 hedeflerinin eksiksiz olduğunu kanıtlamaz.

Aynı incelemede 18 açık inceleme kaydı ve doğrulama görünümünde 6 maçı etkileyen oyuncu periyot sayısı / maç toplamı uyuşmazlıkları gözlendi. Veri hazırlığı sırasında bunların kapsamı, ilgili alanları ve dışlama politikası tekrar ölçülecektir. Bu sayılar kalıcı veri garantisi veya eğitime kabul edilmiş örnek sayısı değildir.

Mevcut şema oyuncu kimliğini, maçtaki takımını, çeyrek katılımını, sürelerini ve temel istatistiklerini saklamaya uygundur. Q3+Q4 hedefleri için ayrıca oyuncu ve maç bazında kapsam/kalite denetimi yapılmalıdır. Mevcut import akışı tamamlanmış maçlara yöneliktir; gerçek devre anında veri toplama ve tahmin çalıştırma ayrı bir geliştirme işidir.

## Oyuncu kartları

Kart, belirli bir tarihte oyuncu hakkında bilinen durumu temsil eden sürümlü bir model profilidir. Mevcut depth-chart kart yerleşimleriyle aynı nesne olarak kabul edilmez; görünür kart düzeni tek başına model profili veya tarihsel aktif kadro değildir.

| Boyut | Temsil edilecek bilgi | Kullanımı |
| --- | --- | --- |
| İstatistik geçmişi | Maç, çeyrek ve yarı bazında süre; denemeler, isabetler ve diğer temel katkılar | Uzun dönem profil ve geçmiş rol örnekleri |
| Gelişim / gerileme eğrisi | Farklı zaman pencerelerinde seviye, eğilim ve değişim noktaları | Gözlenen performans değişimini takip etmek |
| Güncel rol | İlk beş/rotasyon örüntüsü, dakika payı, deneme payı, takım ve takım arkadaşları | Takas ve görev değişimini yetenek değişiminden ayırmak |
| Yakın dönem form | Yakın maçlardaki katkı; dakika ve deneme hacmiyle birlikte | Yeni duruma eski geçmişten daha hızlı tepki verebilmek |
| Şut ve katkı profili | FT/2P/3P deneme-isabet ilişkileri, asist, ribaund, top kaybı, faul örüntüleri | Atış ve nihai sonuç modellerine bilgi sağlamak |
| Değişkenlik ve güven | Veri hacmi, oynama sıklığı, son gözlem tarihi ve performans değişkenliği | Az verili veya rolü değişmiş oyuncuda belirsizliği korumak |

Oyuncunun yükselen maç başı katkısı, süre artışından veya süre başına üretkenlik artışından kaynaklanabilir. Eğriler bu iki durumu ayrı izlemelidir. Süre başına istatistikler de küçük örneklem, rakip, rol ve maç koşulları dikkate alınmadan kesin yetenek ölçüsü sayılmaz.

Yakın zamanda gelişen oyuncuya ait yeni kanıtlar ile geçmişte yüksek katkı vermiş oyuncunun birikimi birlikte değerlendirilir. Geçmişteki en iyi maç veya sezon, bugünkü beklenen katkı olarak korunmaz; rol ve oynama fırsatı değiştiğinde kartın ilgili boyutları ve belirsizliği güncellenir. Takas oyuncunun geçmişini silmez, fakat yeni takımdaki kullanımının aynı kalacağı varsayılmaz.

Zaman pencereleri, geçmişe verilen ağırlıklar ve değişim algılama yöntemi ilk deneylerde karşılaştırılacaktır. Son 5/son 10 maç gibi pencereler aday özelliklerdir; tek bir pencere veya tüm oyunculara sabit bir ağırlık oranı kesinleştirilmemiştir. Veri başlangıcından önceki kariyer bilinmiyorsa oyuncu otomatik olarak yeni başlayan kabul edilmez.

Tarihsel bir maçın kartı yalnız o maçtan önceki maçlardan oluşturulur. O maçın Q1+Q2 gözlemleri ayrı devre durumu olarak eklenir. Maç tamamlandıktan sonra güncellenen kart, aynı maçın geçmiş devre tahminini üretmek için kullanılamaz.

## Model 1: ikinci yarı süreleri

### Hedef ve örnek birimi

Örnek birimi, devre anındaki aday kadroda bulunan bir oyuncu ile maçtır. Hedef `scope_no=3` ve `scope_no=4` kayıtlarındaki `seconds_played` toplamıdır. Depolama ve değerlendirme saniye hassasiyetinde yapılır; kullanıcıya dakika olarak gösterilebilir.

- Oyuncunun ikinci yarıda kayıtlı sıfır süre alması olası bir sonuçtur.
- Katılım ile kayıtlı süre ayrı anlam taşır. Kaynakta yuvarlanmış `0:00`, tek başına oynamadığı anlamına gelmez.
- Bir takım için normal sürede toplam 120 oyuncu-dakika, oyuncu başına 0–24 dakika sınırı vardır. Kaynak kayıtlarındaki yuvarlama farkları kalite kontrolünde ayrıca ele alınır.
- Oyuncuların süreleri ortak takım bütçesini paylaşır. Çıktıların takım içinde tutarlı olması gerekir; bağımsız tahminlerin toplamı kontrolsüz bırakılamaz.
- Uzatma süreleri bu hedefe girmez. `scope_no=0` eksi Q1+Q2 yöntemi uzatmayı da içerebileceği için kullanılmaz.

### Girdi kapsamı

Tarihli kartın süre/rol geçmişi; devredeki dakika, çeyrek katılımı, faul ve temel performans; ilk beş bilgisi; devre skoru ve farkı; o anda gerçekten bilinen aktif kadro, eksikler ve erişilebilen maç öncesi bağlam değerlendirilir. Kaynakta bulunmayan sakatlık veya rotasyon açıklaması varmış gibi türetilmez. Belirli bir anda bilinen bilgi ile sonradan verilen açıklama ayrılır.

İlk yarıda oynamayan uygun bench oyuncuları aday havuzunda kalır. Maç sonunda `played` görünen oyuncular üzerinden havuz seçmek, ikinci yarıda ilk kez girecek oyuncuları önceden bildiği için yasaktır. Güncel `game_players` katılım durumu ve dönem satırlarının varlığı bu açıdan doğrudan aktif kadro kanıtı sayılmaz.

### Çıktı ve ilk başarı ölçütü

Çıktı; sıfır süre olasılığını, süre dağılımını ve takım içindeki tutarlı dakika tahsisini temsil etmelidir. Katılım olasılığı da üretilecekse kayıtlı sıfır saniye ile oynamama arasındaki kaynak semantiği korunur. İlk sürümde kullanılacak model ailesi veri hazırlığı ve basit referans ölçümü sonrasında seçilir.

Karşılaştırma için yalnız geçmişten hesaplanan güncel rotasyon/süre ortalaması ve ilk yarı sürelerini temel alan basit referanslar hazırlanır. Bir sonraki modele geçiş için kronolojik testte bu referanslara karşı tutarlı iyileşme, takım dakika bütçesine uyum ve kabul edilebilir belirsizlik kalibrasyonu aranır. Sayısal başarı eşikleri referans sonuçları görüldükten sonra, model seçimi yapılmadan kaydedilir.

## Model 2: oyuncu atış hacmi, dağılımı ve isabet yüzdesi

### Hedef tanımları

Hedef dönem yine Q3+Q4'tür. Her oyuncu için hem FT/2P/3P deneme hacmi ve dağılımı hem de her türde isabet olasılığı tahmin edilir. İlk yarı denemeleri ve isabetleri gözlenmiş girdidir; ikinci yarının gerçekleşmiş deneme veya isabet sonuçlarıyla karıştırılmaz.

| Hedef | Tanım | Mevcut alanlardan üretim |
| --- | --- | --- |
| FTA | Serbest atış deneme sayısı | Q3+Q4 `fta` toplamı |
| 2PA | İki sayılık şut deneme sayısı | Q3+Q4 için `fga - fg3a` |
| 3PA | Üç sayılık şut deneme sayısı | Q3+Q4 `fg3a` toplamı |
| FTM | Serbest atış isabet sayısı | Q3+Q4 `ftm` toplamı |
| 2PM | İki sayılık şut isabet sayısı | Q3+Q4 için `fgm - fg3m` |
| 3PM | Üç sayılık şut isabet sayısı | Q3+Q4 `fg3m` toplamı |

İsabet sayıları, isabet olasılıklarını öğrenirken kullanılacak gerçekleşmiş sonuçlardır. Modelin oyuncu ve atış türü bazındaki olasılık çıktıları `pFT`, `p2` ve `p3` olarak tanımlanır. Bunlar deneme yapılması koşuluyla isabet olasılığıdır; 0–1 aralığında tutulur ve kullanıcıya yüzde olarak gösterilebilir. Tahminlerin belirsizliği ve bunlardan üretilecek isabet sayısı senaryoları da korunur. Model 2'nin bu kapsamı, tek bir algoritma kullanma zorunluluğu getirmez.

Standart pace hücum sayısına dayanır. Atış sayısı hücum sayısıyla aynı değildir: top kayıpları, hücum ribaundları ve serbest atış durumları bu ilişkiyi değiştirir. Bu model deneme hacmi ve dağılımıyla birlikte isabet olasılıklarını hedefler; tam olay akışı veya gerçek possession sayısını öğrenmek ilk kapsamın şartı değildir.

### İsabet yüzdesinin anlamı ve sıfır deneme

Gerçekleşmiş FT/2P/3P yüzdeleri, ilgili türün Q3+Q4 toplam isabetinin toplam denemesine bölünmesiyle hesaplanır. Çeyrek yüzdeleri doğrudan ortalanmaz. Modelin olasılık tahminleri ise kartlardaki geçmiş, deneme hacmi, rol, devre gözlemleri ve erişilebilen rakip bağlamından öğrenilir; ikinci yarının gerçek yüzdesi tahmin anında bilinmez.

- İlgili atış türünde deneme yoksa gerçekleşmiş yüzde tanımsızdır ve `null` kalır; yüzde 0 diye etiketlenmez.
- Deneme ve isabet sayısı doğrulanmış sıfır olan kayıtlar, hacim hedefi açısından geçerlidir; o atış türünde isabet kalitesi hakkında yeni bir isabet/kaçırma gözlemi sağlamaz.
- Oyuncunun bir türde denemesi olmasa da geçmişine dayanan isabet olasılığı tahmini bulunabilir. Bu, gerçekleşmiş bir yüzde olduğu anlamına gelmez; az veri ve veri yokluğu belirsizlikte belirtilir.
- Az denemeli bir devrenin gerçekleşmiş yüzde 0 veya yüzde 100 sonucu, oyuncunun isabet olasılığının kesin 0 veya 1 olduğunu göstermez. Öğrenme ve değerlendirme isabet/deneme adetlerini birlikte kullanır.
- Şut türlerinin kullanım payları ile isabet yüzdeleri ayrı çıktılardır. Örneğin üçlük deneme payı `3PA/FGA`, üçlük isabet yüzdesi ise `3PM/3PA` anlamındadır.

### Süre modeliyle bağlantı

Model 1'in süre tahminleri, oyuncuların geçmiş deneme hacmi/payları, şut profilleri, mevcut rol ve devre gözlemleri kullanılır. Skor farkına göre değişen maç akışı, oyuncu eksikleri ve rakip bağlamı erişilebildiği ölçüde eklenir. Gerçekleşmiş ikinci yarı dakikaları olağan tahmin pipeline'ında girdi olarak kullanılamaz.

Çıktı her oyuncunun FTA/2PA/3PA dağılımlarını ve FT/2P/3P isabet olasılıklarını, ortak belirsizlikleriyle kapsar. Oyuncu adetleri takım toplamlarıyla tutarlı olmalıdır. Oyuncu bazında doğrudan hacim tahmini veya takım hacmini tutarlı oyuncu paylarıyla dağıtma yöntemleri ilk deneylerde karşılaştırılabilir; her iki durumda da nihai çıktı oyuncu düzeyindeki hacim ve isabet bilgisini korur. Yalnız takım toplamlarını üretip atışı kullanacak oyuncuların profilini kaybetmek yeterli kabul edilmez.

`FGA = 2PA + 3PA` tutarlılığı, negatif olmayan tamsayı adetleri ve oynama fırsatıyla uyum aranır. FTA, FGA içindeki bir kategori değildir; `2PA + 3PA = FGA` ve FT ayrı deneme türü olarak tutulur. FGA ile üçlük payını ve FTA'yı ortak modellemek olası bir yöntemdir; algoritma kararı değildir. İsabet sayısı senaryoları her türde 0 ile ilgili deneme sayısı arasında kalır; `FGM = 2PM + 3PM` tutarlılığı korunur. Sıfır denemeli senaryoda isabet sayısı da sıfırdır; olasılık tahmini bu nedenle sıfıra zorlanmaz.

## Model 3: nihai sonuç dağılımları

İlk iki aşama maç içi oynama süresini, oyuncu atış hacmini ve isabet olasılıklarını temsil eder. FT/2P/3P isabet yüzdesini tahmin etme sorumluluğu Model 2'dedir. Nihai model; Model 1'in süre dağılımlarını ve Model 2'nin oyuncu bazındaki deneme/isabet tahminlerini kartlar, maç öncesi bilgiler ve ilk yarı gözlemleriyle birleştirerek tutarlı sayı senaryoları ve maç sonucu dağılımları üretir. Atış ve isabet belirsizliği bu aşamaya taşınır; ikinci yarının gerçekleşmiş yüzdeleri girdi olarak kullanılamaz.

Ev ve deplasman için aynı senaryoda ikinci yarı sayılarını üreten ortak bir dağılım hedeflenir. Böylece fark ve toplam birbirinden bağımsız, çelişen tahminler olarak oluşturulmaz.

Oyuncu sayı katkısı, tutarlı bir deneme/isabet senaryosunda `FTM + 2 * 2PM + 3 * 3PM` üzerinden üretilir. Dakika, deneme ve isabet ilişkilerini koruyan bu senaryolar nihai modelin sayı üretiminde kullanılır. Yalnız ortalama deneme sayısı ile ortalama isabet yüzdesini çarpmak, ortak skor dağılımının yerine geçmez.

```text
Normal süre ev skoru = devre ev skoru + Q3+Q4 ev sayısı
Normal süre deplasman skoru = devre deplasman skoru + Q3+Q4 deplasman sayısı
Fark = ev skoru - deplasman skoru
Toplam = ev skoru + deplasman skoru
```

Seçilen handikap ve alt/üst çizgisi için olasılıklar bu ortak skor senaryolarından türetilir. Çizgiye eşitlikte iade/beraberlik olasılığı ve bahis kuralı ayrıca belirtilir. Uzatma dahil sonuç istenirse normal süre beraberliğinden sonra uzatma ayrı bir dal olarak modellenir; Q3+Q4 hedeflerine uzatma sessizce eklenmez.

Çizgi/oran geçmişi skor dağılımı modelinin başlaması için önkoşul değildir. Gerçek tarihsel bahis performansı veya beklenen getiri değerlendirmesi yapılacaksa devre anında geçerli çizgi, oran, zaman damgası ve uzatma kuralı ayrıca gerekir.

## Veri katmanı ve ayrı şema yaklaşımı

`nba` canonical kaynak ve doğrulanan istatistik katmanı olarak korunur. Modelleme için ayrı `ml` şeması önerilir. Bunun amacı ilk yarı ham satırlarını çoğaltmak değil, model sözleşmelerini ve deney tekrarını kaynak veri yönetiminden ayırmaktır. Kesin tablo adları ve migration tasarımı uygulama aşamasında kararlaştırılacaktır.

| Mantıksal veri grubu | Birim | Tutulacak temel bilgi |
| --- | --- | --- |
| Tarihli oyuncu kartı | Oyuncu + geçerlilik/kesim zamanı + kart sürümü | Geçmişten çıkarılan profil, rol/form eğrileri, örneklem ve güven |
| Maç öncesi durum | Maç + gözlem zamanı | O anda bilinen kadro/bağlam ve kaynak kanıtı |
| Devre oyuncu durumu | Maç + oyuncu + devre anı | Aday kadro gerekçesi, Q1+Q2 gözlemleri, eksik/bilinmeyen alanlar |
| Devre maç durumu | Maç + devre anı | Skor, fark, iki takımın gözlenen atış/katılım bağlamı |
| Gerçekleşen hedefler | Maç + oyuncu veya takım + hedef sürümü | Q3+Q4 süre, deneme/isabet adetleri, tanımlı gerçekleşmiş yüzdeler ve sayı sonuçları; kaynak ve kalite |
| Model tahminleri | Maç + model/deney sürümü + tahmin anı | Süre ve deneme dağılımları, oyuncu FT/2P/3P isabet olasılıkları, ortak senaryo bağlantıları ve eğitim tarih sınırı |
| Dataset / deney kaydı | Dataset veya deney sürümü | Özellik/etiket sözleşmesi, zaman aralığı, bölmeler, kaynak sürümleri, hash ve sonuçlar |

İlk aşamada sorgu/view üzerinden veri çıkarımı yeterli olabilir. Eğitim örnekleri ve deneyler tekrar üretilebilir sabit çıktılarla sürümlenir. Sonraki scrape veya manuel düzeltme geçmiş deney sonucunu sessizce değiştiremez; yeni dataset sürümü üretir. Özelliklerle hedefler açıkça ayrılır ve eğitim girdilerine gelecek hedeflerin girmesi engellenir.

Bu plan ilk yarı verisiyle sınırlı bir depo öngörmez. Kartlar önceki maçların tüm ilgili dönemlerinden yararlanabilir; tahmin edilen maçın Q3+Q4 sonuçları ise yalnız hedef olarak kullanılır.

## Veri kalitesi ve zaman sınırı kuralları

1. Q1/Q2 girdileri ile Q3/Q4 hedeflerinin coverage ve kaynak bilgileri ayrı denetlenir. Maçın line-score'u bulunması oyuncu süre, atış denemesi ve isabet alanlarının eksiksiz olduğunu göstermez.
2. Eksik satır veya alan otomatik sıfır değildir. Açıkça doğrulanmış periyot katılmama kaydı, gerekli coverage kontrolleriyle birlikte sıfır katkı üretmeye izin verebilir; bilinmeyen durum korunur.
3. Maç sonu DNP kaydı uygun koşullarda sıfır süre hedefini doğrulamaya yardımcı olabilir; aynı kayıt devrede bilinen durum gibi girdiye veya aday seçim filtresine taşınamaz.
4. Tarihsel aday kadro ve gerçekten bilinen kullanılabilirlik kanıtı araştırılır. Güvenilir aday havuzu kurulamayan maçlar tam kadro başarım ölçümüne sessizce dahil edilmez. Sınırlı veriyle yapılan deneyin kapsamı ayrıca belirtilir.
5. Mevcut review görünürlük kuralları, korunan onaylı veriler, alan bazlı uyarılar ve kaynak semantiği uygulanır. Ham SQL ile kopyalama bu kuralları bypass edemez.
6. Hazır tüm-sezon ortalamaları geçmiş bir maça doğrudan bağlanmaz. Kartlar ve rolling özellikler her tarih için yalnız önceki maçlardan hesaplanır; yüzdeler bilinen isabet/deneme toplamlarından türetilir. Sıfır denemeli gerçekleşmiş yüzde `null` kalır; bilinmeyen isabet veya deneme sıfır yapılmaz.
7. Güncel depth chart veya sonradan çekilen sezon özeti geçmiş maçın aktif kadrosu sayılmaz. `fetched_at` kaynak geçerlilik tarihi değildir.
8. Tarihsel final box-score'dan devre durumunu yeniden kurmak ile gerçek devrede gözlem alınmış olması ayrı veri türleridir. Kaynak revizyonu ve bilgi bulunabilirliği sınırlamaları deney kaydında belirtilir.
9. Kaynakta bulunmayan sakatlık, beşli birlikteliği veya olay zamanı uydurulmaz. Bunlar ilk sürümün desteklemediği bağlam olarak kaydedilir.
10. Oyuncunun yaşı, doğum tarihi veya bunlardan türetilen yaş grubu bu planın model girdilerine ve veri eksikliği engellerine eklenmez.

## Eğitim, aşamalar arası aktarım ve doğrulama

Eğitim/doğrulama/test ayrımı kronolojik yapılır. Aynı maçın bütün oyuncuları ve iki takımı aynı bölmede kalır. Veri hazırlama, kart hesaplama ve model seçimi de bu tarih sınırlarına uyar. Oyuncuların farklı dönemlerde farklı bölmelerde bulunması doğaldır; gelecek maçları geçmiş kartlara giremez.

Üst modele girecek alt model tahminleri, ilgili maçı ve sonraki maçları eğitimde görmemiş modellerle üretilir. Zaman sırasıyla ilerleyen eğitim pencereleriyle geçmiş devre tahminleri oluşturulur. Rastgele oyuncu satırlarını bölmek veya tüm veride eğitilen alt modelin eğitim içi tahminlerini üst modele vermek kullanılmaz.

Standart aktarımda Model 2'ye gerçek ikinci yarı süresi; nihai modele gerçek ikinci yarı denemeleri, isabetleri veya gerçekleşmiş yüzdeleri feature olarak verilmez. Gerçek değerler ilgili aşamanın hedefidir. İleride koşullu üretici modeller öğrenilip dakika dağılımı üzerinden senaryo üretilecekse bunun ayrı bir sözleşme olduğu, tahminde bilinmeyen gerçek dakikanın kullanılmadığı ve belirsizliğin bütünleştirildiği açıkça belgelenir.

Dakika, atış denemesi, isabet ve skor senaryolarının bağlantısı korunur. Yüksek dakika senaryosu ile düşük oynama fırsatına ait atış senaryosu gelişigüzel birleştirilmez. Ortak takım dakika bütçesi, oyuncu atış payları, deneme/isabet ilişkileri, isabet olasılıklarının belirsizliği, ortak maç koşulları ve iki tarafın ilişkisi nihai belirsizliğe aktarılır.

| Aşama | Değerlendirme | Geçişte aranacak kanıt |
| --- | --- | --- |
| Kartlar | Geçmiş tarih için tekrar üretim, takas/rol değişimi örnekleri, örneklem bilgisi | Gelecek veri kullanmadan güncel rol ve değişim eğrisini gösterebilmek |
| Süre | Saniye/dakika MAE; sıfır/katılım olasılığı; aralık kapsaması; takım bütçesi | Basit referansa karşı kronolojik iyileşme ve tutarlı dakika tahsisi |
| Atış ve isabet | FTA/2PA/3PA adet hataları; FT/2P/3P isabet olasılığı kalibrasyonu ve isabet/deneme adetlerine dayalı olasılık skorları; ortak dağılım ve takım/oyuncu tutarlılığı | Süre tahmini ve kartların hem hacim hem isabet için geçmişten hesaplanan basit referanslara karşı ek değer sağlaması |
| Nihai sonuç | Dağılım skoru, handikap/alt-üst kalibrasyonu, tahmin aralığı kapsaması | Maç öncesi + devre bilgisi referansına karşı ara modellerin ek katkısı |

Dağılım skorları için log score veya CRPS; olay olasılıkları için Brier skoru gibi uygun ölçüler değerlendirilir. Tek bir ortalama hata yeterli değildir. İlk beş/bench, ilk yarıda oynamayanlar, yakın/açık skor farkı, rolü veya takımı değişenler ve az geçmişi olanlar ayrıca raporlanır. Bu gruplar yaşa göre tanımlanmaz. Sayısal eşikler test kümesine bakılarak ayarlanmaz.

İsabet değerlendirmesi atış türü ve deneme hacmine göre raporlanır; sıfır denemeli gerçekleşmiş yüzdeler yüzde hatası hesabına sıfır olarak sokulmaz. Oyuncunun geçmiş isabet/deneme toplamlarına dayanan tahmin, Model 2'nin isabet olasılıkları için basit bir referanstır. Geçiş kararı yalnız deneme adedi başarısına dayanmaz; isabet kalibrasyonu ve aktarılan belirsizlik de değerlendirilir.

## Geliştirme sırası ve teslimatlar

| Adım | İş | Teslim / tamamlanma koşulu |
| --- | --- | --- |
| 1 | Veri ve hedef denetimi | Q1–Q4 oyuncu süre, atış denemesi ve isabet kapsamı; review etkileri, gerçek sıfır/eksik ayrımı ve aday kadro kanıtları raporu |
| 2 | Veri sözleşmeleri | Devre kesimi, Q3+Q4 hedefleri, Model 2'nin oyuncu bazında hacim/isabet kapsamı, sıfır denemede yüzde semantiği, yaşsız kart kapsamı ve uzatma kuralları kesinleşmiş |
| 3 | Tarihli kartların ilk sürümü | Süre/rol eğrileri öncelikli, çok sezonlu ve geçmişe dönük tekrar üretilebilir oyuncu profilleri |
| 4 | Süre dataseti ve referanslar | Oyuncu-maç örnekleri, doğru aday havuzu, kronolojik bölmeler, dondurulmuş dataset ve referans ölçümleri |
| 5 | İlk süre modeli | Takım bütçesine uyan dağılım çıktıları, grup bazlı testler ve kaydedilmiş başarı eşikleri |
| 6 | Süre modeli kabulü | Gelecekteki maçları temsil eden testte başarı kanıtı; başarısızsa nedenler giderilir, sonraki modele geçilmez |
| 7 | Oyuncu atış hacmi, dağılımı ve isabet modeli | Zaman sırasına uygun süre tahminleriyle eğitilen oyuncu FTA/2PA/3PA dağılımları ve FT/2P/3P isabet olasılıkları; hacim/isabet referansları ve kalibrasyon sonuçları |
| 8 | Nihai dağılım modeli | Model 1–2 tahminleri, maç öncesi ve ilk yarı bilgileriyle ortak skor senaryoları; handikap/toplam olasılıkları, kalibrasyon ve ara modellerin katkı karşılaştırması |
| 9 | Gerçek devre veri akışı | Devre anı snapshot'ı, güncel aday kadro, kaynak kalitesi ve eğitim/kullanım feature uyumu doğrulanmış |
| 10 | Gerçek kullanım değerlendirmesi | Tahmin zamanı/model sürümüyle kayıt; sonraki gerçekleşen sonuçlarla izleme ve hata analizi |

Canlı devre veri kaynağının bulunabilirliği ve tarihsel kadro boşlukları ilk veri denetiminde araştırılır. Gerçek kullanım entegrasyonu son aşamadır; kaynağın mevcut olduğu varsayılarak eğitim başarısı vaat edilmez. Model 1'in ilk başarısı için nihai bahis modeli veya eksiksiz bir arayüz geliştirilmesi beklenmez.

## Uygulama öncesinde karara bağlanacak ayrıntılar

- Tarihsel devre aday kadrosunun güvenilir biçimde kurulabileceği maç kapsamı ve kaynak.
- Kartların zaman pencereleri, ağırlıklandırma ve rol değişimi algılama yöntemi.
- Süre modeli ailesi ve tutarlı takım süre dağılımının nasıl üretileceği.
- Model 2'de oyuncu bazında doğrudan hacim tahmini ile takım hacmi + oyuncu payı yaklaşımının karşılaştırması; her iki durumda da oyuncu FT/2P/3P isabet olasılıklarının nasıl öğrenileceği ve belirsizliğinin nasıl temsil edileceği.
- Referans deneylerinden sonra model aşamaları için sayısal kabul eşikleri.
- Ayrı `ml` şemasının kesin tablo/view yapısı, dataset saklama biçimi ve deney sürümleme yöntemi.
- Nihai kullanımda uzatma dahil/hariç sonuç sözleşmesi ve varsa çizgi/oran kaynağı.

Yaş kullanımı bekleyen bir tasarım kararı değildir; bu planın kapsamı dışında bırakılmıştır. Bu ayrıntı listesi yaş verisi toplama gereksinimi oluşturmaz. İsabet yüzdesi tahmininin hangi aşamaya ait olduğu da kesinleşmiştir: Model 2 kapsamındadır; bekleyen karar bunun teknik yöntemidir.

## İlgili mevcut kaynaklar

- [Mevcut backend veri ve kaynak akışları](../../README.md)
- [Quarter scope ve ilk yarıyı türetme sözleşmesi](../../../database/tables.sql)
- [Oyuncu periyot görünümü](../../src/NbaBetMotor.Infrastructure/DataAccess/Views/PlayerPeriodBoxscoreView.cs)
- [Maçtaki oyuncu ve takım ilişkisi](../../src/NbaBetMotor.Domain/Entities/GamePlayer.cs)
- [Scope numaraları ve uzatma ayrımı](../../src/NbaBetMotor.Domain/Entities/GameScope.cs)
- [Review kurallarını uygulayan SQL görünümleri](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/ResetAwareReviewViews.sql)
- [Kaynak periyot katılımı ve maç sonu roster işleme mantığı](../../src/NbaBetMotor.Infrastructure/Scraping/Parsing/BoxScoreHtmlParser.cs)
- [Tamamlanmış maç import kontrolleri](../../src/NbaBetMotor.Application/Scraping/GameImportValidator.cs)
- [Depth chart verisinin tarihsel anlamı](depth-chart-gelistirme-plani.md)
- [NBA atış ve pace tanımları](https://www-ng.nba.com/stats/help/glossary)
- [Üst modeli örnek dışı alt model tahminleriyle eğitme ilkesi](https://scikit-learn.org/stable/modules/generated/sklearn.ensemble.StackingRegressor.html)
