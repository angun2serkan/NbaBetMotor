# R14 · Süre gruplarında hata incelemesi ve iki aşamalı süre modeli

**Durum R14 tamamlandı, 16 Kasım 2026.** İlk bölümün arşiv incelemesi ve ikinci bölümün 40 yöntem / 41 raporu H2 Süre Modeli ile Reports'ta hazır. [İlk bölüm](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md), [ikinci bölümün sonuçları ve doğrulaması](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).

## Amaç ve beklenen çıktı

Her oyuncunun maçtan önceki süre düzeyine göre ikinci yarı tahminlerinin ortalama mutlak hatasını ve fazla/eksik tahmin sıklığını görmek. Aynı inceleme, takım içindeki tekil süre sıralarında ve ilk k oyuncuda yapılır. Bulgular, rol bilgisini ve iki aşamalı süre tahminini sınayan deneylere aktarılır.

Ana başarı ölçüsü oyuncu-maç başına H2 ortalama mutlak hatasıdır. Fazla, eksik ve tam eşleşme oranları hatanın dağılımını açıklar. Bir gruptaki yöntemin kabulü, aynı oyuncu-maçlarda ve önceki günlerle seçilmiş ayarlarla ölçülen kazanıma dayanır.

R14 önce mevcut tahmin arşivlerinin incelendiği alanı ve raporları teslim eder. Ardından rol ve iki aşamalı model deneylerinin çıktıları aynı alanda değerlendirilir. Ana checklist R14'ü bütün teslimatlar doğrulandığında tamamlanmış sayar.

## Adımlar

| Adım | Yapılacak iş | Amacı ve çıktısı |
| --- | --- | --- |
| 1 | Geçmiş deney ve tahmin kaynaklarını listele | R04–R13 çalışmalarının hangi model, girdi, ayar, aday kapsamı ve tahmin aşamasıyla karşılaştırılabileceği belirlenir. |
| 2 | Her oyuncu-maç için geçmiş süre ortalamasını ve takım içi sırasını hesapla | Oyuncuyu yalnız o tarihte eldeki bilgilerle gruplamak için sürümlü değerlendirme kaydı oluşur. |
| 3 | Grup ölçümlerini hesapla | MAE, fazla/eksik/tam eşleşme oranları, destek sayıları ve belirsizlik üretilir. |
| 4 | H2 ekranındaki R14 inceleme alanını ve Reports raporunu ekle | Kullanıcı modellerin hangi gruplarda hatalı olduğunu tablo, grafik ve oyuncu-maç ayrıntılarıyla inceleyebilir. |
| 5 | Rol bilgisinin modele katkısını kontrollü test et | Süre sırası ve takım içi süre payını eklemek veya geçmişten öğrenilmiş bir düzeltme uygulamak MAE'yi azaltıyor mu ölçülür. |
| 6 | Dört model ailesinde tek ve iki aşamalı yapıyı karşılaştır | Oynama olasılığı ile oynandığında beklenen süreyi ayırmanın katkısı aynı gruplarda ölçülür. |
| 7 | Takım senaryoları ve belirsizlik ölçümlerini değerlendir | Her senaryoda 120 takım dakikası sağlanır, oyuncunun oynama ihtimali ve süre aralığı gerçekleşen sonuçlarla karşılaştırılır. |
| 8 | Kararı arşivle ve R16 kontrol listesine bağla | Fayda görülen grup ve koşullar, kararsız sonuçlar ve sonraki adım gerekçeli raporla kaydedilir. |

## Geçmiş süre ve sıralama sözleşmesi

Hedef her oyuncu için mevcut maçın normal süredeki Q3 + Q4 saniyesidir. Gruplamayı belirleyen geçmiş tam maç süresi ise aynı takım ve sezondaki önceki kadro maçlarının H1 + H2 toplamıdır.

```text
önceki uygun maçlar = aynı takım ve sezon, NBA maç günü < tahmin günü
geçmiş ortalama süre = Σ (geçmiş H1 saniyesi + geçmiş H2 saniyesi) / geçerli geçmiş maç sayısı
hata = tahmin edilen H2 saniyesi − gerçekleşen H2 saniyesi
```

