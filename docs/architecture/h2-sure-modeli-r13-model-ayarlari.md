# R13 · Dört modelin girdi kümesi ve ayar seçimi

R13, her maç günü için oyuncunun ikinci yarı süre tahminini hangi girdi kümesi, öğrenici ve ayarla üretmenin fayda sağladığını ölçer. Günlük eğitim aynı sezonun önceki NBA maç günlerine dayanır. Ayar, girdi kümesi ve model seçimi de yalnız önceki günlerin arşivlenmiş tahmin hatalarını kullanır.

## Önceden kaydedilen deney

R12 kaynak kimliği `c5cd5a0e-ce23-5731-b1d7-c762fbb9c014`, R11 kaynak kimliği `cd594fa0-9f37-57eb-a1e0-3300eedd6f22`. R13 kimliği `ca7dd542-9935-51ab-ac00-7497291d741a`. Aynı R03 oyuncu kadroları ve Q3 + Q4 hedefleri dört normal sezonda değerlendirilir. 2022–2023 sezonunda 1 Ocak öncesindeki kayıtlar aynı sezonun eğitim geçmişidir.

| Girdi kümesi | Sütun | İçerik |
| --- | ---: | --- |
| Çekirdek | 32 | Sezon içi ve son 5/10/20 maçın H1/H2 kart özetleri, geçerli gözlem sayıları, rol, güncel H1, devre farkı ve rolle etkileşimleri |
| Seçilmiş | 34 | Çekirdeğe kişisel H1 süre sapması ve Q2−Q1 süre farkı eklenir |
| Geniş | 120 | R12’nin bütün süre, trend, kadro/transfer, faul, ham üretim, kişisel üretim sapması ve Q4 girdileri |

Her kümenin eğitimi kendi girdileri ile gerçekleşen H2’si bilinen geçmiş satırlardan oluşur. Bütün kümelerin aynı 120 sütunu şart koşan eğitim filtresini devralması sade kümenin ek kaynaklarını engellerdi. Aynı kümede dört öğrenici ve üç ayar aynı geçmiş eğitim satırlarını kullanır. Eğitim için en az 30 önceki oyuncu-maç gerekir.

| Model | Başlangıç | Orta | Esnek |
| --- | --- | --- | --- |
| Ridge | α = 1 | α = 10 | α = 0,1 |
| Random Forest | 12 ağaç, derinlik 6, yaprakta en az 12 | 24 ağaç, derinlik 8, yaprakta en az 8 | 40 ağaç, derinlik 10, yaprakta en az 6 |
| CatBoost | 24 tur, derinlik 4, öğrenme hızı 0,15 | 64 tur, derinlik 5, hız 0,10 | 128 tur, derinlik 6, hız 0,08 |
| EBM | 32 tur, 32 dilim, 2 etkileşim | 64 tur, 32 dilim, 2 etkileşim | 96 tur, 64 dilim, 4 etkileşim |

Ridge’in orta ayarı katsayıları daha fazla sınırlar, esnek ayarı daha az sınırlar. EBM öğrenme hızı bütün ayarlarda 0,12’dir. Diğer sabit ayarlar, kütüphane sürümleri ve rastgele tohum 42 koşu kaydındadır. 579 maç günü, dört model, üç girdi kümesi ve üç ayar toplam 20.844 günlük tahmin paketi oluşturur. Her paket oyuncu kimliklerini ve ham tahminleri saklar. Günlük eğitim süreleri ayrıca ölçülür.

## Önceki günlerle seçim

Her model ve girdi kümesindeki üç ayarın önceki tarihlerde ürettiği tahminler kullanılır. Bir ayarın takım tahmini, uygun kadrodaki bütün adayların ham sürelerine R11’in aynı 120 dakika dağıtımı uygulanarak oluşturulur.

Bir model/küme için en az beş önceki doğrulama günü ve 100 ortak oyuncu-maç oluştuysa, aynı sezonun o tarihten önceki bütün uygun doğrulamalarında en düşük dağıtım sonrası ortalama mutlak hatayı veren ayar seçilir. Doğrulama kadrosunun bütün adaylarında öğrenilmiş tahmin bulunmalıdır. Eşitlikte başlangıç, orta, esnek sırası kullanılır. Destek oluşana kadar başlangıç ayarı geçerlidir.

Örneğin 10 Mart günü seçilen ayar için doğrulamanın son tarihi 9 Mart veya daha önceki bir NBA maç günüdür. 10 Mart’ın sonuçları sonraki günlerin seçimine katılır. Sezon değişince önceki sezonun doğrulama hataları seçimden çıkar. Her günün seçiminde destek sayıları, kullanılan son tarih, bütün aday ayarların geçmiş hataları ve seçilen parametreler saklanır.

