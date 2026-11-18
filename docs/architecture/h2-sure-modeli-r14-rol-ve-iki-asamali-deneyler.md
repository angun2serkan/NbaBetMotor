# R14 ikinci bölüm · Rol ve iki aşamalı H2 süresi

Çalışma `26c22ff7-e446-56c0-a588-8db54d96e694` dört ailede onar yöntemi aynı oyuncu-maçlarda karşılaştırır. İlk bölümün mevcut tahmin arşivi korunur. Yeni deneyler **H2 Süre Modeli → R14 — Rol ve iki aşamalı model deneyleri** bölümünde ve Reports'ta açılır.

16 Kasım 2026 tarihinde tamamlandı.

## Kapsam ve kontrollü deney

Hedef normal süredeki Q3+Q4 saniyesidir. 1 Ocak 2023–12 Nisan 2026 arasında dört sezonda 4.356 maç, 8.712 takım-maç ve 110.942 oyuncu-maç değerlendirilir. Kadrodaki H1=0 oyuncular dahildir. 2022–2023'ün 1 Ocak öncesindeki 545 maçı ilk eğitim geçmişini oluşturur. Diğer sezonlar kendi başlangıcından ilerler.

Her NBA günü, aynı sezonun daha önceki günlerinden yeniden eğitim yapılır. Güncel maçın H1 bilgileri girdidir. Güncel H2 ve aynı günün diğer sonuçları eğitime, rol hesabına, grup düzeltmesine veya kalibrasyona girmez. R13 çekirdek ayarları her tarihte kendi geçmiş doğrulamasından seçilmiş haliyle kullanılır. R14'te yeni hiperparametre araması yapılmaz. Böylece yapı ve rol etkisi aynı geçmiş ayar altında karşılaştırılır.

| Yöntem | Kontrollü soru |
| --- | --- |
| Çekirdek tek aşamalı | Kaynak R13 tahmini aynen kullanıldığında hata ne? |
| Tek aşamalı + rol | Göreli rolün ek katkısı ne? |
| Geçmişten grup düzeltmesi | Tek aşamalı rol tahminindeki geçmiş yönlü hata düzeltilebiliyor mu? |
| Çekirdek iki aşamalı | Aynı çekirdek girdilerle oynama ve pozitif süre ayrımı ne sağlıyor? |
| Rollü iki aşamalı, devre farkı yok | Fark girdileri çıkarıldığında ne oluyor? |
| Rollü iki aşamalı, fark olasılıkta | Fark yalnız oynama aşamasına ne katıyor? |
| Rollü iki aşamalı, fark sürede | Fark yalnız pozitif süre aşamasına ne katıyor? |
| Rollü iki aşamalı, fark ikisinde | İki aşamada birlikte ne sağlıyor? |
| Ortak takım senaryosu, çekirdek | Çekirdek iki aşamalı modeli ortak takım dağılımına dönüştürmek ne sağlıyor? |
| Ortak takım senaryosu, rol | Aynı ortak dağılımda rol bilgisinin katkısı korunuyor mu? |

Ridge ailesinde katılım L2 lojistik regresyonla, süre Ridge ile öğrenilir. Random Forest, CatBoost ve EBM kendi sınıflandırıcı ve regresörlerini kullanır. CatBoost sınıflandırıcısının kaybı Logloss, regresörünün kaybı RMSE'dir. Dört ailenin gerçek günlük kurucu parametreleri saklanır. Her model/günde paylaşılan yedi bileşen, altı eğitim varyantını üretir. Toplam 13.896 günlük paket vardır.

## Rol ve grup düzeltmesi

Rol bilgileri aynı takım/sezonun önceki kadro maçlarından gelir. Tam maç süresi normal süredeki H1+H2'dir. Sıfır süreler paydaya girer. Mevcut kadroda geçmiş ortalamalara göre eşitlikleri koruyan sıra, bilinen ortalamaların toplamındaki oyuncu payı, geçmiş maç sayısı ve geçmişi bilinmeyen oyuncu bayrağı kullanılır. Yeni takımda geçmiş sıfırdan başlar. Bilinmeyen oyuncu kapsamda kalır.