Geçmiş hesabında H1 ve H2'si birlikte geçerli olan maçlar kullanılır. Kadroda bulunup 0:00 oynanan geçerli maç sıfır süreyle paydaya girer. Eksik çeyrek, review dışlaması ve hatalı süreler kaynak protokolüne uyar. 2022–2023'ün 1 Ocak öncesi hazırlık maçları geçmiş hesabına girer. Güncel maçın H1 süresi bağlam filtresi olabilir, geçmiş ortalamaya girmez. Aynı NBA gününün diğer maçları da geçmişe eklenmez. Uzatma süreleri bu ortalamaya girmez.

Hazır kartların kaynak sürümleri kullanılır. Karttaki H1 ve H2 ortalamalarının gözlem kümeleri farklıysa, geçerli eşlenmiş maçlardan toplam süre hesaplanır. Aynı ad altında farklı paydalı iki ortalama birleştirilmez.

İlk gösterimde geçmiş pencere sezon başından ilgili maçın önceki gününe kadardır. Son 5/10/20 kadro maçı seçenekleri aynı kuralla yakın dönem incelemesi sağlar. Bu seçim incelemedeki gruplamayı değiştirir. Kaynak deneyin eğitim ayarları kendi raporunda görünür.

Geçmişi olmayan oyuncu ayrı satır ve destek sayısıyla gösterilir. Az geçmişli oyuncunun gözlem sayısı kayıtlıdır. Takım değişiminde yeni takım geçmişi esas alınır. Önceki takımın dakika sırası yeni takım sırası olarak taşınmaz.

Her maçta aday kadrodaki geçmiş ortalaması bilinen oyuncular büyükten küçüğe sıralanır. Eşit ortalamalar aynı sırayı paylaşır. İlk k görünümünde sınırdaki eşit oyuncuların tamamı dahil edilir ve gerçek oyuncu sayısı gösterilir. Depth chart ilk beş etiketi, gerçek maç ilk beş etiketi ve geçmiş süre sırası ayrı alanlardır. O gün öncelikli takım arkadaşlarının kadroda bulunması, aday kadrosundaki sıralamanın yorumuna eşlik eder.

Süre dilimlerinin başlangıç genişliği 8 dakikadır. Kullanıcı genişliği veya X–Y sınırlarını değiştirebilir. Aralıklar alt sınır dahil, üst sınır hariçtir. Son aralık normal sürenin üst sınırını kapsar. Bu sınırlar başlangıçta gösterim ayarıdır. Gruba özel model veya düzeltme sınırı deneyde kullanılacaksa önceki doğrulama sonuçlarıyla seçilir ve ayrı deney kaydına bağlanır.

## Kaynak tahminleri birlikte inceleme

| Kaynak | İncelenecek çıktı |
| --- | --- |
| R04–R09 | Dört modelin arşivlenmiş girdi sürümleri ve özgün araştırma tahminleri. Ön incelemedeki 100 model/sürüm birleşimi katalogla doğrulanır. |
| R10 | Önceki araştırmaların özet ve açıklama bağlantıları. Bağlı tahmin kaynağı üzerinden grup ölçümü yapılır. |
| R11 | B0/B1/B2 referansları ve dört modelin ham ve takım dağıtımı sonrası tahminleri. |
| R12 | Ekleme/çıkarma ve bileşen deneylerinin saklı günlük tahminleri, kaynakta tanımlanan B2 tamamlama ve takım dağıtımı. |
| R13 | Sabit ayar adayları, geçmişten seçilen ayar yolları, model/küme seçimi ve B2 kullanımı. |
| R14 | Yeni rol ve iki aşamalı yapı deneyleri. Aynı grup hesaplayıcısı ve ölçümlerle değerlendirilir. |

Kaynak katalog kaydı tahminin sayısal aşamasını, model/girdi/ayar sürümünü, aday evrenini ve hedef sürümünü içerir. Ham veya dağıtım sonrası çıktı seçimi görünürdür. Kaynakta o aşama bulunmuyorsa kullanılabilirlik gerekçesi gösterilir. Arşivdeki ham tahmine yeni bir dağıtım uygulanması, türetilmiş ve sürümlü bir değerlendirme olarak kaydedilir.

Bir yöntemin kendi kapsamını incelemek ile iki yöntemin ortak oyuncu-maçlardaki farkını ölçmek kullanıcıya kapsam bilgisiyle sunulur. Karşılaştırma anahtarı maç, takım ve oyuncudur. Hedef saniyeler de eşleşir. Her grup aynı geçmiş ortalama ve sıralama kaydını kullanır. B2'li sonuçlarda kaynak deneyin yedek politikası ve doğrudan model tahmini sayısı görünürdür.

