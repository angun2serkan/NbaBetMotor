# R07 · İlk yarı faulleri ve ikinci yarı süresi

Bu çalışma iki soruyu ayrı ölçer. Benzer süre ve roldeki oyuncular ilk yarıyı 1 veya 3 kişisel faulle bitirdiklerinde ikinci yarıda kaç dakika oynadılar? Devredeki faul bilgisini tahmine eklediğimizde sonraki maçlardaki hata ne kadar değişti?

## Aynı H1 süresi ve rolde 3 faul ile 1 faul arasında ne fark var?

1 Ocak 2023'ten başlayan dört sezonluk değerlendirmede, 4.356 maçta 110.942 aday oyuncu-maç vardı. Bunların 30.834'ünde 1 faul, 4.485'inde 3 faul, yalnız 197'sinde 4 veya daha fazla faul görüldü. Q1 ve Q2 faulleri arşivdeki H1 toplamıyla eşleşti. H1 süresi sıfır olan yedekler de aday kadroya dahildir.

Varsayılan koşuda pozitif H1 sürelerini ikişer dakikalık aralıklara ayırdık. H1'i sıfır olanları ayrı tuttuk. Aynı sezon, oyuncu grubu (ilk beş veya yedek), depth chart sırası ve kadro koşulundaki gözlemleri eşleştirdik. Her iki faul grubu için de en az iki farklı maç bulunan hücreleri kullandık. 1 faullü grubun ortalamasını karşılaştırırken her hücreyi o hücredeki 3 faullü oyuncu-maç sayısıyla ağırlıklandırdık.

| Karşılaştırma | 1 faullü oyuncu-maç | 3 faullü oyuncu-maç | H2 farkı (3 eksi 1) | Yaklaşık %95 aralık |
| --- | ---: | ---: | ---: | ---: |
| Benzer süre ve roldeki oyuncular | 30.029 | 4.417 | +55,8 sn | +45,8 ile +65,8 sn |
| Aynı koşullarda, aynı oyuncunun aynı takımdaki maçları | 2.514 | 1.063 | −6,7 sn | −25,4 ile +12,0 sn |

İlk karşılaştırmada 3 faullü gözlemlerin gerçekleşen H2 ortalaması yaklaşık 56 saniye daha uzundu. Oyuncu ve takım da eşleştiğinde fark küçüldü ve belirsizlik aralığı iki yönü de kapsadı. Bu daha dar grubun örnek sayısı da azaldı. Bulgular, tek bir oyuncunun tahminini her ek faulde sabit bir miktar azaltmayı desteklemiyor.

## Faul bilgisinin tahmine katkısı

Faulsüz temel tahmin güncel H1 süresini, gerçek ilk beş durumunu, sezonluk depth chart sırasını ve oyuncunun önündeki isimlerin kadroda bulunup bulunmadığını kullanır. Bir sürüm H1 kişisel faul sayısını doğrusal olarak ekler. Bir diğeri 0, 1, 2, 3 ve 4+ faul düzeylerinin her biri için ayrı katkı öğrenir. Son sürüm ayrıca Q2 ile Q1 arasındaki faul sayısı farkını kullanır.

Her sürüm aynı sezondaki aynı geçmiş oyuncu-maçlarla eğitilir. En az 30 eksiksiz eğitim kaydından sonra Ridge katsayıları her maç gününün başında hesaplanır (ceza katsayısı 1, sabit terim ceza dışında). Günün H2 tahminleri sezon arşivine kaydedilir ve arşivdeki değerler gerçekleşen Q3+Q4 ile eşleştirilir. Devredeki skor farkı sonuçları gruplamak için kullanılır.

| Karşılaştırma | Ortak oyuncu-maç | Ortalama mutlak hata önce → sonra | Kazanım ve yaklaşık %95 aralık |
| --- | ---: | ---: | ---: |
| Faulsüz temel → toplam faulü doğrusal ekle | 110.785 | 182,324 → 182,327 sn | −0,002 sn (−0,030 ile +0,025) |
| Faulsüz temel → faul düzeylerini ayrı ekle | 110.785 | 182,324 → 182,241 sn | +0,084 sn (+0,027 ile +0,140) |
| Faulsüz temel → faul düzeyleri ve Q1/Q2 faul farkı | 110.785 | 182,324 → 182,085 sn | +0,239 sn (+0,154 ile +0,324) |
| Arşivlenmiş R05 → faul düzeyleri ve Q1/Q2 faul farkı | 79.201 | 174,960 → 175,398 sn | −0,438 sn (−1,045 ile +0,169) |