Grup düzeltmesi `gerçekleşen − ham tek-aşamalı rol tahmini` hatalarının geçmiş medyanından öğrenilir. En az 30 doğrudan geçmiş kayıt gerekir. Düzeltme `n/(n+50)` ile küçültülür. 4/8/12 dakikalık geçmiş süre dilimleri, 0/0,25/0,5/1 güçleriyle değerlendirilir. Düzeltme yapılmaması da adaydır. Güç ve dilim yalnız önceki günlerin 120 dakikalık dağıtım sonrasındaki MAE'siyle seçilir. B2'ye dönülmüş kayıt düzeltme öğrenmekte kullanılmaz.

## İki aşamalı beklenti ve takım senaryosu

\[
p_i=P(Y_i>0\mid X_i),\qquad
\mu_i=E[Y_i\mid Y_i>0,X_i],\qquad
E[Y_i\mid X_i]=p_i\mu_i.
\]

`Y_i` H2 saniyesi, `X_i` devrede kullanılabilen girdilerdir. Olasılık bütün geçmiş uygun adaylardan, pozitif ortalama gerçekten H2 oynamış önceki oyuncu-maçlardan öğrenilir. İki desteğin her biri için en az 30 geçmiş kayıt gerekir. UI’daki 0/5/10/20 geçmiş pencere seçimi incelemenin gruplamasını değiştirir. Bu deneyde göreli rol girdisi sezon başından önceki NBA gününe kadarki geçmişten gelir.

Ham çarpım ve R11'in 120 dakika dağıtımı sonrasındaki nokta tahmini ayrı etiketlenir.

Ortak dağılım, takım-maç başına önceden sabitlenmiş 256 tekrar üretir. Olasılıklar önceki günlerin örneklem dışı tahmin/sonuç çiftleriyle isotonic kalibre edilir. Bernoulli katılım dağılımına en az beş oyuncu koşulu tam uygulanır. Oyunculara bağımsız süre çekmek yerine önceki bir takımın pozitif süre hataları blok olarak örneklenir ve geçmiş rol sırasındaki konumla eşlenir.

Her tekrarda oynayanlar en az bir saniye, en çok 1440 saniye alır. Oynamayanlar sıfır kalır. Aktif oyuncuların sınırlandırılmış en küçük kareler dağıtımı ve tam saniye yuvarlaması takım toplamını 7200 saniyeye getirir.

\[
\hat p_i={1\over256}\sum_s 1(t_{is}>0),\quad
\hat E_i={1\over256}\sum_s t_{is},\quad
\hat\mu_i={\sum_s t_{is}\over\sum_s 1(t_{is}>0)}.
\]

Hiçbir tekrarda oynamayan oyuncunun koşullu ortalaması tanımsız kalır. Medyan, P10 ve P90 aynı matrisin oyuncu marjinallerinden hesaplanır. Ortalama beklentiler takımda 7200 saniyeyi toplar. Marjinal medyanların veya aralık uçlarının takımda 120 dakika toplaması beklenmez.

| Başlangıç kuralı | Değer |
| --- | --- |
| Olasılık kalibrasyonu | En az 100 önceki kayıt, her sonuç sınıfında en az 10 kayıt |
| Senaryo desteği | En az 5 geçmiş NBA günü, 20 takım bloğu, 100 pozitif süre hatası |
| Hata bloğu penceresi | Son 512 uygun takım-maç |
| Devre farkı bağlamı | Mutlak fark `[0,5)`, `[5,10)`, `[10,20)`, `[20,∞)` |
| Bağlam desteği | Aynı fark aralığında en az 20 blok; aksi halde önceki blok havuzu |
| Belirsizlik ölçeği | Önceki yüzde 80 aralık skoru ile 1 / 0,75 / 1,25 seçimi, varsayılan 1 |
| Ölçek seçimi desteği | En az 5 desteklenen gün, 100 önceki oyuncu-maç |