Önceki tahmin arşivlerine dayanan keşif raporu, sonraki model deneyinin hipotezlerini oluşturur. Dört sezonun bu raporla görülmüş olması değerlendirme türüne kaydedilir.

## Ana ölçümler

| Ana tablo kolonu | Hesap ve anlam |
| --- | --- |
| Süre grubu veya sıra | Maç öncesi ortalama tam maç süresi, tekil sıra veya ilk k grubu |
| Oyuncu-maç | Seçimin gerçek örnek sayısı |
| H2 ortalama mutlak hata | Ortalama `abs(tahmin − gerçekleşen H2)`, saniye ve dakika/saniye gösterimi |
| Fazla tahmin oranı | `hata > 0` olan kayıt sayısı / bütün geçerli kayıtlar |
| Eksik tahmin oranı | `hata < 0` olan kayıt sayısı / bütün geçerli kayıtlar |
| Tam eşleşme oranı | `hata = 0` olan kayıt sayısı / bütün geçerli kayıtlar |

Sınıflandırma ve hata hesabı kaynak saniye hassasiyetinde yapılır. Ekrandaki yuvarlama, küçük bir hatayı tam eşleşmeye dönüştürmez.

Grup ayrıntısında ortalama tahmin ve gerçekleşen H2, imzalı ortalama hata, yalnız eksik tahminlerde eksik miktarı, yalnız fazla tahminlerde fazla miktarı, RMSE, tekil oyuncu/maç sayıları ve maç bazında belirsizlik aralıkları gösterilir. Çok küçük grupların destek sayısı görünür kalır. Fazla ve eksik oranlarının yüzde 50 olması kabul koşulu değildir.

## H2 Süre Modeli sayfasındaki R14 alanı

Başlık **R14 — Süre gruplarında tahmin hatası** olur. Ayrı Aç/Kapat butonu kullanılır. İlk açılışta arşivden inceleme bölümü görünür.

| Görünüm | Kullanıcının yapacağı inceleme |
| --- | --- |
| Süre grupları | X–Y dakika gruplarında MAE ve fazla/eksik/tam eşleşme oranlarını inceleme |
| Takım içi sıra | 1., 2., 3. sıra ve ilk 1, ilk 2, ilk 3… kümülatif grupları karşılaştırma |
| Oyuncu-maç ayrıntıları | Seçili grubun kayıtlarını ve hangi koşullarda hata oluştuğunu inceleme |
| Model deneyleri | Rol ve iki aşamalı model raporlarını aynı ölçülerle inceleme |

Birincil seçimler çalışma/deney, model, sezon, takım, tahmin aşaması ve gruplama biçimidir. Geçmiş penceresi ve dilim genişliği bu seçimlerle açıkça etiketlenir. Devre farkı, güncel H1 süresi, depth chart rolü, gerçek ilk beş, geçmiş gözlem sayısı ve model/B2 kaynağı ayrıntı filtrelerinde yer alır.

MAE grafiği ile fazla/eksik/tam eşleşme oranlarının yüzde 100 yığılmış grafiği birlikte sunulur. Renklerin anlamı metinle de belirtilir. Kullanıcı bir grubu seçtiğinde oyuncu-maç tablosu açılır. Tablo maç tarihi, takım, oyuncu, geçmiş maç sayısı, geçmiş ortalama tam maç süresi, o günkü süre sırası, H1, ham veya dağıtılmış H2 tahmini, gerçekleşen H2 ve mutlak hatayı gösterir.

Varsayılan tabloda geçmiş deneylerin ayrıntıları art arda yüklenmez. Deney listesi ve oyuncu-maç tablosu sayfalıdır. Ayrıntılar kullanıcı seçimiyle yüklenir. R13'te öne çıkan CatBoost/çekirdek ilk inceleme seçeneğidir, dört model ve diğer kaynaklar seçilebilir.

## DB ve backend geliştirmeleri

