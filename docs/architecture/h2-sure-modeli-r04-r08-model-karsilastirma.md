# R04–R08 · İkinci yarı süre tahmininde dört model

**Model Karşılaştırma** ekranı, bir araştırmada aynı bilgilerle hangi modelin daha az hata yaptığını ve aynı modelde bilgi eklenince hatanın nasıl değiştiğini gösterir. Yeni karşılaştırma düğmesiyle beş araştırma için dört model birlikte çalıştırılır. Model ayarlarını başlatma formunda değiştirebilirsiniz. Geçmiş koşuyu, o adımın girdi sürümünü, sezonu, oyuncu grubunu ve takımın devre durumunu seçerek kaydedilen tahminleri inceleyebilirsiniz.

| Araştırma | Başlangıç ve denenen girdiler |
| --- | --- |
| R04 | Sezon içi ve son 5/10/20 maçtaki H1/H2 süreleri, geçerli gözlem sayısı, depth chart rolü ve ilk beş durumu. İkinci sürüm güncel H1’i ekler. |
| R05 | R04’ün H1 dahil girdilerine sırasıyla son 5/10/20 maçın süre eğimleri, pozisyondaki kadro eksikleri ve yeni takımdaki maç sayısı ile transfer durumu eklenir. |
| R06 | Güncel H1 ve rol üzerine oyuncunun kendi geçmişinden H1 sapması ve Q2–Q1 süre farkı denenir. |
| R07 | H1, rol ve kadro üzerine toplam faul, faul düzeyleri ve Q2–Q1 faul farkı denenir. |
| R08 | H1, rol, kadro ve faul düzeyleri üzerine ham üretim, oyuncunun olağan üretiminden sapma ve ikisinin birlikte kullanımı denenir. Şut, ribaund, top kullanımı ve savunma gruplarının her biri ayrıca ölçülür. |

## Deney düzeni

1 Ocak 2023 itibarıyla dört sezonun uygun normal sezon maçları değerlendirilir. 2022–2023’ün önceki 545 maçı eğitim geçmişine girer. Her model NBA maç gününün başında aynı sezondaki önceki günlerden, en az 30 eksiksiz oyuncu-maçla eğitilir. Aynı adım içinde modele ve girdi sürümüne göre eğitim örneklemi sabittir. Sezon sonu değerlendirmesine göre düzenlenmiş depth chart’lar proje kararına uygun olarak sezonluk rol bilgisi sağlar. Güncel Q3/Q4 ayrı hedef kaydından puanlama sırasında eşleştirilir. İlk yarıda hiç oynamayan uygun yedekler aday kadroya dahildir.

Her oyuncu için sonuç, uzatmalar hariç 0–1.440 saniye aralığında Q3 + Q4 tahminidir. Bu araştırma oyuncu düzeyindeki tahminleri takım dakika tahsisinden önce ölçer. Koşu R08 yayın kimliğine, o yayının kullandığı veri zincirine ve eğitim kodunun sürümüne bağlıdır. Aynı gün tekrar çalıştırıldığında saklanmış tahmin ve tamamlanmış gün kaydı kullanılır.

**MAE**, tahmin ile gerçekleşen arasındaki mutlak farkların saniye cinsinden ortalamasıdır. **Kazanım**, aynı modelin aynı adımda başlangıç MAE’sinden seçilen sürümün MAE’si çıkarılarak hesaplanır. Pozitif değer iyileşmedir. Yaklaşık %95 belirsizlik aralığı bu eşlenmiş fark için aynı maçtaki oyuncuları bir arada tutar. İmzalı hatada pozitif değer oyuncuya fazla süre tahmin edildiğini gösterir.

Dört model ve aynı adımın bütün girdi sürümleri için ortak ölçülen oyuncu-maçlar ana tabloya girer. Her modelin seçili sürümle tek başına tahmin verebildiği sayı ayrıca gösterilir. Arşivlenmiş R04 ve R05 referansları, referansın da tahmin verdiği alt kümede karşılaştırılır. Adımların başlangıç bilgileri ve kapsamı değişebildiğinden adımlar arasındaki MAE farkı, tek başına o adımın katkısını ölçmez.

## Ekran ve arşiv

İlk iki grafik seçili girdi sürümünde dört modelin mutlak hatasını ve aynı modelin başlangıcına göre kazancını gösterir. Filtreyle birlikte değişen paragrafta ölçülen kazanım, belirsizlik ve uygun gruplarda sezon tutarlılığı okunur. Ayrıntılarda model × adım ve sezon tabloları, rol × devre farkı için hata yönü, isim veya kimlikle aranabilen oyuncu-maç tahminleri bulunur. Kaydedilmiş model ayarları ve ilerleme çalışma ekranındadır.