B2 yalnız nokta tahmini yedeğidir. Olasılık ve koşullu süre ayrı desteklenir. Öğrenilmiş olasılık varken süre desteği eksikse olasılık korunur. Ortak senaryo desteklenmiyorsa o yöntemin iki aşamalı nokta tahmini kullanılabilir; nihai senaryo yardımcı çıktıları boş kalır. Uydurulmuş olasılık veya aralık kaydedilmez.

## Ekran ve kalıcı kayıt

Yeni bölüm ayrı Aç/Kapat düğmesiyle açılır. Ana raporda dört ailenin sonuç özeti, bütün 40 yöntem, kendi referansına göre MAE farkı ve maç kümeli yüzde 95 aralığı vardır. Süre dilimleri, tekil sıra ve ilk k gruplarında MAE ve fazla/eksik/tam eşleşme yüzdeleri gösterilir. H1, devre farkı, sezon/takım, depth chart, gerçek ilk beş, geçmiş pencere/destek ve B2 filtreleri desteklenir. Oyuncu-maç ayrıntıları sayfalıdır.

Günlük eğitim geçmişi yalnız kullanıcı açtığında yüklenir. Seçili model/yöntem ve sezonun eğitimde son günü, eğitim sayısı, pozitif eğitim sayısı, kalibrasyon kesimi ve gerçek ayarları açılabilir. Takım veya oyuncu filtreleri modelin eğitim geçmişini değiştirmez.

Olasılık Brier/log loss ile, pozitif ortalama gerçekten oynayanlarda MAE ile ölçülür. Ham veya senaryo beklentisinin MAE'si ve marjinal medyanın MAE'si kendi destek paydalarıyla ayrı gösterilir. P10–P90 kapsaması ortalama genişlik ve destek sayısıyla birlikte yorumlanır. Ana operasyonel ölçü bütün ortak oyuncu-maçlarda 120 dakika dağıtımı sonrası MAE'dir.

`ml.h2_hurdle_runs/days` kaynak, ayar, kod/paket sürümü ve eğitim checkpoint'lerini saklar. `methods/rows` kırk yöntemin tahmin ve yardımcı çıktılarını, `calibration` gün başındaki kanıtı, `scenarios` sıkıştırılmış uint16 ortak matrislerini saklar. Ana rapor ve 40 alt rapor `reports` tablosuna bağlanır. Tahminler, kalibrasyon kaydı ve senaryo matrisi gün/model başına aynı transaction'da saklanır; ancak bundan sonra günün sonuçları gelecek güne aktarılır. Kesinti tam günlük checkpoint'ten devam eder. Koşu tamamlanana kadar raporlar yayın görünümüne girmez.

Migrasyonlar `20261116210000_AddH2HurdleExperiments`, `20261116210500_AddH2HurdleResults`, `20261116211000_EnforceH2HurdleSupport`. İkinci bölümün API'si `/api/models/h2-minutes/hurdles` altında liste, ilerleme, options, metrics, players ve timeline uçlarıdır. Aynı modal Reports'ta `/api/reports/{id}` ile kullanılır.

## Sayısal sonuçlar

Aşağıdaki bütün değerler aynı 110.942 oyuncu-maçta, 120 takım dakikası dağıtımı sonrası MAE saniyesidir.

| Model | Çekirdek referans | Tek aşamalı + rol | Geçmişten grup düzeltmesi | İki aşamalı rol + fark ikisinde | Ortak senaryo + rol |
| --- | ---: | ---: | ---: | ---: | ---: |
| Ridge | 173,37 | 173,18 | 170,70 | 172,12 | 172,27 |
| Random Forest | 172,81 | 173,06 | 169,95 | 172,97 | 172,61 |
| CatBoost | 171,46 | 171,41 | 168,35 | 170,76 | 171,25 |
| EBM | 173,15 | 173,89 | 171,52 | 172,80 | 173,58 |

