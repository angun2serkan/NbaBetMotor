# İkinci yarı oyuncu süresi — araştırma ve geliştirme planı v2

Son güncelleme 16 Kasım 2026. R14 arşiv inceleme bölümü tamamlandı. Rol ve iki aşamalı model deneyleri sonraki teslimatlardır. [R14 ilk bölümün kullanımı ve doğrulaması](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md). [R14 geliştirme planı](h2-sure-modeli-r14-gelistirme-plani.md).

Bu plan, eski ikinci yarı süre modülünün yerine geliştirilecek sistemin ana kaynağıdır. Eski modülün tamamlanmış checklist'i v2'nin tamamlanma kanıtı değildir. Yeni uygulama başlamadan önce eski modele ait aktif kod, ekranlar, üretilmiş koşular ve model çıktıları temizlenir; kaynak maçlar ve oyuncu kartları korunur. Temizliğin sonucu ayrı bir raporda kaydedilir.

## 1. Nihai amaç ve başarı tanımı

Her maçın devre sonunda, maç kadrosunda bulunan ve oynama ihtimali olan her oyuncu için geçmiş maçlardan oluşturulan kartlar ve ilgili maçın ilk yarı verileriyle **normal süredeki Q3+Q4 oynama süresini** tahmin etmek. Ana çıktı oyuncu başına tahmini H2 süresidir; hesaplama birimi saniye, gösterim dakika:saniyedir. H2'de oynama olasılığı, P10/P50/P90 ve takım içinde tutarlı süre senaryoları R14'te eklenecek yardımcı çıktılardır. Uzatma bu hedefin dışındadır.

Bu süre daha sonra skor tahminine girdi olacaktır. Dolayısıyla yalnız düşük mutlak hata yeterli değildir: beklenen süre, oynama olasılığı ve belirsizlik de kalibre olmalıdır. Modelin oyuncunun kendi sayı üretimine mi yoksa takım skoruna mı bağlanacağı sonraki modelin hedef sözleşmesinde ayrıca kararlaştırılır; dakika tahmini tek başına nedensel skor etkisi değildir.

Başarı, altı sorudan elde edilen bilgilerin sonraki maçlarda ölçülebilir ek tahmin değeri sağlaması ve sistemin bunu denetlenebilir şekilde göstermesidir. Altı grubun tamamının yararlı çıkması şart değildir; faydasız veya güvenilmez bulunan grubu gerekçesiyle dışarıda bırakmak da başarılı araştırma sonucudur.

## 2. Araştırma soruları

| Kimlik | Soru | Aranacak cevap |
| --- | --- | --- |
| H01 | Oyuncunun normal H1 ve H2 süresi nedir? | Geçmiş süre, oynama sıklığı ve değişkenliğin sonraki H2 için değeri. |
| H02 | Son maçlarda süre trendi var mı; kadro eksikliği veya rol değişimiyle ilişkili mi? | Yakın ortalamaya ek trend bilgisi ve kadro koşullarına göre değişim. |
| H03 | Bu maçın H1 süresi oyuncunun normalinden sapıyor mu? | Aynı rol ve koşullarda H1 sapmasının H2'ye ek tahmin katkısı. |
| H04 | H1 faulleri H2 süresiyle nasıl ilişkili? | H1 süresi ve rol hesaba katıldıktan sonra doğrusal olmayan faul ilişkisi. |
| H05 | Tüm H1 box-score performansı, oyuncunun kendi normaline göre ne söylüyor? | Süre/fırsat farkından ayrıştırılmış üretimin ek tahmin değeri. |
| H06 | Devre skor farkı farklı rollerdeki oyuncularla nasıl ilişkili? | Önde/geride olma, fark büyüklüğü ve geçmiş rolün birlikte tahmin değeri. |

Her sorunun raporu üç ayrı sonuç verir: **gözlenen ilişki**, **diğer bilgiler varken ek tahmin faydası**, **hangi koşullarda/örnek sayısında geçerli olduğu**. Hiçbiri tek başına koçun karar nedenini veya sakatlığın nedensel etkisini kanıtlamaz.

## 3. Sabit kapsam ve veri sınırları

Bu bölüm, kullanıcının R01 görüşmesindeki yeni kararlarıdır; önceki aylık çalışma ve kilitli 2025–2026 protokolünün yerini alır.

- **Skorlanacak başlangıç: 1 Ocak 2023.** 2022–2023 sezonunun bu tarihten önceki maçları ilk kart ve ilk model eğitimi için geçmiş oluşturur; test sonucuna dahil edilmez.
- **2022–2023:** 1 Ocak 2023’ten sezon sonuna kadar bütün uygun normal sezon maçları test edilir.
- **2023–2024, 2024–2025, 2025–2026:** Bütün uygun normal sezon maçları her model/ayar deneyi için değerlendirilir. 2025–2026 artık ayrı kilitli sezon değildir.
- **Eğitim örnekleri:** Tahmin edilen maçın içinde bulunduğu sezonun başlangıcından önceki maç gününün sonuna kadar olan uygun maçlar. Sezon değiştiğinde eğitim havuzu sıfırlanır; önceki sezonun maçları eğitim satırı olarak taşınmaz.
- **Önceki sezon kartı:** Oyuncunun bilinen geçmiş özelliği olarak kullanılabilir. Bu, önceki sezon maçlarını eğitim satırı olarak kullanmakla aynı şey değildir. Mevcut sezon kartları son 5/10/20 maç veya sezon içi pencerelerle yakın durumu temsil eder.
- **Günlük yeniden eğitim:** Her maç gününün tamamlanmış uygun maçları sonraki maç gününün eğitim geçmişine ve kartlarına eklenir. Gün içindeki bütün maçlar aynı gün öncesi kesimi kullanır: `trainingSeason == targetSeason && trainingGameDate < targetGameDate`. Kaynak maç günü NBA/katalog günüdür; tarayıcının veya İstanbul saatinin takvim günüyle değiştirilmez.
- **İlk fit öncesi:** Yeni sezonun ilk maç gününde henüz o sezondan eğitim satırı yoksa H1/mevcut kart referansı kullanılır; raporda kaynak `reference_before_first_fit` olarak açıkça ayrılır. Referansın formülü R11’de uygulanacak; R01’de model eğitimi veya bu tahmin yürütülmez.
- **Depth chart kararı (14 Kasım 2026):** Geçmiş dört sezonda kullanıcının sezonun tamamını değerlendirerek düzenlediği pozisyon ve öncelikler model girdisidir. Bu kaynak sezon genelini temsil eder. Canlı kullanımda tahmin anındaki güncel düzen esas alınacak. Her girdiye kullanılan kaynak ve düzen revizyonu kaydedilir. 2026–2027 test ve eğitim kapsamı dışındadır.
- **Güncel maç girdisi:** Maç öncesi kartlar ile o maçın Q1 ve Q2 verileri. Q3/Q4, final skor/katılımı ve sonraki kadro bilgisi girdi oluşturamaz.
- **Review dışlaması:** Review gerektiren maçlar eğitimden, kart geçmişinden ve değerlendirmeden aynı kaynak politikasıyla çıkarılır. 4073 ve 4300 numaralı maçlar da geçersiz çeyrek süreleri nedeniyle bu politikaya dahildir. Dışlama listesi/sürümü her gerçek koşuda sabitlenir; sayısı ve gerekçeleri raporda bulunur.
- **Her test sabit bir tanımdır:** Başlık, amaç, algoritma ve kart penceresi kaydedilir. Öğrenilen katsayı/ağaçlar günlük değişebilir; model/ayar tanımı değişirse yeni test oluşturulur. Her model ve ayar kombinasyonu ayrı rapor üretir.
- **Tahmin önce saklanır:** Günün H2 tahminleri etiket erişiminden önce dondurulur; ardından gerçekleşen Q3+Q4 ve hatalar kaydedilir. Model ve referanslar aynı maçlar ve oyuncular üzerinde değerlendirilir.
- **Veri anlamı:** H1=0 oyuncu aday kalır. Gerçek sıfır, eksik istatistik, bilinmeyen katılım ve kesin uygunsuzluk ayrı tutulur. 1 Ocak başlangıcı için ek bekleme süresi yoktur; gerçek gözlem/kalite bilgisi kayıtlı kalır.
- **Değerlendirme türü:** Dört sezonu tekrar kullanarak ayar karşılaştırması yapıldığı için raporlar kronolojik geliştirme/karşılaştırma raporlarıdır. Görülmemiş bağımsız son test sonucu diye adlandırılmaz.

## 4. Mimari sınırlar

Mevcut ham maç/çeyrek box-score, tarihsel veri seti, kaynak snapshot'ı, oyuncu kartı ve depth chart altyapıları kaynak olarak korunur. Eski süre modülünün modelleri, koşu tabloları ve ekranları yeni sürümün çalışıyor olduğu izlenimi yaratacak biçimde tutulmaz. B0/B1/B2 yöntemleri v2'de açık sözleşme ve testlerle tekrar uygulanacak referanslardır.

### 4.1 DB'de mantıksal kayıtlar

Fiziksel tablo adları ilgili adımda kararlaştırılır; her özellik için ayrı tablo veya bütün kaynakları kopyalayan ikinci veri deposu kurulmaz.