| İş | Kayıt ve davranış |
| --- | --- |
| Tahmin kaynak kataloğu | Mevcut koşu/rapor kimliklerine bağlanan küçük metadata listesi ve aşama desteği |
| Geçmiş gruplama hesabı | Oyuncu-maç, geçmiş kesim günü, pencere, pay/payda, dakika ortalaması, sıra, destek ve kaynak sürümü |
| Ölçüm çalışması | Seçimler, kaynak kimlikleri, hesap sürümü, kapsam, grup ölçümleri ve tamamlanma durumu |
| Kayıtlı rapor | Aynı seçimle tekrar üretilebilen, tamamlanmış yayına bağlı sonuç ve açıklama |
| Sorgular | Küçük kaynak listeleri, seçili toplu ölçümler ve sayfalı oyuncu-maç detayları |

Mevcut kaynak kart, kadro ve tahmin kayıtlarına bağlantı kurulur. Gruplama hesabı tekrar kullanılabilir ve sürümlüdür. Büyük arşiv hesapları kalıcı iş/checkpoint ile tamamlanır. Tarayıcı yenilemesi aynı hesabı yeniden başlatmaz. Reports listesinin yanıtı başlık ve küçük metadata taşır.

## Bulgulardan model deneyine geçiş

### İkinci bölümün geliştirme sırası

Başlangıç referansı dört model ailesinin R13 çekirdek girdi kümesi ve geçmişe göre günlük seçilen ayar yoludur. CatBoost/çekirdek öne çıkan adaydır. Aynı kaynak oyuncu-maçları, gerçekleşen Q3+Q4 hedefleri, geçmiş kesimi ve R11 takım bütçesi kullanılır.

| Sıra | Geliştirme | Kontrollü karşılaştırma |
| --- | --- | --- |
| 1 | Deney sözleşmesini ve referans bağlantılarını kaydet | Her modelin mevcut çekirdek tahmini, seçilme geçmişi, kaynak ve yedek politikası tanımlanır. |
| 2 | Göreli rol girdilerini ekle | Çekirdek ile çekirdek + geçmiş süre sırası, kadro içi süre payı ve gözlem desteği karşılaştırılır. |
| 3 | Geçmiş tahmin hatalarından grup düzeltmesi öğren | Düzeltmesiz ve düzeltilmiş nokta tahminleri aynı geçmişten üretilir. Düzeltme gücü ve kullanılacak grup sınırı önceki doğrulamalardan seçilir. |
| 4 | İki aşamalı süre öğrenicilerini geliştir | Aynı girdilerle tek süre modeli ve olasılık × pozitif koşullu ortalama karşılaştırılır. Çekirdek ve rol eklenmiş sürümler ayrı test edilir. |
| 5 | Devre farkının hangi aşamaya katkı verdiğini ölç | Fark iki aşamada da yok, yalnız olasılıkta, yalnız koşullu sürede ve ikisinde birlikte olacak şekilde dört sürüm çalışır. |
| 6 | Ortak takım senaryoları ve kalibrasyonu geliştir | Birlikte üretilen aday süreleri, sıfır süreli katılımı ve toplam 120 dakikayı koruyan dağılımdan olasılık, beklenen süre ve P10/P50/P90 hesaplanır. |
| 7 | Sonuçları inceleme alanına ve Reports'a bağla | Yeni deneyler ilk bölümdeki aynı süre ve sıralama gruplarında önce/sonra ölçülür. Ayar, kapsam ve seçilme geçmişi açılabilir. |
| 8 | Doğrula, kararı arşivle ve checklist'i kapat | Kronoloji, sayısal çıktılar, toparlanma, eşlenmiş kapsam ve gerçek UI akışı doğrulanır. Faydalı, kararsız ve elenen adaylar gerekçeleriyle kaydedilir. |

İlk kontrollü karşılaştırmalar dört model ailesinde şu adayları kapsar.

| Aday | Karşılaştırmada yanıtladığı soru |
| --- | --- |
| R13 çekirdek referansı | Mevcut hata ne düzeyde? |
| Tek aşamalı çekirdek + rol | Göreli takım rolü tek başına katkı sağlıyor mu? |
| Geçmişten grup düzeltmesi | Önceden üretilmiş hatalardan öğrenilen düzeltme faydalı mı? |
| İki aşamalı çekirdek | Oynama ihtimali ve oynarsa süreyi ayırmak katkı sağlıyor mu? |
| İki aşamalı çekirdek + rol | Rol bilgisinin katkısı iki aşamalı yapıda korunuyor mu? |