En düşük gözlenen hata **CatBoost + geçmişten seçilen grup düzeltmesinde 168,35 saniye**, yani yaklaşık **2 dakika 48 saniye**. Kendi çekirdek referansına göre kazanım **3,11 saniye, yaklaşık %1,82**. Maç kümeli yüzde 95 kazanım aralığı **2,62–3,61 saniye**. Dört sezonun her birinde hata azalması görülür. Çok sayıda aday karşılaştırıldığı için bu sonuç keşifsel seçim olarak kayıtlıdır.

Göreli rolü tek başına eklemek CatBoost için 0,06 saniyelik, belirsizlik aralığı sıfırı içeren bir değişim verir. Random Forest ve EBM rol eklenince hafif kötüleşir. Geçmiş hatadan öğrenilmiş düzeltme dört ailede de en düşük MAE veren yöntemdir. Kazanç sınırlıdır; yalnız daha karmaşık bir yapı eklemek büyük bir doğruluk sıçraması sağlamamıştır.

### CatBoost devre farkı deneyi

| Rollü iki aşamalı sürüm | MAE, saniye |
| --- | ---: |
| Devre farkı iki aşamada da yok | 178,08 |
| Yalnız oynama olasılığında | 175,68 |
| Yalnız pozitif sürede | 172,04 |
| İki aşamada birlikte | 170,76 |

Devre farkını iki aşamada birlikte kullanmak aynı yapı içindeki en iyi sonucu verir. Çekirdek referans da fark bilgisini kullanır. Bu tablo aynı iki aşamalı yapıda bilginin hangi aşamaya katkı verdiğini ölçer.

### Oyuncu grupları

CatBoost grup düzeltmesinde geçmiş ortalama tam maç süresi 0–8 dakika olan 26.917 kayıtta MAE 10,37 saniye azalır. 32–40 dakika grubundaki 13.988 kayıtta azalma 3,00 saniyedir. 16–24 ve 24–32 dakika gruplarında yaklaşık 0,41 ve 0,18 saniyelik kötüleşme vardır. Kazanım gruplara eşit dağılmaz.

Geçmiş süre sırasına göre ilk oyuncuda kazanım 2,39 saniye, ilk beş oyuncunun toplam grubunda 1,04 saniyedir. Ana rotasyondaki oyuncuların hatası hâlâ yüksektir. Sonraki kabul incelemesinde bu gruplar ve sezon kararlılığı ayrıca izlenmelidir. 40–48 dakika grubunun yalnız 30 kaydı vardır; bu küçük grubun büyük farkı bir karar gerekçesi olarak kullanılmaz.

### Olasılık ve belirsizlik

Ortak senaryo yardımcı çıktıları yöntem başına 106.794 oyuncu-maçta desteklenir. Sekiz ortak senaryo sürümünün her birinde 8.406 takım-maç, toplam **67.248 saklı takım dağılımı ve 17.215.488 tekrar** vardır. Her tekrar 7200 saniyeyi sağlar.

Genel P10–P90 kapsamı aile/sürüme göre yaklaşık %80,6–81,8 aralığındadır. Ortalama aralık genişliği yaklaşık 8–9 dakikadır. Toplam kapsama tek başına bütün grupların aynı ölçüde iyi kalibre olduğu anlamına gelmez. CatBoost/çekirdek ortak senaryosunda 0–8 dakika grubunun kapsamı %87,27, 24–32 dakika grubunun %76,10, 32–40 dakika grubunun %77,40 düzeyindedir. Grup desteği ve genişlik UI üzerinde birlikte incelenir.