| Kayıt | İçerik | Koruduğu ilke |
| --- | --- | --- |
| Özellik tanımı/sürümü | Ad, birim, formül, pencere tabanı, kaynak, eksik davranışı, hipotez grubu, hesaplayıcı sürümü. | Aynı isim altında değişen hesap engellenir. |
| Oyuncu-maç özellik snapshot'ı | Maç/takım/oyuncu, kesim zamanı, kaynak manifesti, kart bağlantıları, değerler, geçerli/eksik gözlemler, güvenilirlik, hash. | Aynı tarihsel girdinin tekrar üretimi ve toplu kullanım. |
| Hedef ve kalite kaydı | Ayrı Q3/Q4 ve toplam süre, kapsam, kaynak/revizyon, dışlama nedeni. | Özellik üreticisinin hedefe erişmemesi. |
| Deney ve blok kaydı | Hipotez, özellikler, algoritma/ayarlar, aday/yedek politikası, tarih blokları, tohum, kod/veri sürümü, durum. | Yeniden üretim ve adil karşılaştırma. |
| Dondurulmuş tahmin/sonuç | Oyuncu tahmini, model/yedek kaynağı, tahsis öncesi/sonrası, tahmin hash'i, ayrı skor sürümü. | Etiket görüldükten sonra tahmin değiştirilmemesi. |
| Harici olay, gerekirse | Oyuncu/takım, olay, geçerlilik zamanı, o bilginin bilindiği zaman, kaynak ve kanıt. | Kadro eksikliğini doğrulanmamış sakatlık nedeni diye etiketlememek. |

Snapshot'larda nullable değerler ve kalite gerekçeleri tutulur; eksikler eğitimde öğrenilen yöntemle doldurulur. Değişmez büyük çıktılar bir kez saklanır, liste API'leri büyük JSON'ları taşımaz. Özellik sürümü değişince yeni snapshot/deney oluşur. Kaynak kartların mevcut sürümleri geriye dönük değiştirilmez.

### 4.2 Backend akışı

`kaynak okuma → tarih kesimi/aday kontrolü → ortak özellik üreticisi → dondurulmuş girdi → eğitim/tahmin → takım tahsisi → tahmini saklama → ayrı hedef okuma/skorlama → rapor`

Geçmiş test ve gelecek maç aynı özellik üreticisini kullanır. Araştırma, eğitim, tahmin ve skorlama ayrı sorumluluklardır. Kart sorgusu ve aktif maç girdisi ortak öğreniciden bağımsız test edilebilir. İşler kalıcı kuyrukta, idempotent, iptal edilebilir ve restart sonrasında kayıtlı aşamadan devam edebilir olmalıdır.

### 4.3 UI düzeni

- **Araştırmalar:** H01–H06 durum tablosu; bir araştırma seçildiğinde tanım, kapsam, grafik ve kanıt ayrı detayda.
- **Deneyler:** Sayfalı geçmiş; yeni deney, kopyalama, ilerleme ve aynı maç kümesinde karşılaştırma.
- **Maç/oyuncu:** Geçmiş H1/H2 çizgisi, normalden sapmalar, kullanılan kaynaklar, tahmin ve gerçekleşen değerlerin açık ayrımı.
- **Raporlar:** Yayımlanmış karar ve çalışma arşivi; tamamlanmış her deneyi otomatik yayınlamaz.
- Formüller, ileri ayarlar ve ham tablolar açılıp kapanır. Geçmiş deneyler sayfada alt alta tam açılmaz. Telefon ekranında temel karar bilgileri okunabilir kalır.

## 5. Adım adım geliştirme

Her adımın tamamlanması için belirtilen kabul kanıtı ve repo raporu gerekir. “Kod yazıldı” tek başına tamamlandı sayılmaz. Adımların başında veri/model varsayımları kaydedilir; sonuçtan sonra başarı eşiği değiştirilmez.

### R00 — Hedef, kapsam ve karar sözleşmesi

- **Amaç:** H2 saniyesi, aday evreni, uzatma dışlaması, bilinmeyen/sıfır davranışı ve downstream hedefi açıklaştırmak.
- **Nihai önem:** Yanlış veya farklı hedefler üzerinde iyi görünen modellerin seçilmesini engeller.
- **DB/backend:** Birim ve kimlik sözleşmesi; aday, hedef geçerliliği ve dışlama nedenlerinin sürümlü tanımı.
- **UI:** Hedefin sade açıklaması, veri dönemi, aday/etiket kapsamı; tahmin ve gerçekleşen etiketleri.
- **Çıktı:** Hedef sözlüğü, örnek oyuncu-maç kayıtları, kabul metriklerinin ilk kaydı.
- **Kabul:** H1=0, H2=0, eksik Q4, uzatmalı maç ve aday dışı katılım örnekleri üzerinde beklenen davranış yazılıdır. Oyuncunun kendi skoru ile takım skoruna etki ayrımı kaydedilir.
- **Bağımlılık:** Yok; yeni geliştirmenin başlangıcı.

#### Kullanıcıyla kesinleştirilen R00 kararları — 11 Kasım 2026

| Konu | Karar |
| --- | --- |
| Hedef | Her oyuncu için `H2Seconds = Q3Seconds + Q4Seconds`. |
| Oyuncu evreni | İlk yarı bittiğinde maç kadrosunda bulunan ve ikinci yarıda oynama ihtimali olan oyuncular. Kaynak maç kadrosu esas alınır; NBA.com kadro satırları kullanıcı tarafından bu kapsamda tanımlanmıştır. |
| H1'de 0:00 | İlk yarıda sıfır süre almak ikinci yarıda oynamayacağı anlamına gelmez. Kadroda ve oynama ihtimali olan bu oyuncular tahmin evreninde kalır. |
| Girdiler | Geçmiş maçlardan oluşturulan oyuncu kartları ve tahmin yapılan maçın ilk yarısından elde edilen veriler. |
| Ana çıktı | Her oyuncunun ikinci yarıda maçta alacağı tahmini süre. |

Bu kararlar **H2 süre modeli → R00 — Hedef ve kapsam** bölümünde görünür. Bölüm varsayılan kapalıdır; yalnız ayrı aç/kapat butonu çalışır. Başlık veya bölümün diğer alanlarına tıklamak açık/kapalı durumunu değiştirmez. Checklist işaretlemesi elle yapılır; kararların sayfaya eklenmesi tek başına R00 kabul kontrollerinin tamamlandığı anlamına gelmez.

### R01 — Kronolojik test protokolü, test tanımları ve Reports

- **Amaç:** Günlük, sezon içi eğitim sınırlarını ve dört sezon test kapsamını kalıcı test/rapor sözleşmesine bağlamak.
- **Nihai önem:** Her model ve ayarın aynı kurallarla karşılaştırılmasını, neyin test edildiğinin anlaşılmasını ve sonuçların kaybolmamasını sağlar.
- **DB/backend:** Sürümlü sabit protokol; yalnız Ridge/Random Forest/CatBoost/EBM ve 5/10/20/sezon penceresini kabul eden değişmez test tanımları; istek anahtarıyla idempotent kayıt; sayfalı liste/detay. Gerçek tamamlanmış test sonuçları için ayrı Reports deposu ve salt okunur liste/detay uçları. Aynı sezon ve `< maç günü` kuralını denetleyen ortak saf yardımcılar.
- **UI:** H2 süre modeli sayfasında yalnız butonla açılan R01 bölümü; başlık/amaç/model/kart penceresi alanlı **Test tanımını kaydet** formu ve kaydedilmiş tanımlar. Ayrı Reports sayfasında yalnız başlık + detay butonu; modalda amaç, ayarlar, toplam/sezon metrikleri. Ayrı model açıklamaları sayfasında dört modelin formülleri ve çalışma mantığı.
- **Çıktı:** Kalıcı test tanımı API/DB/UI, gerçek sonuçlara hazır Reports liste/modalı ve matematik açıklamaları. Kaydedilen tanım bir eğitim işi veya tamamlanmış sonuç değildir; yalnız tanım kaydı oluşturmak rapor üretmez. İlk gerçek test çalışınca sayısal raporu yazılır.
- **Kabul:** Aynı isteğin tekrarı aynı tanımı döndürür, aynı anahtar/farklı içerik reddedilir; geçersiz model/pencere kabul edilmez. Güncel, gelecek ve önceki sezon eğitim satırları sınır testlerinden geçer; Ekim–Aralık 2022 geçmişi Ocak 2023 için uygundur. R01/R00 başlık ve boş alan tıklaması paneli değiştirmez. Reports modalı yalnız gerçek kayıtları gösterir; üretim DB’sine örnek sonuç eklenmez. UI ve API/veritabanı kontrolleri geçer.
- **Bağımlılık:** R00 kararları. Gerçek kaynak okuma/snapshot R02–R03, özellikler R04–R09, takım süresi referansları R11, ilk dört modelli araştırma koşusu R09 öncesi ara çalışma, ayar ve model seçimi R13 kapsamındadır.
- **Uygulama raporu:** [R01 protokol, test tanımı ve raporlama altyapısı](../architecture/h2-sure-modeli-r01-protokol-ve-raporlar.md).

### R02 — Kaynak ve erişilebilirlik envanteri

