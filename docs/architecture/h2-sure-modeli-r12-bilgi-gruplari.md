# R12 · Oyuncunun ikinci yarı süresine hangi bilgi katkı sağlıyor?

Bir bilgi grubunun katkısı, aynı oyuncu-maçlarda o grubu kullanan ve kullanmayan iki modelin hata farkıdır. Her ikisi de yeniden eğitilir. Sonucun birimi oyuncu-maç başına kazanılan saniyedir.

## Deney tasarımı

Ridge, Random Forest, CatBoost ve EBM aynı 29 girdi sürümü ve aynı maç günleriyle çalışır. Her öğrenicinin ayarları kendi sürümleri arasında sabit kalır. Oyuncunun geçmiş süreleri ve rolü 21 sütundur. Bunlara güncel H1 süresi ve sıfır süre işareti eklendiğinde 23, bütün gruplar bir araya geldiğinde 120 sütun kullanılır.

| Bilgi grubu | Ekleme deneyinde başlangıç | Tam modelden çıkarılan bilgi |
| --- | --- | --- |
| Güncel H1 | Sezon içi ve son 5/10/20 maçın H1/H2 ortalamaları, geçerli gözlem sayıları ve oyuncunun rolü | H1 süresi, sıfır göstergesi, kişisel H1 sapması, çeyrek süre farkı, süreye dayalı kişisel üretim sapmaları ve H1’den türeyen rol etkileşimleri |
| Trend, kadro ve transfer | Geçmiş, rol ve güncel H1 | Son 5/10/20 maçın H1/H2 süre eğimleri, depth chart’ta öncelikli oyuncuların kadro durumu ve yeni takım geçmişi |
| H1 sapması ve çeyrekler | Geçmiş, rol ve güncel H1 | Kişisel H1 beklentisinden fark ve Q2−Q1 süre farkı |
| Faul | Geçmiş, rol ve güncel H1 | İlk yarı faul düzeyi ve Q2−Q1 faul farkı |
| Ham H1 üretimi | Geçmiş, rol ve güncel H1 | Şutlar, asist ve top kaybı, hücum ve savunma ribaundu, top çalma ve blok. Bu istatistikleri doğrudan içeren kişisel sapmalar da çıkarılır. |
| Kişisel üretim sapması | Geçmiş, rol, güncel H1 ve ham üretim | Gerçekleşen H1 istatistiklerinin oyuncunun kendi geçmişinden ve güncel H1 süresinden hesaplanan beklentiden farkları |
| Devre farkı ve rol | Geçmiş, rol ve güncel H1 | Takım açısından imzalı ve mutlak skor farkı, eksik skor göstergesi ve farkın rolle etkileşimleri |
| Geçmiş Q4 kullanımı | Geçmiş, rol, güncel H1 ve devre farkı | Aynı takım ve sezondaki son dört kadro maçında geçerli Q4 gözlemi sayısı, oynama oranı ve ortalama saniye |

Her grup ayrıca tam modeldeyken ve çıkarıldığında karşılaştırılır. Trend/kadro/transfer için üç, H1 sapması/çeyrek süreleri için iki, faul için iki, ham üretim için dört ek bileşen deneyi vardır. Böylece dört modelde 64 ana ve 44 bileşen karşılaştırması elde edilir. Bazı gruplar örtüştüğü için bu kazanımlar toplanarak bir toplam etki veya yüzde ağırlık hesaplanamaz. H1’in çıkarıldığı deneyde şut ve ribaund gibi kalan istatistiklerin oynanan süreyle doğal ilişkisi korunur.

### Kronoloji ve oyuncu kapsamı