Her deney kendi Reports kimliğine sahiptir. Karşılaştırma raporu aynı çalışmanın beş araştırmasını bir araya getirir. Oyuncu-maç ayrıntıları sayfalı açılır. Koşunun ve sayfaların kullanımı için [çalıştırıcı kurulumuna](../../tools/h2_comparison/README.md) ve [geliştirme checklist’ine](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md) bakabilirsiniz.

## 16 Kasım 2026 tarihli dört sezon koşusu

Arşiv kimliği `2d34697e-114e-40e7-bc27-d60c0133bca5`. Toplam 4.356 maçta 110.942 aday oyuncu-maç. 579 NBA maç günü ve 11.580 tamamlanmış günlük araştırma/model görevi bulunur.

Aşağıda her araştırmanın gösterilen sürümü için dört modelin ortalama mutlak hatası (saniye) yer alır. Her satırın içinde örneklem sabittir.

| Araştırma ve girdi sürümü | Ortak oyuncu-maç | Ridge | Random Forest | CatBoost | EBM |
| --- | ---: | ---: | ---: | ---: | ---: |
| R04 · Güncel H1 | 110.785 | 180,50 | 181,79 | 183,39 | 181,06 |
| R05 · Trend, kadro ve transfer | 110.785 | 180,50 | 181,83 | 183,58 | 181,17 |
| R06 · H1 sapması ve Q1/Q2 | 100.338 | 183,71 | 184,83 | 186,33 | 186,50 |
| R07 · Faul düzeyleri ve Q1/Q2 | 110.785 | 182,08 | 183,98 | 184,79 | 183,80 |
| R08 · Ham üretim ve kişisel sapmalar | 105.772 | 181,28 | 183,71 | 184,34 | 183,13 |

R04’te güncel H1 süresini bilmek, dört modelde de mutlak hatayı yaklaşık 32–38 saniye azalttı. R05’te trend, kadro ve transfer girdilerini birlikte eklemek dört modelin hiçbirinde genel ortalamayı iyileştirmedi. R06 ve R07’de seçilen çeyrek sürümleri Ridge, Random Forest ve CatBoost’ta küçük kazanımlar verdi. EBM’de bu sürümlerin hatası arttı. Bu deneyler R09’a tarihsel karşılaştırma sağlar.

### R08’de oyuncunun normaline göre sapmanın ek değeri

Aynı oyuncu-maçlarda, üç R08 sürümünün başlangıca göre kazanımları aşağıdadır. Pozitif değer daha az hata anlamına gelir.

| Model | Ham üretim kazanımı (sn) | Yalnız sapma kazanımı (sn) | Ham + sapma kazanımı (sn) |
| --- | ---: | ---: | ---: |
| Ridge | 0,57 | -0,88 | 0,30 |
| Random Forest | 0,50 | -0,60 | -0,36 |
| CatBoost | 0,22 | -0,92 | -0,19 |
| EBM | -0,12 | -0,62 | -0,08 |

R08’de yalnız kişisel sapmaları kullanmak, dört modelin her birinde başlangıca göre daha fazla hataya yol açtı. Ham istatistikler Ridge, Random Forest ve CatBoost’ta küçük kazanımlar gösterdi. EBM’de ham girdilerin kazanım aralığı sıfırı kapsadı. R09’da devre farkının katkısı ölçülürken karşılaştırılan sürümlerde performans girdileri önceden seçilip sabit tutulacak.

21 Kasım 2023’te Anthony Davis ilk yarıda 18:56 oynadı. Lakers devrede 21 sayı öndeydi. R08 ham + sapma sürümünde Ridge 17:41, Random Forest 17:06, CatBoost 16:05 ve EBM 16:08 tahmin etti. Gerçekleşen H2 süresi 10:15 oldu. Bu maçta dört model de oyuncunun süresini fazla tahmin etti. Devre farkını girdi olarak kullanmanın katkısı R09’da ölçülecek.

Bu koşuda sabit başlangıç ayarları kullanıldı. Ridge cezası 1, Random Forest 12 ağaç ve en fazla 6 derinlik, CatBoost 24 tur ve 4 derinlik, EBM en fazla 32 tur ve iki etkileşim ile çalıştırıldı. Yeni ayar seçimleri ayrı koşuya kaydedilir. Araştırma sonuçları dört sezondaki günlük kronolojik geliştirme testlerini temsil eder.

[Sayısal sonuçlar ve bağımsız doğrulama](../verification/h2-model-comparison-2026-11-16.json)