- **Amaç:** Altı soru için mevcut box-score/kart alanlarını, kapsamlarını ve zaman kanıtlarını eşleştirmek.
- **Nihai önem:** Bulunmayan nedeni uydurmayı ve mevcut bilgiyi tekrar toplamayı önler.
- **DB/backend:** Dört sezonun normal sezon kataloğu ve 01.01.2023 sonrası review dışı maçları; Q1/Q2 süre/temel statları, Q3/Q4 hedef kapsamı, günlük kartların H1/H2 özetleri, dört pencere, örnek sayıları, aynı gün oyuncu eşleşmeleri ve tarih/review kontrolleri. Depth chart kaynak türü/pozisyonları ve manuel düzenler sayılır; `created_at` geçmiş maçtaki öncelik kanıtı sayılmaz. Kaynaklar salt okunur tutarlı bir görünümde incelenir; yalnız ayrı envanter raporu kalıcı yazılır.
- **UI:** Yalnız butonla açılan R02 bölümü; son kaydedilmiş envanter, yeni rapor oluşturma, kısa sezon tablosu ve açılabilir ayrıntılar. Altı sorunun kaynak sözlüğü, arşiv mevcudiyeti ve tarihsel kullanılabilirlik ayrı açıklanır. Reports başlık listesi ve modalı envanter raporunu model sonuçlarından ayırır.
- **Çıktı:** Sürümlü alan/kaynak sözlüğü ve sayısal envanter raporu. Sakatlık nedeni araştırması ve maç içi sakatlık kapsam dışıdır. Yeni kart üretimi, oyuncu-maç snapshot’ı, özellik ağırlığı veya model eğitimi yapılmaz.
- **Kabul:** Her aday özellik için kaynak veya açık gerekçe vardır. Son N oynanmış maç ve son N kadro gözlemi farklı tabanları belgelenir. Geniş kadro arşivi ile ham çeyrek gözlemi aynı payda sayılmaz; eksik satır sıfır olmaz, H1=0 elenmez. Aynı istek anahtarı aynı raporu döndürür; kaynak tabloları değişmez. Gerçek envanter Reports’ta kalıcı açılır, MAE uydurulmaz.
- **Bağımlılık:** R00–R01.
- **Uygulama raporu:** [R02 veri envanteri, kaynak anlamları ve doğrulama](../architecture/h2-sure-modeli-r02-veri-envanteri.md).
- **Tamamlanma:** 12 Kasım 2026. Dört sezon için 59’ar ölçüm, altı sorunun kaynak sözlüğü ve gerçek Reports kaydı üretildi. 4.358 review dışı maçın kapsamı çıkarıldı; ilk sezon günlük seti, yeni oyuncu ilk görünümü, eksik örnek ve tarihsel depth chart sınırları raporlandı. İki maçtaki 12 çeyrek süre sınırı ihlali görünür. 190 izole API/DB, 208 UI testi ve gerçek masaüstü/mobil akışı geçti; 65 kaynak tablosunun sayıları değişmedi. Bu tamamlanma, tüm kaynakların modele hazır olduğu anlamına gelmez; kaynak uyarlamaları R03’te açık.

### R03 öncesi ara geliştirme — Depth chart kontrol çalışma alanı

- **Amaç:** Kullanıcının dört sezondaki 120 takım düzenini anlaşılır, hızlı ve sürümü belli bir akışta inceleyebilmesi.
- **Tamamlanan:** Veri çekme / takım kontrol menüleri ayrıldı; geçmiş işler özet tablo + detay modalına taşındı. Takım düzenleme, ayrı kontrol durumu/notu, sezon ilerlemesi, sonraki kontrol edilmemiş takım ve sürüm değişiminde yeniden kontrol eklendi. Pahalı sorgular toplulaştırıldı; takım maçları chart'tan bağımsız yüklenir.
- **Kullanıcı işi:** Sezon sezon takımları incelemek, gerekli yerleşimleri düzeltip kaydetmek ve ayrıca kontrol durumunu işaretlemek. Bu geliştirme hiçbir takımı otomatik onaylamaz.
- **Tarihsel kullanım:** 14 Kasım kararıyla geçmiş sezonlarda kontrol edilmiş sezonluk sıralama özellik olarak kullanılır. Kullanılan sürüm her maçın arşiv kaydında görülebilir.
- **Kanıt:** [Uygulama, API, ölçüm ve test raporu](../architecture/depth-chart-calisma-alani-ve-performans.md).

### R03 öncesi ara geliştirme — Oyuncu kartları üretim/arşiv ayrımı

- **Amaç:** Kart üretimiyle hazır hesaplamaları incelemeyi ayrı, anlaşılır ve ihtiyaç kadar veri yükleyen akışlar yapmak.
- **Tamamlanan:** Veri yönetiminde kart üretimi; Oyuncu kartlarında ayrı sabit sezon/günlük/tarihsel arşivler. Çalışma detayları modalda, yayın/oyuncu listeleri sayfalı, tarihsel set/gün/oyuncu görünümü aşamalı açılır. İş sayaçları toplu sorgulanır; oyuncu sayfası bütün manifesti indirmez.
- **Nihai önem:** Araştırmada kullanılacak mevcut kart sürümleri doğru yayın, sezon ve kesim günüyle incelenebilir. Yanlış yayın bağlantısı reddedilir; önceki sezon referansı kendi yayınından açılır.
- **Sınır:** Kart hesaplamaları, pencereler, kaynak veri ve yayınlar korunur; yeni üretim yapılmaz. Bu arayüz çalışması R03 snapshot veya kronolojik kaynak uyarlamasını tamamlamaz.
- **Kanıt:** [Uygulama, API, ölçüm ve test raporu](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md).

### R03 — Ortak oyuncu-maç veri seti ve sürümlü snapshot

- **Amaç:** Bütün araştırmaları aynı, devre anında dondurulmuş oyuncu evreni üzerinde çalıştırmak.
- **Nihai önem:** Farklı deneylerde değişen adaylar ve kalite dışlamaları nedeniyle oluşan sahte kazancı engeller.
- **DB/backend:** Özellik/aday snapshot'ı ile hedefi ayrı üret; kaynak hash'leri ve hariç tutma gerekçeleri. Ortak üreticiden tek maç ve toplu veri üretimi.
- **UI:** Maç/oyuncu kapsam tablosu; eksik, sıfır ve aday dışı durumların açıklaması.
- **Çıktı:** Tek maçlık teknik kontrol ve onaylanan dört sezonun tamamı için sürümlü veri manifestleri; aylık/haftalık örnek seçimi test kapsamının yerine geçmez. R02’de görülen ilk sezon günlük kart erişimi, ilk sezon görünümü ve depth chart tarihsel geçerliliği için kaynak uyarlamaları burada uygulanır.
- **Kabul:** Q3/Q4, final katılımı veya sonraki maç değiştirildiğinde aynı maçın girdisi/tahmini değişmez. H1=0 aday korunur. Aynı snapshot tekrarında hash aynıdır. Etiket okunmadan tahmin kalıcıdır.
- **Bağımlılık:** R02.

- **Tamamlanma (14 Kasım 2026):** Tek maç ve dört sezon raporları üretildi. 4.356 değerlendirme maçında 93.219 oyuncu-maç kaydı ve ayrı H2 hedefi, dönem öncesinde 545 uygun maçta 11.600 geçmiş kaydı saklandı. R04 ile birlikte ham çeyrek tablolarındaki uygun yedekleri içeren yeni R03 yayını hazırlandı. Sonraki deneylerde bu yeni yayın kullanılır. [Uygulama ve doğrulama](../architecture/h2-sure-modeli-r03-devre-kayitlari.md).

### R04 — H01 geçmiş H1/H2 süreleri ve depth chart sırası

- **Amaç.** Devredeki oyuncunun H1 süresine yakın geçmiş maçlarda ikinci yarıda ne kadar oynadığını ve bu çıkarımın kaç gözleme dayandığını göstermek.
- **Nihai önemi.** Oyuncunun kendi genel ortalaması, benzer koşullardaki ortalaması ve gerçekleşen süre yan yana okunabilir. Bu üç değer sonraki araştırmalarda H1 bilgisinin katkısını ölçmeye temel oluşturur.
- **Veri ve hesap.** R03 dört sezon yayını sabitlenir. Oyuncunun aynı sezon içindeki önceki maç günleri kullanılır. Sezon içi ve son 5/10/20 aday maçın H1/H2 ortalaması, ortancası, yayılımı, oynama oranı ve oynadığında H2 ortalaması hesaplanır. Maç öncesi kart özetleri kendi örnek sayıları ve ağırlıklı süreleriyle gösterilir.
- **Analiz sırası.** Önce pozisyonlardaki birinci tercihler incelenir. İkinci tercihler için önündeki oyuncunun kadroda olduğu ve olmadığı geçmiş maçlar ayrılır. Diğer sıralar ve takımın gerçekleşen Q3+Q4 süreleri aynı raporda bulunur.
- **Kabul.** Başlangıç ayarları H1 için ±1 dakika ve en az 5 geçerli geçmiş maçtır. Tam 0:00 H1 ayrı eşleşir. H2 sıfırı geçerli bir sonuçtur. Örnek yetersizken geçmiş kayıtlar ve varsa genel ortalama görülebilir. Güncel maçın H2’si ve aynı günkü diğer maçlar beklentinin hesabına giremez.
- **Çıktı.** H2 süre modeli sayfasında ayarlanabilir dört sezon analizi, Reports’ta kalıcı rapor, sezon/takım/maç/oyuncu incelemesi ve geçmiş maç noktaları. R06, güncel H1 bilgisinin tahmin hatasına katkısını inceleyecek.
- **14 Kasım 2026 tarihinde tamamlandı.** 4.356 maç ve 110.942 oyuncu-maç incelendi. 63.457 kayıtta beklenti üretildi. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r04-h1-h2-rol-analizi.md).

### R05 — H02: trend, takım dönemi ve kadro fırsatı

