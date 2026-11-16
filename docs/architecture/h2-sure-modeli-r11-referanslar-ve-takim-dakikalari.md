# R11 · Üç referans ve 120 takım dakikasının tahmin hatasına etkisi

R11 iki eşlenmiş karşılaştırma yapar. İlki, aynı yöntemin ham dakika tahmini ile takım bütçesine dağıtılmış tahmini arasındadır. İkincisi, dört öğrenen model ile %75 H1 ağırlıklı B2 arasındadır. Her iki karşılaştırmada payda aynı oyuncu-maçlardan oluşur.

## Referanslar ve tarih sınırı

Referans kuralları eski uygulamanın `a5c874d` sürümünden alınmıştır. İlk uygulamada %75 ağırlığı 2024–2025 sezonunun erken bölümünde seçilmişti. Bu nedenle dört sezonluk R11 sonuçları kısmen bu seçimin yapıldığı tarihleri kapsar. O dönemin 630 ortak maçında yayımlanan 174,04 saniyelik B2 sonucu ayrı bir veri kapsamına aittir.

| Yöntem | Devrede kullanılan ham tahmin |
| --- | --- |
| B0 | Güncel H1 saniyesi. H1’i 0:00 olan ilk beş dışındaki bir aday, çeyreklerden birinde gerçekten oyuna girmişse veya yakın geçmişinde pozitif H2 süresi varsa 120 saniyelik yedek başlangıcı alır. |
| B1 | Aynı ve önceki sezondaki son 10 uygun kadro kaydından geçerli H2 ortalaması. Kadroda oynanmayan geçerli maç sıfır olarak dahildir. Beşten az geçerli maçta tarihsel ilk beş sıklığıyla benzer rol belirlenip gerekirse önce aynı takımın, sonra ligin rol ortalaması kullanılır. Uygun rol veya yeterli benzer oyuncu bulunmazsa B0’a dönülür. |
| B2 | Geçmiş desteği varsa **0,75 × güncel H1 + 0,25 × ham B1**. H1 sıfırsa karışımda gerçek sıfır kullanılır. B1, geçmiş yetersizliğinden B0’a döndüyse B2 de aynı B0 değerini alır. H1 bilinmiyor ama B1 mevcutsa B1 kullanılır. |
| Ridge, Random Forest, CatBoost, EBM | Dört modelin R09’da devre farkı, rol etkileşimi ve geçmiş Q4 dahil tüm girdilerle ürettiği arşivlenmiş oyuncu tahminleri. |

B1’de ilk beş rolü, rolü bilinen son gözlemlerin en az yarısında ilk beşte başlayan oyuncuya verilir. Benzer oyuncunun en az beş geçerli H2 kaydı olmalıdır. Aynı takımda en az iki benzer oyuncu varsa onların ortalamaları kullanılır, aksi durumda ligde en az iki benzer oyuncu aranır. Oyuncunun geçerli maç sayısı `n < 5` ise kendi ortalamasının ağırlığı `n/5`, rol ortalamasının ağırlığı `(5−n)/5` olur. Eski referans kuralı takım değişiminden önceki oyuncu kayıtlarını da kullanır.

Girdi kaynağı güncel ve sürümü sabit R03 devre arşividir. NBA maç günündeki bütün oyuncu tahminleri kaydedildikten sonra o günün Q3 ve Q4 hedefleri açılır. Gündeki tamamlanmış maçlar sonraki maç gününde geçmiş olabilir. 2022–2023’te 1 Ocak 2023 öncesindeki 545 maç ilk geçmişi sağlar. İlk sezonun önceki sezon kartı bulunmaz. O sezonun 1 Ocak sonrasındaki uygun maçları ve sonraki üç tam normal sezon değerlendirilir.

