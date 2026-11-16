# R10 · H2 süre tahmininde altı araştırmanın sonuçları

16 Kasım 2026 tarihli yayında, devrede bilinen girdilerin oyuncunun ikinci yarı süresiyle ilişkisi ve tahmine ölçülmüş katkısı altı soruda incelendi. Dört modelde ve dört sezonda en tutarlı iki bulgu güncel H1 süresinin ve devre farkını rol ve geçmiş Q4 ile birlikte kullanmanın katkısıydı. Her araştırmada kontrol edilen temel sürüm farklıdır.

## Tahmini ne kadar iyileştirdi?

Aşağıdaki değerler, aynı modelde temel sürümün ortalama mutlak hatasından incelenen sürümün hatasının çıkarılmasıyla elde edilen saniyelerdir. Pozitif değer hatada azalma anlamına gelir. Bir satırda dört model ve bütün girdi sürümleri aynı oyuncu-maçları kullanır.

| Soru | Karşılaştırma | Ortak oyuncu-maç | Ridge | Random Forest | CatBoost | EBM |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| H01 | Geçmiş ve role güncel H1 ekleme | 110.785 | +37,68 | +32,17 | +32,08 | +33,74 |
| H02 | Güncel H1, geçmiş ve role trend, kadro ve transfer ekleme | 110.785 | −0,004 | −0,05 | −0,18 | −0,11 |
| H03 | H1 ve role kişisel H1 sapmasını ve çeyrek dağılımını ekleme | 100.338 | +0,77 | +0,71 | +0,55 | −0,82 |
| H04 | H1, rol ve kadroya faul düzeyleri ve çeyrek faul farkını ekleme | 110.785 | +0,24 | +0,14 | +0,03 | −0,32 |
| H05 | H1, rol, kadro ve faul bilgilerine ham H1 istatistiklerini ekleme | 105.772 | +0,57 | +0,50 | +0,22 | −0,12 |
| H06 | R08 ham girdilerine devre farkı, açık rol etkileşimi ve geçmiş Q4 ekleme | 110.785 | +7,12 | +7,09 | +6,37 | +7,65 |

H01 ve H06’da kazanım, her araştırmanın 16 model-sezon karşılaştırmasının tamamında pozitifti. H02’de son sürümün dört sezonluk ortalaması dört modelde de temel sürümün gerisinde kaldı. Transfer sonrasındaki veya öncelikli takım arkadaşının olmadığı maçlarda tek tek girdilerin katkısı R12 için açık bir sorudur. H03–H05’te küçük kazanımların yönü modele göre değişti. Her raporda ara sürümler kendi karşılaştırma girdileri ve maç bazında hesaplanmış yaklaşık %95 aralıkla izlenebilir.

## Uzun veya kısa süre beklenen oyuncularda hata

Grafiğin yatay ekseni seçilen modelin maç devresinde tahmin ettiği süre, dikey ekseni aynı oyuncu-maçlarda gerçekleşen ortalama H2 süresidir. Oyuncu-maçlar yuvarlanmamış tahminlerine göre iki dakikalık dilimlere yerleşir. Her noktanın yatay konumu o dilimdeki gerçek ortalama tahmindir. İki dakikalık genişlik yalnız grafik gösterimi için kullanılır. Takımın skoruna etkisini veya kabul edilebilir bir hatayı tanımlamaz.

Örneğin H06’daki Ridge modeli için tüm roller ve sezonlar birlikte şöyledir.

| Beklenen süre | Oyuncu-maç | Ortalama tahmin | Ortalama gerçekleşen | İmzalı hata (sn) | MAE (sn) |
| --- | ---: | ---: | ---: | ---: | ---: |
| 8–10 dk | 12.936 | 8,99 dk | 9,40 dk | −24,68 | 198,07 |
| 16–18 dk | 11.100 | 16,89 dk | 16,85 dk | +2,71 | 161,39 |
| 20–22 dk | 278 | 20,58 dk | 17,96 dk | +157,30 | 197,90 |

Bu örnekte beklenen süre yükseldikçe hata tek yönde ilerlemiyor. 16–18 dakika diliminde ortalamalar yakınken tek bir oyuncu-maçtaki mutlak hata ortalama 2 dakika 41 saniye. 20–22 dakika diliminde model ortalama 2 dakika 37 saniye fazla tahmin etti. Bu son tahmin 234 maçtan geliyor ve imzalı hatanın maç bazlı yaklaşık %95 aralığı +123,20 ile +191,40 saniye. H2 sonunda gerçekten uzun oynamış oyuncuların seçilmesi farklı bir soruya cevap verir. İki grubun hata yönleri farklı olabilir.

## Oyuncu içi ilişki ve oyuncular arasındaki fark

Her raporda seçili rol ve sezonda girdi ile gerçekleşen H2 arasındaki iki betimleyici eğim hesaplanır. Aynı oyuncunun aynı takım ve sezondaki maçlarını karşılaştıran eğim, girdiden ve H2’den ilgili grubun ortalaması çıkarılarak bulunur. Gruplar arası eğim ise her oyuncu–takım–sezon için bir ortalama kullanır ve gruplara eşit ağırlık verir. Her iki değer, girdinin bir birimine karşılık gelen H2 saniyesi olarak gösterilir.