- **Amaç:** Yakın ortalamaya ek olarak süre yönünü ve hangi kadro koşullarıyla birlikte değiştiğini ölçmek.
- **Nihai önem:** Geçici eksiklikle gelen süreyi kalıcı rol artışı sanıp geleceğe taşımayı azaltır.
- **DB/backend:** Ayrı H1/H2 trend eğimi, kısa/uzun farkı, ilk beş sıklığı, mevcut takımda geçen maçlar; geçmiş rolü yüksek eksik takım arkadaşları ve güvenilir pozisyon/rol örtüşmesi. Belirsiz eksiklik nedeni ayrı kalır.
- **UI:** Süre eğrisi üzerine yalnız doğrulanmış olay işaretleri; eksik varken/yokken karşılaştırma.
- **Çıktı:** Trend/rol/kadro özellik grubu; geçici fırsat yorumunun kanıt düzeyi.
- **Kabul:** Rol ve “as oyuncu” tanımı maçtan önceki veriden türetilir. Oyuncunun gelecekte geri dönmesi bugünkü özelliğe giremez. Sadece yakın ortalama üzerine ek fayda ölçülür; sakatlık kanıtı yokken nedensel sakatlık etiketi üretilmez.
- **Bağımlılık:** R04; olay kaynağı edinmek bu aşamanın tamamını bloke etmez, ilgili alt özellik kapsamı raporlanır.

**14 Kasım 2026 tarihinde tamamlandı.** Takım dönemleri, son 5/10/20 maçın H1 ve H2 eğimi, ilk beş ve kadro durumu, eşleştirilmiş hata karşılaştırmaları ve üç transfer uyum hızı ölçüldü. [Uygulama ve sonuçlar](../architecture/h2-sure-modeli-r05-sure-trendi-ve-transfer.md).

### R06 — H03: bu maçın H1 sapması ve Q1/Q2 düzeni

- **Amaç:** Güncel H1'in oyuncunun alışılmış kullanımından ne kadar farklı olduğunu ölçmek.
- **Nihai önem:** Aynı 12 dakikanın farklı oyuncu/rol koşullarında farklı anlamını temsil eder.
- **DB/backend:** `deltaH1 = currentH1 - pastExpectedH1`; yeterli geçmişte yayılıma göre standart sapma; ayrı Q1/Q2 süreleri ve farkları. Çok küçük yayılım/örnekte bölme güvenli ve açık kurallıdır.
- **UI:** Normal aralık, güncel süre ve sapma; benzer geçmiş koşullardaki H2 dağılımı.
- **Çıktı:** H1 sapma grubu ve rol/kadro koşullu ilişki raporu.
- **Kabul:** Ham H1 ve geçmiş rol biliniyorken ek fayda ölçülür. “Fazla H1 mutlaka fazla H2” kuralı dayatılmaz. H1=0 için oran taşması yoktur; güncel maç geçmiş ortalamaya dahil değildir.
- **Bağımlılık:** R04–R05.

**Uygulandı.** H1 sapması ve Q1/Q2 dağılımı 100.338 ortak oyuncu-maçta ham H1 ve rol karşılaştırmasının hatasını toplam 0,77 saniye azalttı. En kapsamlı R06 sürümü ile R05 arasında ortak 76.164 kayıtta yalnız 0,03 saniye fark ölçüldü. Ayrı Reports kaydı, R05 hatasının devre skor farkı büyüdükçe ilk beş ve yedeklerde nasıl yön değiştirdiğini gösterir. [İki rapor ve doğrulama](../architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md).

### R06 sonrasında ortak karşılaştırma düzeni

R06'da devre farkı 1–5 sayıyken ilk beşin H2 süresi ortalama 36 saniye eksik, 21+ sayıyken 195 saniye fazla tahmin edildi. İlk yarıda oynamayan yedeklerde aynı iki aralıkta ortalama hata +38 ve −202 saniyeydi. Bu değerler sonraki deneyler için başlangıç ölçümüdür. [R06 sonuçları ve arşiv kimlikleri](../architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md)

- **Referans ve kapsam.** Dondurulmuş R05 birleşik tahminini (rol ağırlığı 5) ve R06'nın kullandığı R03 kaynağını esas al. R06'da 110.942 aday oyuncu-maçın 79.201'inde R05 ile karşılaştırma yapılabildi. Her yeni özellik için aynı öğreniciyi özellik kapalı ve açık olarak çalıştır. İki sürümün ortak oyuncu-maçlarındaki değişimi, ayrıca R05 ile ortak kapsamdaki sonucu göster. Her karşılaştırmanın paydasını ve kapsam dışında kalan kayıtları yaz.
- **Zaman sınırı.** Dört sezonu Bölüm 3'teki günlük protokolle, 1 Ocak 2023'ten itibaren değerlendir. Günün maçları başlamadan önceki geçmiş ile güncel maçın Q1/Q2 bilgilerini kullan. H2 tahminini kaydet, sonra gerçekleşen Q3+Q4 ile karşılaştır.
- **Oyuncu ve skor grupları.** Fiilen ilk beşte başlayanlar, H1'de oynayan yedekler ve H1'i 0:00 olan yedekler ayrı gösterilir. Durumu bilinmeyenler ayrı sayılır. Devredeki mutlak fark aralıkları beraberlik, 1–5, 6–10, 11–15, 16–20 ve 21+ sayıdır. Her aralıkta oyuncunun takımının önde veya geride oluşu korunur. Eksik skor ayrı sayılır.
- **Reports çıktısı.** Toplamda, her sezonda ve ilgili alt gruplarda farklı maç sayısı ile oyuncu-maç sayısını ver. Ortalama mutlak hata (MAE) hatanın büyüklüğünü, ortalama işaretli hata (tahmin eksi gerçekleşen H2) yönünü gösterir. Düşük, yüksek ve eşit tahmin oranlarını ayrıca göster. Yöntemler arasındaki farkın belirsizliğini hesaplarken aynı maçın oyuncularını birlikte tut.

### R07 — H04: faul yükü ve etkileşimler

- **Soru.** Benzer H1 süresi ve roldeki oyuncular arasında daha çok kişisel faul yapanın H2 süresi değişiyor mu? Örneğin ilk beşte başlayıp ilk yarıda benzer dakika alan oyuncuların 1 ve 3 faulle devreye girdikleri maçları incele.
- **Veri ve deney.** R03'ten H1 kişisel faul toplamını ve Q1/Q2 dağılımını al. H1 süresi, geçmiş rol ve kadro koşullarını sabit tutarak faul bilgisini ekle. Faul sayısını doğrudan kullanmayı ve belirli bir faul düzeyinden sonra ilişkinin değişmesine izin vermeyi karşılaştır.
- **H2 ekranı ve Reports.** Faul düzeyi ve rol bazında gerçekleşen H2, tahmin, örnek sayısı ve hata değişimini göster. Devre farkı burada sonuç filtresidir. Örneğin faul bilgisinin ilk beşteki eksik tahmini yakın maçlarda azaltıp azaltmadığı görülebilmeli.
- **Kabul ve bağımlılık.** R04–R06 üzerine kurulur. Ortak örneklemde faul bilgisinin ek katkısı ve sezonlar arasındaki tutarlılığı ölçülür. Yüksek faullü bir grupta az maç varsa sayı ve belirsizlik birlikte gösterilir.

**15 Kasım 2026 tarihinde tamamlandı.** Benzer H1 ve rolde 3 faul ile 1 faul arasındaki gerçekleşen H2 farkı +55,8 saniye, aynı oyuncu ve takım da eşleştirildiğinde −6,7 saniye oldu. Faul düzeyi ve çeyrek dağılımı faulsüz modele göre MAE’yi 0,24 saniye azalttı. R05 ile ortak kapsamda R05 daha düşük hata verdi. [Dört sezonluk sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r07-fauller-ve-devre-farki.md).

### R08 — H05: ilk yarı performansı ve oyuncunun kendi normali

- **Soru.** Oyuncu ilk yarıda aldığı süreye göre kendi alışılmış üretimini aştığında H2 beklentisi değişiyor mu? Ribaund, top çalma veya asistteki sıra dışı bir ilk yarı da incelenir.
- **Veri ve deney.** H1 sayı, saha içi şut, üçlük ve serbest atış isabet/denemeleri, hücum/savunma ribaundu, asist, top çalma, blok ve top kaybını kullan. Örneğin beklenen ribaundu güncel H1 dakikası × oyuncunun geçmiş dakika başı ribaundu olarak hesapla. Gözlenen eksi beklenen değer sapmadır. Aynı temel tahmine sırayla ham istatistikleri, yalnız kişisel sapmaları ve ikisini birlikte ekleyerek karşılaştır. Faul bilgisinin kullanımı tüm sürümlerde aynı olsun.
- **H2 ekranı ve Reports.** İstatistik başına beklenen, gerçekleşen ve sapmayı göster. Hücum, top kullanımı, ribaund ve savunma gruplarının ek katkısını sezon ve devre farkı bazında raporla. Özellikle yakın maçlarda ilk beşin düşük tahmin oranı ile MAE'yi birlikte incele.
- **Kabul ve bağımlılık.** R04 ve R06'ya dayanır. Kişisel norm yalnız geçmişten hesaplanır. Şut yüzdelerinde deneme sayısı, az dakikada oranların oynaklığı ve H1'in sıfır olduğu maçlar hesaba katılır. Aynı olayı sayan toplam ve alt kalemler kontrol edilir. Bileşik puan denenirse ağırlıkları geçmişten öğrenilir ve katkısı ayrı ölçülür.

**15 Kasım 2026 tarihinde tamamlandı.** Ham istatistikler dört sezonda da temel tahminin hatasını azalttı. Dört kart penceresinden kişisel sapmaları da eklemek, ham istatistikleri tek başına kullanmaya göre ortalama mutlak hatayı 0,280 sn artırdı. İlk beşin hata yönü devre farkıyla değişmeye devam etti. [R08 sonuçları](../architecture/h2-sure-modeli-r08-ilk-yari-performansi.md).