2022–2023 sezonunda 1 Ocak 2023’ten itibaren ve sonraki üç normal sezonda 579 maç günü değerlendirilir. Günlük eğitim yalnız aynı sezondaki önceki NBA maç günlerinin gerçekleşen H2 sürelerini kullanır. 2022 sonundaki maçlar ilk dönemin eğitim geçmişine girer. Bir günün bütün sürümleri, bütün girdileri ve hedefi bilinen aynı geçmiş oyuncu-maçlarla eğitilir. Yeni sezon başında asgari 30 geçmiş oyuncu-maça ulaşılana kadar model tahmini kullanılamaz. Kartlar devrede geçerli kayıtları, depth chart ise proje kararına göre sezonluk hiyerarşiyi gösterir. Arşivde farklı günlerin eğitimleri paralel yürütülebilir. Her günün eğitim satırları kendi tarih sınırında kesilir. Günlük paket yalnız aday kimliklerini ve devre tahminlerini saklar. Puanlama bu paketi gerçekleşen Q3 + Q4 ile eşleştirir.

| Sezon | Tüm aday oyuncu-maçlar | Bütün modellerin tahmini olan takımlardaki oyuncu-maçlar |
| --- | ---: | ---: |
| 2022–2023, 1 Ocak’tan itibaren | 17.344 | 9.980 |
| 2023–2024 | 31.557 | 14.764 |
| 2024–2025 | 31.207 | 14.621 |
| 2025–2026 | 30.834 | 14.625 |
| **Toplam** | **110.942** | **53.990** |

**Ortak karşılaştırma** bütün yöntemlerin her oyuncuya tahmin üretebildiği 4.233 takım-maçı kapsar. Kadrodaki bir oyuncunun kişisel üretim geçmişi eksikse bütün sürümlerin o takımdaki oyunculara ayırdığı süre değişebilir. Bu nedenle kontrollü karşılaştırmaya takım bir bütün olarak alınır. Tam model 98.019 oyuncu-maça bireysel tahmin üretebilir. Bunların 44.029’unda aynı kadrodaki en az bir başka adayın girdisi eksiktir. Bu oyuncuların öğrenilmiş tahmini tüm adayların sonucuna girer. Tam model 12.923 kayıtta B2 kullanır. 32 maç gününde ve 228 maçtaki 6.166 kayıtta henüz 30 uygun geçmiş eğitim gözlemi yoktur. Normal sezonda puanlanan ilk model tahmini tarihleri sırasıyla 1 Ocak 2023, 3 Kasım 2023, 2 Kasım 2024 ve 1 Kasım 2025’tir. Kişisel H1 süre sapması, 10.412 oyuncu-maçta hesaplanamamıştır. Bu iki eksiklik örtüşebilir.

**Tüm adayların değerlendirmesi** 8.712 takım-maçın bütün adaylarını kapsar. Bir sürüm oyuncuya tahmin üretemiyorsa o oyuncunun ham R11 B2 tahmini kullanılır. Sonra ilgili takımdaki bütün oyuncuların süreleri birlikte, 0–24 dakika sınırlarıyla 120 dakikaya dağıtılır. Her iki sürümün B2 kullanım sayıları raporda yer alır. B2 güncel H1’i içerdiği için H1’in çıkarıldığı sürümde de B2’ye dönülen oyuncuların tahmininde bu bilgi kullanılır. Ortak karşılaştırma H1’in katkısını bütün kadroda B2’ye başvurmadan ölçer. Transfer sonrasında yeni takımındaki ilk beş kadro maçını oynayanlara ait 3.561 oyuncu-maç kaydı vardır. Bunların hiçbiri bütün girdileri eksiksiz olan takım örnekleminde yer almaz. Bu döneme ilişkin sayısal sonuç, tüm adayları ve B2 kullanımını kapsayan değerlendirmeden okunur. R11 sonucuyla doğrudan karşılaştırmada aynı oyuncu-maçlar için yeniden ölçülen B2 hatası kullanılır.

### Ölçüm ve R13’e aktarım

Ana ölçü takım dakikaları dağıtıldıktan sonraki ortalama mutlak hata farkıdır. Eklemede başlangıç hatasından grup eklenmiş hatayı, çıkarmada grup çıkarılmış hatadan tam model hatasını çıkarırız. Pozitif değer, grubu kullanmanın hatayı azalttığını gösterir. Ham hata, dağıtılmış RMSE, imzalı hata ve B2’ye göre fark da raporlanır.