Marjinal medyanın daha düşük MAE vermesi, 120 dakikalık takım nokta tahmininden daha iyi bir operasyonel yöntem seçildiği anlamına gelmez. Medyanın destek paydası ve bütçe sözleşmesi ayrıdır. Rapor bu çıktıları kendi adlarıyla ve paydalarıyla saklar.

## Doğrulama ve arşiv

- [Dondurulmuş deney, girdi ve paket sözleşmesi](../verification/h2-r14b-deney-sozlesmesi-2026-11-16.json).
- [40 yöntemin tam sonuçları, sezonlar ve gruplar](../verification/h2-r14-ikinci-bolum-sonuclari-2026-11-16.json).
- [13.896 paket ve geçmiş rol bilgilerinin denetimi](../verification/h2-r14b-egitim-arsivi-2026-11-16.json).
- [112 bağımsız bileşen eğitimi ve 96 varyant eşleşmesi](../verification/h2-r14b-yeniden-egitim-kontrolu-2026-11-16.json).
- [Bellek düzeni hassasiyeti ve sayısal tekrar kontrolü](../verification/h2-r14b-sayisal-tekrar-kontrolu-2026-11-16.json).
- [Bütün senaryolar, takım bütçeleri ve 3.070 canlı API ölçümü](../verification/h2-r14b-bagimsiz-yayin-kontrolu-2026-11-16.json).
- [Bütün günlük düzeltme, olasılık kalibrasyonu ve ölçek seçimlerinin bağımsız tekrarı](../verification/h2-r14-kalibrasyon-tekrar-kontrolu-2026-11-16.json).
- [Dört ailede güncel ve gelecek H2 değişikliğinin önceki çıktılara etki etmemesi](../verification/h2-r14-gelecek-sonuc-yalitimi-2026-11-16.json).
- [Olasılık yasası ve bağımsız projeksiyon testleri](../verification/h2-r14-ortak-dagilim-kontrolu-2026-11-16.json).
- [Yayın tekrarının kayıtları koruması](../verification/h2-r14-yayin-tekrar-kontrolu-2026-11-16.json).
- [Tamamlanmış eğitim CLI tekrarının sıfır yeni eğitimle tamamlanması](../verification/h2-r14b-tamamlanmis-egitim-tekrari-2026-11-16.json).

İlk bağımsız Ridge kontrolünde, aynı sayısal matrisin C/F bellek düzeni StandardScaler toplamlarının son basamaklarını ve lojistik optimizasyonun durma noktasını değiştirdi. Aynı hesap düzeni bağımsız kurulduğunda 112 eğitimin çıktıları birebir eşleşti. Eğitim kodu ve tahminler değiştirilmedi, doğrulama toleransı genişletilmedi. Ayrı hassasiyet kanıtında görülen en büyük çarpım farkı 0,04134 saniyedir.

882 izole HTTP/DB kontrolü ve 266 UI testi geçti. Gerçek yayınla 14 tarayıcı kontrolü, yeni akışta 30 senaryo kontrolü ve arşiv görünümünde 20 regresyon kontrolü geçti. UI kanıtları kardeş `ui/docs/verification/h2-r14-part2-live.json` dosyasında ve yanında üç ekran görüntüsündedir.

## Karar ve sıradaki iş

**R14 araştırma ve geliştirme teslimatı tamamlandı.** İlk bölümün arşiv incelemesi korunur, ikinci bölümün 40 yöntemi ve 41 raporu yayımlanır. Bu adımın öne çıkan nokta tahmini adayı CatBoost grup düzeltmesidir. Olasılık ve belirsizlik için ortak takım dağılımı ayrı bir çıktı sağlar.

R15 deney yönetimi ve ayar akışını tamamlar. R16–R17 performansın dönem/grup kararlılığını ve nihai seçim koşullarını değerlendirir. 2025–2026 bu araştırmada geliştirme kapsamındadır. H2 ekranındaki checklist işaretlerini kullanıcı yönetir.

[Çalıştırma, ayarlar ve tekrar üretim](../../tools/h2_hurdle/README.md).