### R09 öncesi · R04–R08 araştırmalarında dört modeli karşılaştırma

Her adımın kendi girdileriyle Ridge, Random Forest, CatBoost ve EBM eğitilir. Aynı adımın tüm sürümleri ve dört modeli ortak geçmiş kayıtlarını kullanır. Başarı tablosunun paydası o adımın bütün sürümlerinde tahmin üretilmiş oyuncu-maçlardır. Kapsam ve arşivlenmiş R04/R05 tahminleri ayrıca gösterilir. Adımların temel girdileri farklıdır. Araştırma tablosunda her hücre kendi örnek sayısıyla okunur.

Model Karşılaştırma sayfası ayarlanabilir bir dört sezon koşusu başlatır. Adım, girdi sürümü, sezon, oyuncu grubu ve devre farkı seçimleriyle mutlak hata, ek bilginin katkısı, hata yönü ve maç bazında belirsizlik incelenir. Her deney ve karşılaştırma çalışması Reports arşivine bağlanır. [Dört modelin karşılaştırması](../architecture/h2-sure-modeli-r04-r08-model-karsilastirma.md).

### R09 — H06: devre skor farkı ve oyuncu rolü

- **Soru.** R06'da gözlenen hata yönü değişimini devre anında kullanmak sonraki maçların tahminini iyileştiriyor mu?
- **Veri ve deney.** Ridge, Random Forest, CatBoost ve EBM için, aynı oyuncu-maçlarda üç sürümü karşılaştır. Birincisi H1 ve rolü içeren temel tahmindir. İkincisi buna takım açısından devre farkının yönünü ve büyüklüğünü ekler. Üçüncüsü farkın etkisinin role göre değişmesini öğrenir. R07/R08'den kullanılan girdiler üçünde de aynı tutulur. Farka sabit dakika düzeltmesi uygulamak yerine bu ilişkiyi her tahmin gününden önceki maçlarda öğren.
- **Geçmiş Q4 kullanımı.** Üçüncü sürümü, oyuncunun aynı takım dönemindeki önceki maçlarda Q4'e katılma sıklığı ve ortalama Q4 süresi eklenmiş haliyle ayrıca karşılaştır. Bu göstergeler son çeyrekteki kullanımı ölçer. Bu maçın Q4'ü, maç sonu farkı ve maçın sonradan yakın bitmesi yalnız sonuç verisidir. Sezonluk depth chart ayrı rol kaynağı olarak Bölüm 3'teki karara tabidir.
- **H2 ekranı ve Reports.** Oyuncu grubu × devre farkı tablosunda üç sürümün hata büyüklüğünü, yönünü ve Q4 geçmişinin ek katkısını göster. Önde ve geride olan takımlar ayrı seçilebilsin.
- **Kabul ve bağımlılık.** R04–R06 rol bilgisi ve R06 devre farkı raporu referanstır. Özellikle yakın maçlarda ilk beşin ve açık farkta H1'i sıfır yedeklerin hatasını kontrol et. Kazancın diğer gruplardaki hata artışı ve dört sezonun sonuçlarıyla birlikte görülebilmesi gerekir.

**16 Kasım 2026 tarihinde tamamlandı.** Dört modelin her biri için dört girdi sürümü, aynı 110.785 oyuncu-maç üzerinde karşılaştırıldı. Her günden önce aynı sezonla yeniden eğitim yapıldı. Q4 penceresi, oyuncunun aynı takımdaki son dört kadro kaydıdır. H2’de en az 18 dakika oynayanlar için en az 180 saniyelik eksik tahmin sayısı ve oranı arşivlendi. Devrede seçilebilen ikinci grupta her modelin temel tahminiyle en az 18 dakika beklediği oyuncular izleniyor. Tam koşu, 16 deney raporu ve bağımsız doğrulama R09 sonuçlarına bağlıdır. [R09 sonuçları](../architecture/h2-sure-modeli-r09-devre-farki-rol-q4.md).

### R10 — Altı araştırma raporu ve inceleme UI'ı

- **Amaç:** Özellikleri eğitime sokmadan önce veri kapsamı, ilişki şekli ve hipotezleri görünür yapmak.
- **Nihai önem:** Sadece genel bir korelasyon tablosuyla karar vermeyi engeller; soruya dayalı araştırmayı arşivler.
- **DB/backend:** Soru kimliği, veri/özellik sürümü, örnek/eksik sayıları, gruplar, ilişki özetleri ve belirsizlikleri rapor artifact'ı olarak sakla. Oyuncunun kendi normalinden değişim ile oyuncular arası farkı ayrı hesapla.
- **UI:** Altı raporun sayfalı listesi; ilişki grafikleri, rol filtreleri, dönemler, minimum örnek açıklaması, formüller. Grafikler hedefi araştırma için okuyabilir; özellik üretim hattına bu veriler geri dönmez.
- **Çıktı:** H01–H06 ilk araştırma raporları ve önceden tanımlanmış sınırlı aday özellik listesi.
- **Kabul:** Her soruda “kaç gözlem?”, “hangi koşul?”, “ne kadar belirsiz?”, “gelecek tahminde test edilecek hipotez?” cevaplanır. Rapor seçilen testin dört sezon kapsamını ve başlangıç kesimini gösterir; gerçek tahmin girdisine gelecek hedef bilgisi eklemez. Uygulama aşamasında katkı henüz ölçülmediyse açıkça belirtilir.
- **Bağımlılık:** R04–R09.

**16 Kasım 2026 tarihinde tamamlandı.** Altı araştırma için dört modelde beklenen süre ile ortalama gerçekleşen H2, hatanın yönü ve büyüklüğü ve maç bazında belirsizlik yayımlandı. İkişer dakikalık grafik aralıkları, modelin devredeki tahminine göre oluşturulur. Her soru için oyuncunun kendi değişimi, oyuncu–takım–sezon ortalamaları arasındaki fark, eşlenmiş girdi katkısı ve sonraki deney ayrı gösterilir. R12 aday listesi sekiz bilgi grubu içerir. [R10 araştırma sonuçları](../architecture/h2-sure-modeli-r10-arastirma-sentezi.md).

### R11 — Referanslar ve ortak takım dakika dağıtımı

- **Amaç:** Öğrenen modellerin aşması gereken basit, aynı koşullarda çalışan referansları kurmak.
- **Nihai önem:** Karmaşık modelin yalnız basit H1/geçmiş karışımını tekrar etmesini başarı saymayı önler.
- **DB/backend.** Eski referans kurallarını güncel R03 kadrolarıyla hesapla. B0 eski H1/yedek başlangıcını, B1 son 10 uygun kadro gözlemi ve tarihsel rol yedeklerini kullanır. B2’nin tarihsel ağırlığı %75 H1 ve %25 B1 olarak sabittir. R09 tam girdi sürümünün dört öğrenen modeli için aynı takım tahsisini uygula.
- **UI:** Referans denklemleri, parametreler, kaynak/yedek durumu, ham ve tahsis sonrası süreler.
- **Çıktı.** Sürümlü referans ve tahsis ayarları, dört sezonun aynı kadro üzerinde ham ve dağıtılmış süre karşılaştırması.
- **Kabul:** Saniye cinsinden `0 <= m_i <= 1440`, takım toplamı `7200`. Kesin uygunsuz/senaryoda oynamayan oyuncu zorla pozitif yapılmaz. Uygun oyuncu sayısı beşten azsa açık başarısızlık/önceden tanımlı geri dönüş. Yuvarlamada toplam korunur. Tahsis öncesi ve sonrası hata ayrı ölçülür.
- **Bağımlılık:** R03–R04, R01.

**16 Kasım 2026 tarihinde tamamlandı.** Tarihsel %75 H1 ağırlığı yeniden seçilmeden kullanıldı. 4.350 ortak maçta, 110.785 oyuncu-maç için yedi yöntemin ham ve dağıtılmış hataları arşivlendi. Dağıtılmış Ridge MAE 173,49 sn, B2 MAE 174,29 sn. Eşlenmiş farkın yaklaşık %95 aralığı −0,26 ile +1,88 sn. [R11 sonuçları](../architecture/h2-sure-modeli-r11-referanslar-ve-takim-dakikalari.md).

### R12 — Özelliklerin kontrollü ekleme/çıkarma deneyleri

- **Amaç:** Hangi bilgi grubunun diğerleri varken sonraki maçlarda faydalı olduğunu belirlemek.
- **Nihai önem:** Korelasyonu model değerinden ayırır; gereksiz özellikleri ve veri toplama maliyetini sınırlar.
- **DB/backend:** Geçmiş rol + mevcut H1 temelinden ayrı grup ekleme; tam modelden tek grup çıkarma; aynı eğitim/test evreni, yedek politikası ve öğrenici kapasitesi. Sabit ekleme sırasının katkı dağılımını etkilemesini çıkarmayla kontrol et.
- **UI:** Grup, denenen temsil, ileri MAE/RMSE farkı, güven aralığı, dönem tutarlılığı ve model/yedek kullanım oranı tablosu.
- **Çıktı:** Tutulan/elenen/kararsız özellik grupları ve gerekçeleri.
- **Kabul:** Kart grubu için az-geçmiş oyuncularını dışlayıp H1 modelinde tutarak sahte özellik karşılaştırması yapılmaz. Ortak evrende kontrollü araştırma ile tüm adayları kapsayan gerçek kullanım sonucu ayrı gösterilir. Korelasyon/katsayı/tek önem grafiği tek başına seçim kuralı değildir. İlk doğrusal öğrenicide faydasız görünen grup kalıcı olarak elenmeden sınırlı etkileşim/doğrusal olmayan kontrol yapılır; belirsiz gruplar R13'e taşınır.
- **Bağımlılık:** R10–R11. R04–R08 için ölçülen dört modelli ekleme sonuçları R12’deki tam modelden çıkarma deneylerine başlangıç oluşturur.