Belirsizlik aralıkları eşlenmiş oyuncu-maç farklarını aynı maç içinde kümeler. Her modelde bir grubu tutmak için tam modelden çıkarma karşılaştırmasında %95 aralığın bütünü pozitif, en az üç sezonun farkı pozitif ve tüm adaylardaki fark pozitif olmalıdır. Üç koşul ters yönde sağlanırsa o modelde grup elenir. Kalanlar kararsızdır. En az iki model aynı yönde ve hiçbiri karşı yönde karar verirse o karar gruba aktarılır. Bunlar çoklu karşılaştırma düzeltmesi içermeyen araştırma aralıklarıdır. Aynı dört sezon önceki araştırmalarda da kullanıldı.

Sezon ve rol filtrelerine ek olarak beklenen H2 süresi, devre skor farkı, yeni takımdaki ilk maçlar, kadro eksiği ve benzer H1 süresindeki faul yükü ilgili gruplarda incelenir. Beklenen süre dilimini bütün sürümlerde devrede bilinen aynı tahsisli B2 belirler. İki dakikalık dilim genişliği görselleştirme içindir.

## Dört sezonun sonuçları

Yayın kimliği `c5cd5a0e-ce23-5731-b1d7-c762fbb9c014`. Ortak örneklem 3.043 maçta 53.990 oyuncu-maçı, B2 destekli değerlendirme 4.356 maçta 110.942 oyuncu-maçı içerir. Aşağıdaki her hücre, **sade modele ekleyince kazanım / tam modelden çıkarınca kayıp** olarak okunur. İki sayı da aynı oyuncu-maçlardaki dağıtılmış tahminler için saniyedir.

| Grup | Ridge | Random Forest | CatBoost | EBM | R13 kararı |
| --- | ---: | ---: | ---: | ---: | --- |
| Güncel H1 süresi | +25,68 / +14,58 | +24,07 / +8,10 | +24,07 / +7,52 | +24,98 / +8,19 | Tut |
| Trend, kadro, transfer | +0,26 / +0,02 | +0,16 / −0,19 | −0,09 / +0,15 | −0,08 / −0,20 | Kararsız |
| Kişisel H1 sapması ve Q1/Q2 | +0,31 / +0,08 | +0,19 / −0,34 | −0,33 / +0,18 | −0,73 / +0,34 | Tut |
| Faul yükü | +0,16 / +0,08 | +0,12 / +0,03 | −0,01 / −0,22 | −0,12 / −0,28 | Kararsız |
| Ham H1 üretimi | +0,60 / +0,23 | +0,41 / −0,38 | +0,27 / −0,19 | −0,55 / +0,11 | Kararsız |
| Kişisel üretim sapmaları | −0,35 / −0,39 | −0,31 / −0,29 | −0,40 / +0,11 | −0,44 / −0,42 | Ele |
| Devre farkı ve rol | +6,11 / +6,11 | +7,05 / +6,53 | +6,05 / +5,46 | +5,82 / +6,02 | Tut |
| Geçmiş Q4 kullanımı | +0,23 / +0,08 | +0,12 / −0,06 | +0,48 / +0,39 | +0,29 / −0,09 | Kararsız |

Güncel H1 ve devre farkı/rol dört modelde de tutma koşullarını karşıladı. Kişisel H1 süre sapması ve çeyrek dağılımı bu koşulları Ridge ve EBM’de karşıladı. Bu üçüncü grubun kazanımı bir saniyenin altında kaldı. Kişisel **üretim** sapmaları, ham üretime eklendiğinde dört modelde de hatayı artırdı. Geçmiş Q4, CatBoost’ta olumlu sonuç verdi. Diğer modellerde aynı yönde karar çıkmadığı için grup R13’e kararsız olarak geçer.