R03, Q3 ve Q4 için saniye saklar. Bu yüzden H1’de hiç oyuna girmeyen, Q3 + Q4 toplamı sıfır olan bir yedeğin geçmiş rolü tam maç katılım kaydından farklı sınıflandırılabilir. Hazırlık dönemi dahil kaynakta bu durum 69 kayıtta görüldü. Geçmiş rolü tam maç katılım kaydına göre yeniden hesaplayan kontrolde, 110.942 aday oyuncu-maçın ikisinde ham B1 ve B2 değişti. Takım bütçesine dağıtıldığında iki takım-maçta B1 için 25, B2 için 23 oyuncu tahmini etkilendi. B0 ve dört öğrenen model aynı kaldı. Yayımlanan rapor sürümü sabit R03 kaydını kullanır. [Katılım kontrolü ve etkilenen iki tahmin](../verification/h2-r11-katilim-kontrolu-2026-11-16.json).

## 120 dakikanın dağıtımı

Her yöntem ve her takım için ham tahmin `rᵢ` saniye cinsindendir. Kesirli dağıtım, toplam karesel düzeltmeyi en aza indiren değerleri seçer.

```text
en küçük yap   Σ (mᵢ − rᵢ)²
koşullar       Σ mᵢ = 7200,   0 ≤ mᵢ ≤ 1440
çözüm          mᵢ = min(1440, max(0, rᵢ − λ))
```

Ortak düzeltme λ takım toplamıyla belirlenir. Taban veya tavana gelen oyuncu o sınırda kalır. Tam saniyeler alınır, kalan saniyeler kesirli payı en büyük oyunculara verilir. Eşitlikte küçük oyuncu kimliği önceliklidir. Kadro dışı oyuncular hesapta yer almaz. H1’i sıfır olan uygun bir yedek, diğer adaylarla aynı bütçede yer alabilir. En az beş uygun oyuncu ve takımın tüm adayları için geçerli tahmin gerekir.

Gerçekleşen oyuncu H2 süreleri kaynak Q3 + Q4 değerleridir, uzatmalar dışarıda kalır. Ham veya dağıtılmış tahmin hatası her oyuncunun kendi gerçekleşen süresine göre hesaplanır. Gerçekleşen takım toplamındaki kaynak sapmaları etiketleri 120 dakikaya zorlayarak düzeltilmez.

## Sonuçlar

16 Kasım 2026 yayınında üç referans, dört sezonda 4.356 maç ve 110.942 aday oyuncu-maç için hesaplandı. Son üç sezonun açılış gecelerindeki altı maçta R09 modelleri henüz aynı sezon içinde yeterli eğitim geçmişi bulamamıştı. Yedi yöntemin eşlenmiş karşılaştırması **4.350 maç, 8.700 takım-maç ve 110.785 oyuncu-maç** içerir.

| Yöntem | Ham MAE (sn) | Dağıtılmış MAE (sn) | Dağıtımın kazancı (sn) | Dağıtım sonrası B2’ye göre kazanç (sn) |
| --- | ---: | ---: | ---: | ---: |
| B0 | 185,89 | 181,96 | +3,93 | −7,67 |
| B1 | 216,45 | 209,37 | +7,08 | −35,08 |
| B2 | 175,16 | 174,29 | +0,87 | 0,00 |
| Ridge | 174,46 | **173,49** | +0,97 | +0,81 |
| Random Forest | 176,24 | 175,07 | +1,17 | −0,78 |
| CatBoost | 178,04 | 176,70 | +1,33 | −2,41 |
| EBM | 176,19 | 174,67 | +1,52 | −0,38 |

MAE, oyuncu-maç başına ortalama mutlak hatadır. Dağıtımın kazancı aynı oyuncu-maçlarda ham mutlak hatadan dağıtılmış mutlak hata çıkarılarak bulunur. Son sütunda pozitif değer modelin B2’den daha düşük hata verdiğini gösterir. Farklar yuvarlamadan önce hesaplanmıştır.

Takım kısıtı tüm yöntemlerde ortalama hatayı azalttı. B1’in ham takım toplamları 120 dakikadan ortalama 696,24 saniye saptı ve dağıtım bu yöntemde oyuncu başına en büyük kazanımı verdi. Ortak takımların her birinde yedi dağıtılmış tahminin takım toplamı tam 7.200 saniyedir.