**16 Kasım 2026 tarihinde tamamlandı.** R12’de 29 girdi sürümü, model başına 16 grup ve 11 bileşen karşılaştırması oluşturdu. R13’te güncel H1, kişisel H1 süre sapması/çeyrek dağılımı ve devre farkı/rol grupları tutuluyor. Kişisel üretim sapmaları elendi. Trend/kadro/transfer, fauller, ham H1 üretimi ve geçmiş Q4 için sonuç kararsız. [Yöntem, kararlar ve bağımsız kontroller](../architecture/h2-sure-modeli-r12-bilgi-gruplari.md).

### R13 — Model ayarları ve nihai model ailesi karşılaştırması

R04–R08 araştırma koşuları dört modelin başlangıç ayarlarını ölçer. R13’te R12’den gelen seçilmiş özellikler, R11 takım süresi tahsisi ve geçmiş günlerle sınırlı ayar seçimi birlikte değerlendirilir. Model Karşılaştırma ekranı bu kayıtları göstermek için genişletilir.

- **Amaç:** Faydalı bilgilerin doğrusal olmayan ilişkilerini gereksiz karmaşıklık olmadan yakalamak.
- **Nihai önem:** Özellik başarısı ile algoritma başarısını ayrıştırır; az veride oyuncu başına aşırı öğrenmeyi azaltır.
- **DB/backend:** Kullanıcı onaylı dört aday ayrı ayrı çalıştırılır: Ridge, Random Forest, CatBoost ve EBM. Ortak girdi/çıktı sözleşmesi kullanılır; her modelin ayarları, sürümü, tahminleri ve sonuçları kendi deneyine bağlanır. Oyuncuya özgü geçmiş özellikleri olan ortak model başlangıçtır; oyuncu başına ayrı model zorunlu değildir.
- **UI:** Dört modelin açık adları, izin verilen parametreleri ve arama bütçesi gösterilir. Her deneyin açıklaması ve sayısal sonuçları Reports sayfasındaki kendi raporunda bulunur.
- **Çıktı:** Dört model için ayrı deney/raporlar, aynı özellik/veri/tahsis koşullarında karşılaştırma ve seçilen modelin gerekçesi.
- **Kabul:** Daha karmaşık model yalnız dönemler arası ek kazançla seçilir. Model ve ayar seçimi koşu başında kaydedilir; her değişiklik ayrı test ve rapor oluşturur. Tam ve seçilmiş özellik kümeleri geleceğe kapalı aynı seçim protokolünde karşılaştırılarak doğrusal modelde görünmeyen etkileşim faydası kontrol edilir. Sıfır/az geçmiş/yeni takım durumları ve B2 yedeğine düşen oranlar ayrı raporlanır.
- **Bağımlılık:** R12.

**16 Kasım 2026 tarihinde tamamlandı.** Dört modelin üç girdi kümesi ve üçer ayarı dört sezonda günlük eğitildi. Aynı sezonun önceki günlerinden ayar seçildi. 49 deney raporu yayımlandı. En düşük gözlenen hata CatBoost/genişte 171,09 saniye, CatBoost/çekirdekte 171,46 saniye. Genişin 0,37 saniyelik ek kazancının aralığı sıfırı kapsıyor. R14 için daha geniş doğrudan tahmin kapsamı ve daha az girdisiyle CatBoost/çekirdek önerildi. Günlük model/küme/ayar seçimi 171,59 saniye verdi. [Sonuçlar ve bağımsız kontroller](../architecture/h2-sure-modeli-r13-model-ayarlari.md).

#### Onaylanan ilk model karşılaştırma listesi

| Model | Karşılaştırmadaki rolü |
| --- | --- |
| **Ridge** | Açıklanabilir doğrusal regresyon karşılaştırması. |
| **Random Forest** | Birçok ağacın ortak tahminiyle koşullara göre değişen ilişkileri öğrenen aday. |
| **CatBoost** | Öncelikli ağaç tabanlı aday; nihai seçim sonuçlarla yapılır. |
| **EBM — Explainable Boosting Machine** | Esnek ilişkileri daha okunabilir özellik etkileri ve seçilmiş etkileşimlerle inceleyen aday. |

Bu dört model, aynı özellik kümesi, maçlar, oyuncular, review dışlama kuralları ve takım dakika tahsisiyle ayrı deneyler olarak karşılaştırılır. Algoritma karşılaştırması sırasında özellik seçimi değiştirilmez; farklı özellik deneyleri ayrı kaydedilir. Her model ve ayar kombinasyonu kendi raporunu üretir. Dört modelin R04–R08 uygulaması R09 öncesi ara çalışmada yer alır. R13 kabulü, seçilmiş özellikler ve takım tahsisiyle alınan sonuçlara bağlıdır.

### R14 — Süre gruplarında hata incelemesi, rol ve iki aşamalı süre modeli