Devre farkı deneyleri bu karşılaştırma zincirinde ortak girdiler ve eşleşen oyuncu-maçlarla yapılır. Deney sayısı ve öğreniciye uygun ayar adayları koşudan önce kaydedilir. Küçük kronoloji ve çıktı kontrolü sonrasında dört sezonun tamamı değerlendirilir.

### DB, backend ve UI teslimatları

| Katman | İkinci bölümde eklenecekler |
| --- | --- |
| DB | Sürümlü deney tanımı, kaynak referansları, günlük eğitim/seçim/kalibrasyon kaydı, ham ve dağıtılmış tahminler, olasılık ve koşullu süre, ortak senaryo/özet bağlantısı, kapsam ve rapor |
| Backend | Rol girdisi hesaplayıcısı, geçmiş hatadan düzeltme, dört ailede göreve uygun sınıflandırma ve süre öğrenicileri, günlük kronolojik çalıştırıcı, ortak takım senaryoları, kalibrasyon ve eşlenmiş ölçüm |
| UI | R14 model deneyleri görünümü, başlangıç ve yeni MAE, kazanım ve belirsizlik, fazla/eksik/tam eşleşme yüzdeleri, oynama olasılığı ve süre çıktıları, kaynak ve seçilme geçmişi |
| Reports | Her deneyin amacı, kullanılan girdiler ve ayarlar, tarih kesimi, dört sezon/grup sonuçları ve kabul gerekçesi |

Günlük kalibrasyon, ilgili maçtan önce üretilmiş tahminler ve tamamlanmış sonuçlarla öğrenilir. Eğitimde kullanılan maçların aynı model tarafından yeniden tahmin edilmesi kalibrasyon kanıtı olarak kullanılmaz. Grup düzeltmesi kaydında kullanılan hata gözlemlerinin son tarihi görünürdür.

Nokta tahmini, beklenen süre ve medyan ayrı çıktılardır. Olasılık ile koşullu ortalamanın çarpımı beklenen H2'yi verir. Ortalama ve medyanın MAE'si kendi adlarıyla ölçülür. Grup düzeltmesi veya iki aşamalı yapı için kabul, sonraki günlerde gözlenen MAE kazancına ve grup/dönem sonuçlarına dayanır.

Ortak senaryolarda katılım ve süre birlikte ele alınır. Her senaryoda en az beş uygun oyuncu, oyuncu başına 0–24 dakika ve toplam 120 dakika kontrol edilir. Nihai oynama olasılığı senaryolardaki pozitif süre sıklığından, beklenen süre ve oyuncu aralıkları aynı dağılımdan hesaplanır. Oyuncuların ayrı yüzdelik uçları kendi marjinal aralıkları olarak gösterilir.

Süre tahmini B2'ye dönülen kayıtta kaynak açıkça işaretlenir. Olasılık veya aralık için yeterli geçmiş desteği yoksa ilgili yardımcı çıktı destek bilgisiyle gösterilir. Her iki aşamanın ve senaryoların kapsamı ayrı ölçülür.

### İkinci bölümün sayısal kabul kontrolleri

- Aynı sezon ve önceki NBA günleri kuralı eğitim, ayar, grup düzeltmesi ve kalibrasyonda doğrulanır.
- Dört ailede karşılaştırılan adayların oyuncu-maç anahtarları, hedefi ve tahsis aşaması eşleşir.
- H1'i sıfır oyuncular ve ilk model eğitimi öncesindeki adaylar kapsamda görünür.
- Önce/sonra MAE, RMSE, hata yönü ve fazla/eksik/tam eşleşme yüzdeleri aynı süre gruplarında hesaplanır.
- Olasılıkların gerçekleşen oynama sıklığıyla uyumu bütün adaylarda, koşullu süre hatası gerçekten oynayanlarda ayrıca ölçülür.
- Senaryo toplamları ve oyuncu sınırları, ortalama beklentilerin toplamı ve tahsis sonrası kalibrasyon kontrol edilir.
- P10–P90 kapsaması aralık genişliğiyle birlikte ve az örnekli grupların destek sayılarıyla gösterilir.
- Kaydedilmiş günlük tahminlerin kesinti sonrasında değişmeden kullanılabildiği ve raporun aynı kaynaklarla tekrar üretilebildiği doğrulanır.