Erken transferde 3.561 oyuncu-maçın tamamında hem tam model hem yalnız transfer bileşeni çıkarılmış model B2 kullandı. İki sürüm arasında oyuncunun kendi ham tahmini değişmedi. Takım arkadaşlarına ayrılan süreler değiştiğinde dağıtılmış ortalama hata farkı dört modelde −0,11 ile +0,19 saniye arasında kaldı ve dört belirsizlik aralığı da sıfırı kapsadı. Bu koşulda yeni takımdaki bir oyuncuya doğrudan öğrenilen transfer katkısı ölçülemedi.

| Tam girdi sürümü veya referans | Ortak takımlarda MAE (sn) | Tüm adaylarda MAE (sn) |
| --- | ---: | ---: |
| B2 | 171,63 | 174,24 |
| Random Forest | 169,65 | 172,98 |
| Ridge | 169,95 | 173,01 |
| EBM | 170,71 | 173,82 |
| CatBoost | 173,30 | 175,80 |

Bu tabloda sekiz grubun tamamı birlikte kullanılır. R13’te seçilen girdilerle model ayarları ayrıca karşılaştırılacaktır. [R12 sonuçları, kararlar ve alt grup ölçümleri](../verification/h2-r12-bilgi-gruplari-2026-11-16.json).

## Doğrulama

R04–R09’un arşivlenmiş girdi hesaplarıyla hazırlık maçları dahil 124.711 oyuncu-maçta 120 sütun karşılaştırıldı. 14.965.320 girdi değeri, eksik değerlerin konumları ve oyuncu-maç kimlikleri eşleşti. [Girdi karşılaştırması](../verification/h2-r12-girdi-eslesmesi-2026-11-16.json).

Her model ve girdi sürümü için bir tarih seçilerek toplam 116 günlük eğitim geçmiş günlerden yeniden kuruldu. 20.856 oyuncu kaydında 20.000 sayısal tahmin ve 856 eksik tahmin konumu doğrulandı. En büyük sayısal fark 1,4 × 10⁻¹² saniyenin altındaydı. [Günlük yeniden eğitim kontrolü](../verification/h2-r12-yeniden-egitim-kontrolu-2026-11-16.json).

Günlük tahmin paketleri ve R11’den yapılan bağımsız hesap, referans dahil 1.019.304 takım dağıtımını yeniden üretti. 25 sezon/rol seçiminde 5.400 eşlenmiş grup/bileşen ve kapsam sonucu ile ortak ve tüm adaylarda 1.536 beklenen süre dilimi sonucu yayımlanan değerlerle eşleşti. [Bağımsız hata ve takım dağıtımı kontrolü](../verification/h2-r12-bagimsiz-kontrol-2026-11-16.json).

## Ekranlar ve tekrar üretim

**H2 Süre Modeli → R12** bölümünü açarak eğitim ilerlemesini ve yayımlanmış raporları görebilirsiniz. **Reports** listesinden aynı raporun ayrıntıları açılır. Her oyuncu-maç tahmini kaynak kimliğiyle saklanır ve kesintide tamamlanan günler aynı öğrenici, sürüm ve sezon için tekrar kullanılabilir.

Yerel migrasyon `20261116170000_AddH2AblationReports`. `server` dizininde proje PostgreSQL bağlantısı ve H2 karşılaştırma ortamıyla aşağıdaki komutlar çalıştırılabilir.

```sh
tools/h2_comparison/.venv/bin/python tools/h2_ablation/train.py \
  --workspace /tmp/h2-r12-publication --allocation cd594fa0-9f37-57eb-a1e0-3300eedd6f22
tools/h2_comparison/.venv/bin/python tools/h2_ablation/publish.py \
  --work /tmp/h2-r12-publication --run c5cd5a0e-ce23-5731-b1d7-c762fbb9c014
tools/h2_comparison/.venv/bin/python tools/h2_ablation/verify_results.py \
  --report c5cd5a0e-ce23-5731-b1d7-c762fbb9c014
```