- **Amaç.** Geçmişte farklı miktarda süre alan oyuncuların H2 ortalama mutlak hatasını, fazla/eksik/tam eşleşme oranlarını mevcut tahminlerden ölç. Bulgularla rol bilgisi ve iki aşamalı modelin hangi koşullarda fayda sağladığını test et.
- **İlk teslimat.** R04–R13 tahmin kaynakları ve dört model için geçmiş süre grupları inceleme alanı. Gruplama aynı takım ve sezonda yalnız önceki NBA günlerindeki geçerli kadro maçlarının H1+H2 ortalamasını kullanır. Geçerli sıfırlar dahil, eksik geçmiş ayrı görünür. Sezon içi ve son 5/10/20 pencere seçenekleri sunulur.
- **Grup ve sıra.** Başlangıçta 8 dakikalık gösterim dilimleri, UI'dan değiştirilebilir X–Y sınırları, tekil 1., 2., 3.… sıra ve kümülatif ilk k görünümü. Eşit süre ortalamaları aynı sırayı paylaşır. Depth chart ilk beş ve gerçek maç ilk beş etiketi ayrıca gösterilir.
- **Ana ölçümler.** Oyuncu-maç sayısı, H2 MAE, fazla tahmin yüzdesi, eksik tahmin yüzdesi ve tam eşleşme yüzdesi. Ayrıntıda hata büyüklükleri, işaretli hata, destek ve belirsizlik yer alır. Ana hedef MAE azalmasıdır.
- **UI.** H2 sayfasında ayrı butonla açılan R14 bölümü. Süre grupları, takım içi sıra, oyuncu-maç ayrıntıları ve model deneyleri seçilerek incelenir. MAE grafiği ile yüzde dağılımı birlikte gösterilir. Deney/model/sezon/takım, ham veya dağıtılmış tahmin, devre farkı ve H1 filtreleri desteklenir. Ayrıntılar sayfalı ve kullanıcı seçimiyle yüklenir.
- **DB/backend.** Kaynak deneylere bağlanan katalog, sürümlü geçmiş süre/sıra hesabı ve tekrar üretilebilir ölçüm raporu kur. Model farkını aynı hedef ve aynı oyuncu-maçlarda ölç. Ham/dağıtılmış ve B2/doğrudan model kapsamları açıkça gösterilir. Arşiv incelemesi hazır tahminlerden hesaplanır.
- **Rol deneyleri.** Dört öğrenicide aynı girdilere geçmiş süre sırası ve takım içi süre payını eklemeyi test et. Gerekçeli gruba özel düzeltme adaylarında eşik ve katsayı yalnız önceki doğrulama sonuçlarından seçilir.
- **İki aşamalı model.** Dört model ailesinde `P(H2 > 0 | X) × E[H2 | H2 > 0, X]` yapısını tek süre tahminiyle karşılaştır. Olasılık bütün adaylardan, koşullu süre geçmişte H2'si pozitif kayıtlardan öğrenilir. Devre farkı iki aşamada da yok, yalnız olasılıkta, yalnız sürede ve ikisinde birlikte sınanır. Günlük eğitim/ayar seçimi ve kalibrasyon aynı sezonun önceki günlerine dayanır.
- **Belirsizlik.** Uygun katılım ve 0–24 dakika oyuncu sınırıyla her ortak senaryoda 120 takım dakikasını sağla. Olasılık ve P10/P50/P90 değerlerini tutarlı senaryolardan üret. Dağıtım sonrası kalibrasyon ve P10–P90 kapsaması, başlangıç hedefi %80 ±5 yüzde puanı ve aralık genişliği birlikte raporlanır.
- **Reports ve kabul.** İnceleme raporu ile her yeni deney başlık listesi ve modal detayla yayımlanır. Gruplama gelecek veya aynı gün verisini kullanmaz. Yüzdeler kaynak hassasiyetinde hesaplanır ve yuvarlama dışında toplam %100'dür. Kapsam, B2 kullanımı ve ortak örneklem eşleşir. Bütün teslimatlar kabul edilince R14 tamamlanır.
- **Bağımlılık.** R03 kaynakları, R04–R13 tahmin arşivleri ve R11 takım dağıtımı. [Adımlar, ekranlar, hesap sözleşmesi ve kabul checklist'i](h2-sure-modeli-r14-gelistirme-plani.md).

**16 Kasım 2026 tarihinde ilk bölüm tamamlandı.** 276 kaynağın 30.619.992 tahmin satırı ve 443.768 geçmiş süre/sıra kaydı yayımlandı. H2 ve Reports'ta dinamik süre grupları, tekil sıra ve ilk k incelemesi, MAE/yüzde grafikleri, eşlenmiş deney karşılaştırması ve sayfalı ayrıntılar hazır. 821 izole API/DB kontrolü, 263 UI testi ve bağımsız sayısal kontroller geçti. [İlk bölümün sonuçları ve kanıtları](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md).

**16 Kasım 2026 tarihinde ikinci bölüm de tamamlandı.** Dört ailede 10 yöntem, 13.896 günlük eğitim paketi, 4.437.680 tahmin ve 41 yeni rapor yayımlandı. CatBoost grup düzeltmesinde MAE 171,46 saniyeden 168,35 saniyeye indi. 112 bağımsız eğitim, bütün kalibrasyon seçimleri, 17.215.488 takım senaryosu, 882 izole API/DB kontrolü ve gerçek UI akışı doğrulandı. Kazanç sınırlı; nihai model kabulü R16–R17 kapsamındadır. [İkinci bölümün sonuçları ve karar kaydı](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).

### R15 — Deney yönetimi ve anlaşılır UI

- **Amaç:** Kullanıcının kontrollü ayar değiştirerek öğrenme/karşılaştırma döngüsünü uçtan uca yürütebilmesi.
- **Nihai önem:** Deneyleri tekrarlanabilir karar kayıtlarına dönüştürür ve yanlış dönem/evren karşılaştırmasını önler.
- **DB/backend:** Değişmez deney ayarı, idempotency, kalıcı iş, iptal/tekrar/restart, sahiplik ve eşzamanlılık; sayfalı özet/detay/karşılaştırma/export. Aynı veri/etiket/oyuncu evreni kontrolü olmayan karşılaştırma açıkça reddedilir veya ortak kesim ayrı deney olarak tanımlanır.
- **UI:** Yeni/kopyala/çalıştır/iptal/tekrar; geçmiş pencere, özellik grupları, yeniden eğitim, aday/yedek, algoritma ve sınırlı arama ayarları. Tarihsel sızıntıya izin veren ayar yoktur. Özellik formülü değişikliği yeni sürüm gerektirir.
- **Çıktı:** Araştırma → deney → karşılaştırma → karar → yayımlanmış rapor akışı; Markdown/JSON dışa aktarımı.
- **Kabul:** Yenileme/restart ilerlemeyi kaybettirmez. Bütün model ayarları UI'dan anlaşılır açıklamayla yönetilir. Ayrıntılar ayrı sayfa veya açılır bölümde; masaüstü/mobil akış test edilir. “Yeniden eğitim” her maç gününün ardından aynı sezon geçmişinden ağırlık/ağaçların yeniden öğrenilmesi olarak açıklanır. R01’deki kayıt ve Reports ekranları bu aşamada gerçek yürütme, iptal, tekrar ve model karşılaştırmasına bağlanır.
- **Bağımlılık:** Temel liste/iş akışı R01'den itibaren artımlı; son kabul R12–R14 sonrası.

### R16 — Tam sezon, dayanıklılık ve seçim kararı

- **Amaç:** Küçük kontrol örneklerindeki sonucu tam geliştirme kapsamına ve işletim koşullarına taşımak.
- **Nihai önem:** Bir haftada iyi görünen veya çoğunlukla B2 yedeği kullanan deneyi güçlü model sanmayı önler.
- **DB/backend:** Tek maç → kısa kontrol aralığı → tam sezon → dört sezon; bellek, çalışma süresi, sorgu ve çıktı hacmi ölçümü. Maç/gün bloklarıyla eşleştirilmiş hata farkı güven aralıkları; haftalık bloklarla duyarlılık.
- **UI:** Kapsam, atlama nedeni, model/yedek oranı, kritik grup ve dönem sonuçları; karşılaştırılabilir deneyler listesi.
- **Çıktı:** Seçim/ret raporu, hata örnekleri, kod/veri/model sürümleri ve koşunun sabit protokolü.
- **Kabul:** Bölüm 6'daki eşikler önceden kayıtlıdır. Kaynaklar değişmeden aynı koşu tekrar üretilir. Kuyruk/iptal/kurtarma testleri ve API/UI testleri geçer. Performans hedefleri ilk ölçek ölçümünde kaynak bütçesiyle belirlenir, sonuç sonrasında başarıyı kolaylaştırmak için değiştirilmez.
- **Bağımlılık:** R15.

R16 kabul raporları R14'ün geçmiş süre gruplarını, tekil takım sıralarını ve ilk k gruplarını da kullanır. Her grupta MAE, fazla/eksik/tam eşleşme oranları, destek ve B2 kullanımı gösterilir. Grup sınırı ile model düzeltmesi test edilen maçın önceki doğrulamalarına dayanır.

### R17 — Dört sezon karşılaştırma raporlarını kapat

- **Amaç:** Her model ve ayar kombinasyonunu 1 Ocak 2023’ten itibaren dört sezonun bütün uygun maçlarında değerlendirmek.
- **Nihai önem:** Bir sezon veya oyuncu grubundaki kazancın başka dönemlerdeki bozulmayı gizlememesini sağlar.
- **DB/backend:** Günlük yeniden eğitim ve aynı sezon geçmişi bütün koşularda korunur. Kaynak/özellik sürümleri, ortak oyuncu/maç evreni, referans kaynakları ve dışlamalar denetlenir. Her testin toplam ve sezon bazındaki gerçek sonuçları kendi raporuna bağlanır.
- **UI:** Reports listesinde başlık + detay butonu; modalda test amacı, ayarlar, genel ve sezon bazlı sonuçlar. Karşılaştırma ortak kapsamda yapılır.
- **Çıktı:** Dört modelin ayrı raporları ve gerekçeli karşılaştırma/karar kaydı.
- **Kabul:** Hiçbir sezon sessizce atlanmaz; 2022–2023 için Ocak öncesinin yalnız hazırlık olduğu açıkça gösterilir. Günlük öğrenici ve ilk-fit-öncesi referans sonuçları ayrılır. Bu dönemler üzerinde ayar seçilmiş raporlar bağımsız görülmemiş test diye sunulmaz.
- **Bağımlılık:** R16. 2025–2026 için ayrı kilit/açma işlemi yoktur.

### R18 — Sonraki skor modeline aktarım sözleşmesi

- **Amaç:** Dakika modelinin gerçek kullanım koşullarındaki çıktısını skor modeline taşımak.
- **Nihai önem:** Skor modelinin eğitimde gerçek H2 dakikasını görüp kullanımda hatalı tahminle karşılaşmasından doğan iyimserliği engeller.
- **DB/backend:** Maç/oyuncu, geçmiş kesimi, model/özellik sürümü, oynama olasılığı, beklenen süre, aralık ve ortak senaryo bağlantılı export. Her tarihsel dakika tahmini o tarihten önceki eğitim VE özellik/ayar seçiminden türetilir; sonradan seçilmiş modeli geçmişe uygulamak ayrı betimleyici çıktı olarak işaretlenir.
- **UI:** Aktarım kapsamı ve sürüm; dakika girdisi yok/B2/adayı kullanan skor deneylerinin karşılaştırılması sonraki model ekranına bağlanır.
- **Çıktı:** Kronolojik dış örneklem dakika veri seti ve skor modeli entegrasyon sözleşmesi. Skor modelinin kendisini geliştirmek ayrı kapsamdır.
- **Kabul:** Gerçek H2 dakikası yalnız değerlendirme/oracle tanı amacıyla ayrı tutulur. Dakika × üretim oranı bağımsızlığı varsayılmaz; gerekirse ortak senaryolar tüketilir. Skor hedefi ve fayda ölçütü sonraki model başlamadan netleşir.
- **Bağımlılık:** R14–R16 ile sözleşme/üretim hazırlığı; kabul edilen nihai model aktarımı R17 sonrası.

## 6. Test planı ve karar ölçütleri

| Test grubu | Kontrol | Beklenen kanıt |
| --- | --- | --- |
| Zaman sızıntısı | Q3/Q4, final durum, gelecek maç ve sonradan girilen olay değişiklikleri. | Geçmiş girdi/tahmin hash'i değişmez; yalnız hedef/skor değişebilir. |
| Özellik doğruluğu | Elle doğrulanan H1/H2, trend, sapma, oran ve pencere tabanı örnekleri. | Geçerli/eksik sayısı ve birimler eşleşir; güncel maç geçmişe girmez. |
| Sınır durumları | Sezon başı, yeni oyuncu/takım, sıfır dakika, az örnek, eksik çeyrek, uzatma. | Tanımlı davranış; NaN/sonsuz veya yanlış sıfır yok. |
| Adil karşılaştırma | Aynı aday/etiket evreni, tarih, tahsis ve yedek. | Özellik faydası ile kapsam değişimi ayrılır. |
| Hipotez katkısı | Her grubu ekleme ve tam modelden çıkarma. | İleri bloklarda eşleştirilmiş hata farkı ve tutarlılık. |
| Model/yedek ayrımı | Öğrenilmiş model, B0/B2 yedeği ve tüm adaylar. | Kullanım oranı ve her kümenin hatası açık. |
| Bağımlı gözlemler | Aynı maçın oyuncuları ve ardışık günler. | Maç/gün bloklu güven aralığı; gerektiğinde hafta duyarlılığı. |
| Takım tahsisi | Ham/son tahmin ve ortak senaryolar. | 0–24 oyuncu, 120 takım dakikası; toplam yuvarlamada korunur. |
| Olasılık/kalibrasyon | Oynama olasılığı, beklenen süre, aralık genişliği ve kapsaması. | Gerçekleşen frekanslarla uyum; sadece MAE'ye göre karar yok. |
| Kalıcılık/API | İdempotency, iptal, retry, restart, veri/ayar sürümü, büyük detay. | Değişmez tahminler ve küçük/sayfalı liste yanıtları. |
| UI | Yeni deney, kopyalama, karşılaştırma, formüller, durumlar, mobil. | Kullanıcı eğitim dönemi ile test dönemini ve tahmin ile gerçekleşeni ayırabilir. |
| Tekrar üretim | Aynı kaynak, kod, ayar, tohum ve bloklar. | Aynı çıktı veya kaydedilmiş tolerans; arşiv raporuna geri ulaşılır. |

Başlangıç kabul kuralları: B2'ye göre en az %5 MAE iyileşmesi; iyileşmenin %95 güven aralığı alt sınırı sıfırın üzerinde; en az %98 maç skor kapsamı ve %99 gerçekleşen aday süre kapsamı. En az 100 oyuncu-maç içeren önceden tanımlı kritik gruplarda B2'ye göre MAE artışı 15 saniyeyi aşmaz. Az örnekli gruplar “başarılı” diye gizlenmez; belirsiz olarak raporlanır.

Bu eşikler eski deneyin kazanımını devralmaz; yeni kaynak/aday sözleşmesiyle yeniden ölçülür. RMSE, ortalama imzalı hata, H1=0, az geçmiş, ilk beş/rotasyon, yüksek faul ve büyük skor farkı sonuçları ayrıca raporlanır. Beklenen süre/kalibrasyon için sayısal kabul sınırları R14 geliştirme verisiyle gerekçelendirilip her tam kapsamlı koşudan önce kaydedilir. Tek küçük p-değeri veya tek haftalık kazanç kabul için yeterli değildir.

## 7. Mevcut modülün temizleme kapsamı ve sırası

Bu plan dosyası tamamlandıktan sonra uygulanacak temizlik, kullanıcının mevcut model kodu ve üretilmiş verilerini kaldırma talebidir. Yeni model bu işlem sırasında uygulanmaz.

1. **Envanter:** İki repodaki mevcut değişiklikler, model dosyaları, DB tabloları/FK'leri ve çalışan model işleri kaydedilir. İlgisiz kullanıcı değişiklikleri korunur.
2. **Geri dönüş kopyası:** Commit edilmemiş model kodu/üretilmiş dosyalar ve yalnız model tablolarının verisi yerel bir kurtarma paketine alınır. Paket kaynak kod deposunun aktif çalışma akışı değildir; gizli bağlantı ayarları içermez. Yedeğin okunabilirliği doğrulanmadan DB temizliği uygulanmaz.
3. **Kod/UI kaldırma:** Eski `SecondHalfMinutes` uygulama katmanları, endpoint'ler, worker, CLI, model testleri ve üretilmiş rapor kaynakları kaldırılır. Menü/route/API bağlantıları temizlenir. Ortak testlerde yalnız modele ait bölümler çıkarılır.
4. **DB kaldırma:** Uygulanmış EF migration geçmişi yeniden yazılmaz. Yalnız eski modele ait tabloları kaldıran yeni migration hazırlanır. Bağımlılıklar incelenmeden `CASCADE` veya tüm `ml` şemasını silme kullanılmaz. Aktif iş varsa temizliği yarışa sokmadan durdurma/kapatma düzenlenir.
5. **Doküman geçişi:** Eski aktif model planı/checklist'i bu yeni planı gösterir. Eski üretilmiş tahmin/deney raporları aktif repodan kaldırılır; temizleme raporu kesin kapsamı ve geri dönüş paketini kaydeder.
6. **Doğrulama:** Backend derleme, kalan ilgili doğrulamalar ve UI test/build çalıştırılır. Model tablolarının kaldırılması ve korunacak tabloların değişmemesi kontrol edilir. Eski API/worker derlemede kayıtlı kalmaz.

**Korunacaklar:** Ham maçlar, Q1–Q4 box-score, oyuncular/takımlar, kaynak snapshot'ları, manuel incelemeler, oyuncu kartları/yayınları, tarihsel oyuncu veri setleri ve bunların işler/manifestleri, depth chart ve devre oran toplama sistemi. Bunların geçmiş H1/H2 alanları eski modelin tahmini değildir ve temizleme hedefi değildir.

Migration `Down` şemayı geri getirse bile silinmiş deney verisini yeniden üretmez; veri geri dönüşü doğrulanmış model yedeğiyle yapılır. Eski derlenmiş API süreci kullanıcıya aitse habersiz sonlandırılmaz; yeni derlemeyi yüklemek için gereken yeniden başlatma açıkça raporlanır.

## 8. İlerleme checklist'i

- [ ] R00 Hedef ve kapsam sözleşmesi.
- [x] R01 Günlük sezon içi test protokolü, test tanımları ve Reports.
- [x] R02 Kaynak ve zaman kanıtı envanteri.
- [x] R03 Sürümlü ortak oyuncu-maç snapshot'ı.
- [x] R04 Geçmiş H1/H2 ve depth chart rol analizi. [Dört sezonluk rapor](../architecture/h2-sure-modeli-r04-h1-h2-rol-analizi.md).
- [x] R05 Süre trendi, rol ve transfer sonrası uyum. [Dört sezonluk sonuçlar](../architecture/h2-sure-modeli-r05-sure-trendi-ve-transfer.md).
- [x] R06 H03 güncel H1 sapması, Q1/Q2 dağılımı ve devre farkı hata incelemesi. [Sonuçlar](../architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md).
- [x] R07 H04 faul yükünün ek katkısı ve devre farkına göre hata. [Sonuç raporu](../architecture/h2-sure-modeli-r07-fauller-ve-devre-farki.md).
- [x] R08 H05 oyuncunun kendi normaline göre H1 performansının ek katkısı. [R08 sonuçları](../architecture/h2-sure-modeli-r08-ilk-yari-performansi.md).
- [x] R09 öncesi R04–R08 dört modelli karşılaştırma ve 85 arşiv raporu. [Model karşılaştırma raporu](../architecture/h2-sure-modeli-r04-r08-model-karsilastirma.md).
- [x] R09 H06 devre farkı, rol etkileşimi, geçmiş Q4 ve uzun oynayanlarda büyük eksik tahminler. [R09 sonuçları](../architecture/h2-sure-modeli-r09-devre-farki-rol-q4.md).
- [x] R10 Altı araştırma raporu, kalibrasyon incelemesi ve R12 adayları. [R10 araştırma sonuçları](../architecture/h2-sure-modeli-r10-arastirma-sentezi.md).
- [x] R11 Sabit B2 dahil üç referans, dört R09 modeli ve aynı kadroda ortak dakika tahsisi. [R11 sonuçları](../architecture/h2-sure-modeli-r11-referanslar-ve-takim-dakikalari.md).
- [x] R12 Dört modelde sekiz bilgi grubu ve 11 bileşenin eşlenmiş hata sonuçları. [R12 sonuçları](../architecture/h2-sure-modeli-r12-bilgi-gruplari.md).
- [x] R13 Dört modelin üç girdi kümesi ve üçer ayarını karşılaştırma, geçmişe göre günlük seçim ve R14 adayının gerekçesi. [R13 sonuçları](../architecture/h2-sure-modeli-r13-model-ayarlari.md).
- [x] R14 Süre gruplarında MAE ve fazla/eksik oranları, rol/grup düzeltmesi, iki aşamalı modeller ve ortak takım senaryoları. [R14 planı](h2-sure-modeli-r14-gelistirme-plani.md).
- [x] R14 ilk bölüm Süre/sıra gruplarında 276 kaynak incelemesi ve Reports yayını. [R14 arşiv incelemesi](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md).
- [x] R14 ikinci bölüm Dört ailede 40 yöntem, 41 yeni rapor, geçmişten kalibrasyon ve bütün takım senaryolarının bağımsız doğrulanması. [R14 deney sonuçları](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).
- [ ] R15 Deney yönetimi ve UI akışı.
- [ ] R16 Tam sezon/işletim doğrulaması ve seçim kararı.
- [ ] R17 Dört sezon model karşılaştırma raporlarını kapat.
- [ ] R18 Skor modeline kronolojik çıktı sözleşmesi.

Her tamamlanma kaydı: tarih, adım, kod/veri sürümü, test/rapor bağlantısı, kabul sonucu, açık sınırlama ve sonraki adım içerir. R00 kararları kullanıcıyla kaydedildi. R01’in tamamlanma kaydı kendi kapsamına aittir; gerçek eğitim/özellik/karşılaştırma adımları ayrıca açık kalır. UI checklist tikleri kullanıcı tarafından elle yönetilir.

## 9. Yöntem referansları

- Katsayıların koşullu ilişkiyi ifade etmesi ve nedensellik sınırları: [scikit-learn doğrusal model yorumlama](https://scikit-learn.org/stable/auto_examples/inspection/plot_linear_model_coefficient_interpretation.html).
- İleri zaman değerlendirmesi ve rastgele bölmenin iyimserliği: [scikit-learn zaman serisi örneği](https://scikit-learn.org/stable/auto_examples/applications/plot_time_series_lagged_features.html).
- Birbiriyle ilişkili özelliklerde önem ölçüsünün sınırları: [scikit-learn permutation importance](https://scikit-learn.org/stable/modules/permutation_importance.html).

Bu kaynaklar yöntem desteğidir; altı basketbol hipotezinin doğruluğu kendi geçmiş verimizde yukarıdaki deneylerle ölçülecektir.