İki ek günlük seçim yöntemi de ölçülür. İlki her öğrenicide çekirdek, seçilmiş ve geniş küme arasında seçim yapar. İkincisi dört öğrenici ile üç kümenin tamamından seçim yapar. İkisinde de adaylar, kendi gününde yalnız geçmişe göre ayarı seçilmiş tahmin akışlarıdır. Farklı küme/model seçimleri tüm adayların önceki hatası üzerinden yapılır. Tahmini bulunmayan oyuncuda B2 kullanımı bu hataya dahildir. Aynı destek eşiği uygulanır. Başlangıç kümesi çekirdek, modeller arası başlangıç Ridge’dir.

Tamamlanan dört sezonun genel hatası en düşük olan aday ayrıca raporlanır. Bu sıralamanın bütün dönemleri görmesi ile her maç günü yalnız geçmişten seçim yapan akışın kapsamı raporda açıklanır. Dört sezon daha önce R12’de de kullanıldığından sonuçlar geliştirme karşılaştırmasıdır.

## Kapsam ve hata ölçümleri

| Küme | Doğrudan model tahmini bulunan oyuncu-maç | Tam kadro öğrenilmiş ortak oyuncu-maç |
| --- | ---: | ---: |
| Çekirdek | 110.785 | 110.785 |
| Seçilmiş | 100.338 | 68.294 |
| Geniş | 98.019 | 53.990 |

110.942 adayın tamamı bütün yöntemlerde değerlendirilir. Tahmini üretilemeyen oyuncuya ham B2 uygulanır, ardından takımın bütün adayları birlikte 120 dakikaya dağıtılır. Çekirdek kümede yalnız sezonların açılış gecelerindeki 157 oyuncu-maç ilk eğitim öncesi B2’ye döner. Yeni takımındaki ilk beş kadro maçındaki 3.561 kaydın 3.525’inde çekirdek küme öğrenilmiş tahmin üretebilir. Aynı koşulda seçilmiş ve geniş kümenin doğrudan tahmini bulunmaz.

Ortak karşılaştırma bütün girdi kümelerinde tam kadro öğrenilmiş tahmin bulunan 53.990 oyuncu-maçı kullanır. Bir küme içindeki dört öğrenicinin kendi tam kadro kapsamı ayrıca gösterilir. Farklı kapsamlardaki iki ortalama doğrudan üstünlük hesabında kullanılmaz.

Ana ölçü takım dağıtımı sonrası ortalama mutlak hatadır. RMSE, ham hata, imzalı hata, B2’ye göre ve başlangıç ayarına göre eşlenmiş kazanım ve maç bazında yaklaşık %95 aralıklar raporlanır. Sezon ve rol, devredeki sabit B2 beklentisine göre iki dakikalık dilimler, devre skor farkı, yüksek faul ve erken transfer koşulları incelenir.

## Sonuçlar ve R14 adayı

110.942 oyuncu-maçın tamamında, B2 kullanılanlar dahil, günlük ayarı yalnız geçmişten seçilen yolların dağıtılmış ortalama mutlak hataları aşağıdadır.

| Model | Çekirdek MAE (sn) | Seçilmiş MAE (sn) | Geniş MAE (sn) |
| --- | ---: | ---: | ---: |
| Ridge | 173,37 | 173,11 | 172,86 |
| Random Forest | 172,81 | 171,98 | 172,17 |
| CatBoost | 171,46 | 171,69 | 171,09 |
| EBM | 173,15 | 173,58 | 173,68 |

Aynı oyuncu-maçlarda B2 hatası **174,24 saniyedir**. En düşük gözlenen hata, günlük ayarı seçilen CatBoost/geniş yolunda **171,09 saniye** oldu. B2’ye göre oyuncu başına kazanç **3,15 saniye**, yaklaşık %95 aralığı **+2,09 ile +4,21 saniye**. Aynı girdi kümesinin başlangıç ayarına göre kazanç **4,70 saniyedir**.

CatBoost/çekirdek **171,46 saniye** hata verdi. B2’ye göre kazanç **2,78 saniye**, yaklaşık %95 aralığı **+1,57 ile +3,99 saniye**. Genişin çekirdeğe göre ölçülen ek kazancı **0,37 saniye** ve aralık **−0,07 ile +0,81 saniye**. İlk sezon dışındaki üç sezonda ayrı ayrı bu farkın belirsizlik aralığı sıfırı kapsıyor.