Ridge’in B2’ye göre ölçülen avantajı **0,81 saniye** ve maç bazında kümelenmiş yaklaşık %95 aralığı **−0,26 ile +1,88 saniye**. İlk beşteki 43.500 oyuncu-maçta fark Ridge lehine **4,71 saniye** (%95 aralık +3,33 ile +6,08). H1’i sıfır olan 27.209 yedek oyuncu-maçta B2’nin hatası **3,77 saniye** daha düşüktü (Ridge kazanım aralığı −5,65 ile −1,89). H1’de oynayan yedeklerde fark B2 lehine 0,31 saniye ve aralık sıfırı kapsıyor. Bu sonuçlar R12 için ortak tahsisli referansı ve rol bazında sınanabilecek hipotezleri sağlar.

B1, tüm adayların 95.479’unda aynı sezonun en az beş geçerli kadro gözlemini kullandı. 12.031’inde geçmiş iki sezonu kapsadı, 1.360’ında yalnız önceki sezondan geldi. 1.262 oyuncu-maçta aynı takımın benzer rol ortalamasıyla birleştirme, 810’unda B0’a dönüş uygulandı. B0’daki yedek başlangıcı 25.823 oyuncu-maçta kullanıldı.

## Ekran ve tekrar üretim

**H2 Süre Modeli → R11** bölümünden veya **Reports → R11 · B0/B1/B2 ve dört modelde takım dakika dağıtımı** başlığından raporu açın. Model ve referansların ham ve dağıtılmış hatalarını aynı tabloda, sezon ve devredeki oyuncu rolüne göre inceleyebilirsiniz. Bir takımı açtığınızda adaylar, ham süreler, dağıtılmış süreler ve gerçekleşen H2 yan yana görünür. Takım bütçesi kontrolü bir rol filtresi seçildiğinde de o rolden en az bir oyuncu içeren takımın tüm kadrosunu kapsar. Yalnız referanslarla puanlanan geniş kapsam ayrı verilir.

Yayın kimliği `cd594fa0-9f37-57eb-a1e0-3300eedd6f22`. R09 kaynak kimliği `aac579aa-8080-4cab-9382-1262b2437806`. R03 kimliği `f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64`. API’ye yalnız tamamlanmış yayın görünür. Aynı kaynak ve hesap sürümü aynı yayın kimliğini verir. Kesinti sonrasında daha önce kaydedilmiş günlerin girdileri ve tahminleri tekrar üretilip eşleşmeleri denetlenir.

Bağımsız kontrol 110.942 oyuncu-maç için geçmişi devreden önce keserek B0, B1 ve B2’yi yeniden hesapladı. Dört modelde 443.768 tahmin veya tahmin bulunmama kaydını R09 arşiviyle eşleştirdi. 60.936 yöntem/takım-maç dağıtımında bütçe, sınırlar, en küçük kare koşulu ve eşitlikte oyuncu kimliği sırası denetlendi. Gözlem içeren 140 yöntem/sezon/rol karşılaştırmasının ham ve dağıtılmış hatalarıyla belirsizlik aralıkları bağımsız SQL hesabıyla doğrulandı. [Sayısal sonuçlar](../verification/h2-r11-takim-dagilimi-2026-11-16.json) · [Bağımsız kontrol](../verification/h2-r11-bagimsiz-kontrol-2026-11-16.json).

`server/tools/h2_allocation` dizininde H2 karşılaştırma Python ortamı ve aynı libpq bağlantısıyla şu komutlar kullanılabilir.

```sh
../h2_comparison/.venv/bin/python publish.py \
  --comparison aac579aa-8080-4cab-9382-1262b2437806
../h2_comparison/.venv/bin/python verify_publication.py \
  --report-id cd594fa0-9f37-57eb-a1e0-3300eedd6f22 \
  --snapshot-id f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64 \
  --output ../../docs/verification/h2-r11-bagimsiz-kontrol-2026-11-16.json
```