Kazanım, ilk yöntemin MAE değerinden ikinci yöntemin MAE değerinin çıkarılmasıyla hesaplanır. Pozitif sonuç yeni yöntemin daha küçük hata verdiğini gösterir. Aralıklar her maçın oyuncularını birlikte değerlendirir. Faul düzeylerini kullanmanın kazancı dört sezonda da pozitifti. Çeyrek ayrımı dahil edildiğinde toplam iyileşme oyuncu-maç başına yaklaşık çeyrek saniye oldu. Bu deney R05 referansını değiştirecek bir kazanç göstermedi.

## Devrede skor farkı açıldığında

Aşağıda faul düzeylerinin katkısı, aynı oyuncu-maçlarda faulsüz temel ile karşılaştırılır. İşaretli hata tahminden gerçekleşen H2 çıkarılarak bulunur. İlk beş için eksi değer sürenin düşük, artı değer yüksek tahmin edildiğini belirtir.

| Devrede mutlak fark | Tüm gruplarda ölçülen oyuncu-maç | Faul düzeyleriyle MAE kazanımı | İlk beşin ortalama hatası, faulsüz → faul düzeyleri |
| --- | ---: | ---: | ---: |
| Berabere | 3.305 | +0,14 sn | −58,3 → −58,5 sn |
| 1–5 sayı | 36.428 | +0,06 sn | −34,6 → −34,8 sn |
| 6–10 sayı | 29.738 | +0,06 sn | −18,1 → −18,4 sn |
| 11–15 sayı | 20.306 | +0,17 sn | +15,9 → +15,4 sn |
| 16–20 sayı | 12.035 | +0,15 sn | +61,6 → +61,4 sn |
| 21+ sayı | 8.973 | −0,04 sn | +168,0 → +167,6 sn |

Faul bilgisini ekledikten sonra da devrede yakın maçlarda ilk beşin süresi eksik, açık farkta fazla tahmin edildi. Farkın etkisini oyuncunun rolüne göre öğrenen tahmin R09 deneyinde sınanacak.

## Raporu inceleme ve doğrulama

**H2 süre modeli → R07** bölümünde benzer H1 süreleri için karşılaştırma aralığı 1–6 dakika arasında ayarlanabilir. Bu ayar gözlenen 1 ve 3 faul farkını hesaplayan grupları belirler. Tahmin modeli H1 süresini saniye cinsinden kullanır. **Reports → R07** başlığı, çalışmanın arşivdeki sürümünü açar. Dört sezon birlikte veya tek tek incelenebilir. Oyuncu grubu, faul düzeyi, H1 aralığı ve oyuncunun takımının devrede önde veya geride olması ilgili tablolarda seçilebilir.

| Arşiv | Reports kimliği |
| --- | --- |
| R07 · İlk yarı faul yükü | `69059037-db9b-43e5-95cb-d5b2afaffe98` |
| R06 · Devre kayıtlarıyla eşleştirilen koşu | `4f572497-42e0-4f0c-a4df-4e79880fd424` |
| R05 · Referans tahmin | `ac13c237-6711-4989-8680-07f7115529c4` |
| R03 · Girdi ve H2 hedefi | `f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64` |

Rapor 545 hazırlık maçını sezon içi geçmiş olarak kullandı. Günlük eğitim eşiğinden önceki 157 aday için yeni modelin tahmini bulunmadığından faullü ve faulsüz modeller 110.785 oyuncu-maçta karşılaştırıldı. R05 karşılaştırmaları iki yöntemin tahmininin bulunduğu 79.201 oyuncu-maçı kapsadı. Bağımsız hesap, dört sezonun arşiv hash'lerini, 110.942 oyuncu-maçın tahmin değerlerini ve eğitim sayısını, 180 yöntem karşılaştırmasını, 340 dolu devre farkı hücresini ve 50 eşleştirme özetini doğruladı.

[Sayısal sonuçlar ve doğrulama kaydı](../verification/h2-r07-fauller-ve-devre-farki-2026-11-15.json) · [Geliştirme checklist’i](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md)