İki aşamalı beklenen süre aşağıdaki ilişkiyle tanımlanır.

```text
beklenen H2 = P(H2 > 0 | devredeki girdiler) × E[H2 | H2 > 0, devredeki girdiler]
```

Olasılık bütün adaylarla, oynandığında süre geçmişte H2'si pozitif kayıtlarla öğrenilir. Yüksek süre grubunda oynama ihtimali zaten yüksekse koşullu süre ve takım dağıtımı hatası ayrıca incelenir. P10–P90 için başlangıç kapsama hedefi plandaki yüzde 80 ±5 yüzde puanıdır.

## Reports ve karar kaydı

İlk rapor mevcut tahminlerin geçmiş süre gruplarına göre incelenmesini açıklar. Yeni deneylerin her biri kendi raporuna bağlanır. Reports'ta başlık ve detay butonu görünür, seçili rapor modalda açılır.

Raporda amaç, veri/deney kaynakları, grup tanımı, sıfır ve eksik davranışı, kapsam ve kullanılan tahmin aşaması bulunur. Ana tablo ve grafiklerin yanında hangi grup ve koşulda hata azaldığını anlatan kısa bir paragraf yer alır. Ham inceleme raporu ile yeni modelin gelecek günlerde ölçülen kazancı kaynak ve deney türleriyle etiketlenir.

## Kabul checklist'i

| Kontrol | Durum |
| --- | --- |
| R14 planı, inceleme alanı ve model deneylerinin sırası kaydedildi | Hazır |
| R04–R13 kaynak kataloğu ve sürüm/aşama desteği doğrulandı | Tamamlandı, 276 kaynak |
| Geçmiş ortalama, sıfır kayıt, aynı gün kesimi, sezon ve takım değişimi örnekleri bağımsız doğrulandı | Tamamlandı, 443.768 geçmiş kaydı |
| Aynı ortalamadaki oyuncuların sıra eşitliği ve ilk k sayıları doğrulandı | Tamamlandı |
| Grup tablosu MAE ve fazla/eksik/tam eşleşme oranlarını doğru hesaplıyor | Tamamlandı |
| Tam eşleşme ham hassasiyetten hesaplanıyor, oranların toplamı yuvarlama dışında yüzde 100 | Tamamlandı |
| Model karşılaştırmaları aynı hedef ve aynı oyuncu-maçlarda yapılıyor | Tamamlandı |
| Ham/dağıtılmış aşama ve B2/doğrudan model kapsamı ekranda doğrulanabiliyor | Tamamlandı |
| Filtreler, grafikler, grup ayrıntısı ve Reports modalı gerçek kaynaklarla test edildi | Tamamlandı |
| Rol temsilleri ve gerekiyorsa grup düzeltmesi dört modelde geçmişe kapalı test edildi | Tamamlandı |
| Tek/iki aşamalı yapı ve devre farkı deneyleri aynı süre gruplarında karşılaştırıldı | Tamamlandı |
| Olasılık ve süre aralıkları takım dağıtımı sonrasında doğrulandı | Tamamlandı |
| Arşiv incelemesi sonuçları repoda kaydedildi ve R16'nın grup kontrollerine bağlandı | Tamamlandı |
| Rol ve iki aşamalı model deneylerinin sonuçları arşivlendi | Tamamlandı |

## İkinci bölüm teslimat kaydı

Dört ailede 10 yöntem, 13.896 günlük paket ve aynı 110.942 oyuncu-maçta 4.437.680 tahmin yayımlandı. 67.248 ortak takım dağılımındaki 17.215.488 tekrar, 23.160 günlük seçim kaydı ve 3.070 canlı API ölçümü bağımsız doğrulandı. 112 yeniden eğitim eşleşti. 882 izole API/DB kontrolü, 266 UI testi ve gerçek yayında 14 tarayıcı kontrolü geçti. Kullanıcı H2 sayfasındaki yeni bölümü Aç düğmesiyle açıp raporu seçebilir.

En iyi gözlenen nokta tahmini CatBoost grup düzeltmesiyle 168,35 saniye MAE verir. Kendi çekirdek referansına göre 3,11 saniyelik kazanç vardır. R14 araştırmasının tamamlanması, R16–R17 nihai performans kabulünün yerine geçmez. [Bütün sonuçlar ve sonraki adım](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).