H01’de aynı oyuncunun aynı takım ve sezonda H1’de bir dakika daha uzun oynamasına, ortalama **41,06 saniye daha uzun H2** eşlik etti. Oyuncu–takım–sezon ortalamaları arasındaki karşılık **52,01 saniye** oldu. Bu gözlemsel eğimlerde diğer değişkenler sabitlenmez. Maçın gidişatı ve rol değişimi gibi etkenler her iki süreyi de etkileyebilir. Girdinin tahmine katkısı ayrı eşlenmiş deney tablosundan okunur.

## R12’ye taşınacak adaylar

| Soru | Aday | Sonraki deney |
| --- | --- | --- |
| H01 | Güncel H1 ve H1’in sıfır olması | R11 takım dakika dağıtımı uygulandığında kazancın rol ve sezona göre korunmasını kontrol et. |
| H02 | Süre eğimi, öncelikli oyuncunun yokluğu ve yeni takım geçmişi | Her bileşeni ayrı çıkar, transfer ve kadro eksiği koşullarındaki değişimi incele. |
| H03 | Kişisel H1 sapması ve Q2−Q1 süre farkı | Güncel H1 korunurken her bir girdinin katkısını ayrı ölç. |
| H04 | Faul düzeyi ve Q2−Q1 faul farkı | Yüksek faul yükündeki katkıyı benzer H1 ve rolde incele. |
| H05 | Ham H1 üretimi | Şut, top kullanımı, ribaund ve savunma gruplarını ayrı ayrı çıkar. |
| H05 | Ham üretime eklenen kişisel sapmalar | Ham üretim korunurken, aynı oyuncu-maçlarda ek bilgi getirip getirmediğini kontrol et. |
| H06 | İmzalı ve mutlak devre farkı ile rol etkileşimi | Takım dakika dağıtımı sonrası ilk beş ve yedekler üzerindeki katkıyı incele. |
| H06 | Son dört kadro maçında Q4 oynama oranı, süresi ve gözlem sayısı | Rol ve devre farkı korunurken geçmiş Q4 çıkarıldığında hatanın nasıl değiştiğini ölç. |

## Kapsam, arşiv ve kullanım

2022–2023 sezonunun 1 Ocak 2023’ten sonraki uygun maçları ile sonraki üç normal sezon kapsandı. İlk sezonun önceki 545 uygun maçı kronolojik eğitim geçmişidir. İki kaynak karşılaştırması aynı R08/R03 zincirine dayanır. R10 bu arşivlerin maç öncesi ve H1 girdilerini okur, devrede üretilmiş tahminleri saklanmış H2 sonucuyla eşleştirir. Sezonluk depth chart kullanımı önceki proje kararına uyar. Takım dakika tahsisi R11’de, süre hatasının skor tahminine etkisi skor modeliyle değerlendirilecektir.

**H2 Süre Modeli → R10** bölümünde altı araştırmayı ve sekiz R12 adayını görebilirsiniz. **Reports → R10** başlıklarının her biri kendi modalında açılır. Model, sezon ve rol seçimleriyle örnek sayısı, hata, belirsizlik, kalibrasyon grafiği ve oyuncu içi ilişki birlikte değişir. Yaklaşık %95 aralıklar aynı maçın oyuncularını bir arada tutar. Bu aralıklar grup ortalamasının belirsizliğini ölçer. Tek bir maçta aralık üretilemez ve boş süre diliminde tahmin noktası çizilmez. Oyuncunun farklı maçları arasındaki bağımlılık için ayrı bir düzeltme yapılmadı. Aynı dört sezondan gelen bulgular ileriye dönük R12 hipotezleri olarak kaydedildi.

Yayın kimliği `77f86ef3-96f8-5174-a7d8-1d532c1d7a62`. Altı rapor, model × sezon × rol düzeyinde 600 seçim ve grafikler için 7.200 süre dilimi kaydı içerir. Ayrı bir SQL hesabı oyuncu-maç tahminlerinden **gözlem içeren 480 seçimdeki** ortalamaları ve **3.854 dolu grafik diliminde** örnek sayısını, imzalı hatayı, MAE’yi ve belirsizlik aralığını doğruladı. Geri kalan seçim veya dilimlerin gözlemi yoktur. [Rapor kimlikleri, kapsam ve model sonuçları](../verification/h2-r10-arastirma-yayini-2026-11-16.json) · [Bağımsız sayısal kontrol](../verification/h2-r10-kalibrasyon-kontrolu-2026-11-16.json).

## Yayını yeniden üretme

API’nin R10 migrasyonu uygulanmış bir veritabanında, `server/tools/h2_research` dizininden aşağıdaki komutlar çalıştırılabilir. Python ortamı ve PostgreSQL bağlantısı mevcut H2 karşılaştırma çalıştırıcısıyla ortaktır. Yayım komutu, yerel eğitim kodu ve özellik sırasının kaynak koşuların kayıtlı sürümleriyle uyuştuğunu kontrol eder. Aynı kaynaklarla tekrar çalıştırıldığında altı raporun kimlikleri ve sonuçları doğrulanır.

```sh
../h2_comparison/.venv/bin/python release.py \
  --comparison 2d34697e-114e-40e7-bc27-d60c0133bca5 \
  --r09 aac579aa-8080-4cab-9382-1262b2437806 --publish
../h2_comparison/.venv/bin/python verify_slices.py \
  --publication-id 77f86ef3-96f8-5174-a7d8-1d532c1d7a62 \
  --output ../../docs/verification/h2-r10-kalibrasyon-kontrolu-2026-11-16.json
```