**R14 için önerilen başlangıç CatBoost ve çekirdek girdi kümesidir.** Çekirdeğin 32 sütunu, 110.785 kayıtta doğrudan öğrenilmiş tahmin sağlar. Genişin 120 sütunu 98.019 kayıtta doğrudan tahmin sağlar. Daha geniş girdilere geçiş için dönemler arasında gösterilmiş ek kazanç arama kuralı bu incelemede çekirdeği destekler. R13 raporu en düşük gözlenen hatayı veren geniş kümeyi ayrıca kaydeder. [Aynı oyuncu-maçlarda CatBoost girdi karşılaştırması](../verification/h2-r13-catboost-girdi-karsilastirmasi-2026-11-16.json).

Her maç günü hem model hem girdi kümesi hem de ayarı geçmiş hatadan seçen ortak yöntem **171,59 saniye** hata verdi. B2’ye göre kazancı **2,65 saniye**, yaklaşık %95 aralığı **+1,53 ile +3,77 saniye**. 5.876 kayıtta B2 kullandı. Bu seçim akışının bütün kapsamı ayrı puanlandı. Bütün dönem sonuçlarıyla en iyi gözlenen yolun seçildiği sıralama başka bir karar kaydıdır.

Çekirdek CatBoost’un B2’ye göre yaklaşık %1,59, en iyi gözlenen geniş yolun yaklaşık %1,81 MAE kazancı var. Planın ilerleyen aşamalar için kaydettiği %5 kazanım hedefi henüz karşılanmadı. R14’te sıfır süre ve oynanırsa süre tahminini ayrı öğrenen aday sınanacak. [Dört model, sezonlar ve oyuncu gruplarında R13 sonuçları](../verification/h2-r13-model-ve-ayar-karsilastirma-2026-11-16.json).

## Doğrulama

36 model/küme/ayar birleşiminin günlük tahminlerinden 313.632 takım dağıtımı bağımsız bir hesapla yeniden üretildi. 9.843 günlük seçim, yalnız önceki günlerin dağıtılmış mutlak hata toplamları ve aynı başlangıç kurallarıyla eşleşti. 49 raporun 25 sezon/rol seçimindeki 6.675 ortak/küme içi/tüm aday ölçümü doğrulandı. [Bağımsız seçim ve hata kontrolü](../verification/h2-r13-bagimsiz-kontrol-2026-11-16.json).

Geniş/başlangıç ayarlarının 2.316 günlük paketteki 443.768 oyuncu kaydı R12’nin tam girdi sürümüyle birebir eşleşti. 392.076 sayısal tahmin ve 51.692 eksik tahmin konumu denetlendi. [R12 tutarlılık kontrolü](../verification/h2-r13-r12-tutarlilik-2026-11-16.json).

Her model/küme/ayar birleşiminde bir tarih için toplam 36 eğitim, kendi geçmiş satırlarından bağımsız yeniden kuruldu. 6.496 oyuncu kaydında 6.305 sayısal tahmin ve 191 eksik tahmin konumu eşleşti. En büyük sayısal fark 1,14 × 10⁻¹² saniyeydi. Üretim komutunun tekrarı aynı 20.844 kontrol noktasını kullanıp yeni kayıt oluşturmadan tamamlandı. [Yeniden eğitim kontrolü](../verification/h2-r13-yeniden-egitim-kontrolu-2026-11-16.json).

## Ekranlar ve tekrar üretim

H2 Süre Modeli sayfasındaki R13 bölümü eğitim ilerlemesini ve rapor başlıklarını gösterir. Model Karşılaştırma sayfasındaki R13 bölümünden aynı sonuçlar açılır. Reports’ta bir genel karşılaştırma, 36 sabit aday ve geçmişe göre ayarı seçilen 12 model/küme deneyi kendi raporuna sahiptir. Günlük seçim geçmişi, model/küme veya ortak yöntem ve sezon filtresiyle sayfalı olarak okunur.

Migrasyon `20261116190000_AddH2TuningReports`. Sunucunun `tools/h2_tuning` dizinindeki çalıştırıcılar, H2 karşılaştırma Python ortamını ve proje libpq bağlantısını kullanır.

`server` dizininden aşağıdaki komutlar kullanılabilir.

```sh
tools/h2_comparison/.venv/bin/python tools/h2_tuning/train.py \
  --workspace /tmp/h2-r13-publication --source c5cd5a0e-ce23-5731-b1d7-c762fbb9c014
tools/h2_comparison/.venv/bin/python tools/h2_tuning/publish.py \
  --work /tmp/h2-r13-publication --run ca7dd542-9935-51ab-ac00-7497291d741a
tools/h2_comparison/.venv/bin/python tools/h2_tuning/verify_results.py \
  --run ca7dd542-9935-51ab-ac00-7497291d741a
```
