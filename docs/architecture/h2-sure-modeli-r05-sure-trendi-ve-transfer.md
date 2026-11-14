# R05 · Süre trendi, kadro eksikleri ve transfer sonrası rol

14 Kasım 2026’da düzeltilmiş R03 çeyrek kadrolarıyla dört sezonda 4.356 maç ve 110.942 oyuncu-maç değerlendirildi. 1 Ocak 2023 öncesindeki 545 maç geçmiş sağladı. Aynı sezondaki önceki günler oyuncunun geçmişini, güncel devre verisi ise o maçın H1 süresini ve kadro koşulunu sağladı. Kaynak ve tahminler sezon başına sürümlendi. Hata hesabı kaydedilmiş tahminleri gerçekleşen Q3+Q4 saniyeleriyle eşleştirdi.

## Hangi bilgi işe yaradı?

Varsayılan koşuda H1 yakınlığı ±1 dakika, örnek eşiği 5 maç ve benzer roldeki oyuncuların başlangıç ağırlığı 5 maçtı. Ortalama mutlak hata (MAE) her oyuncu için beklenen ve gerçekleşen H2 arasındaki farkın mutlak değerlerinin ortalamasıdır.

| Aynı kayıtlar üzerinde karşılaştırma | Ortak oyuncu-maç | Referans hatası | Yeni hata | Yorum |
| --- | ---: | ---: | ---: | --- |
| Son 5 H2 ortalaması → son 10 maçın eğimini ekleme | 108.812 | 213,82 sn | 229,95 sn | Hata 16,13 sn arttı. Dört sezonun her birinde de artış görüldü. |
| Trend → kadro koşuluna göre düzeltme | 108.812 | 229,95 sn | 230,14 sn | 5.385 tahmin değişti. Tüm ortak kayıtlar üzerinde hata 0,18 sn arttı. |
| R04 benzer H1 beklentisi → trend ve kadro düzeltmesi | 63.298 | 170,48 sn | 209,71 sn | Aynı oyuncu-maçlarda R04 daha düşük hata verdi. |
| Son 5 H2 ortalaması → oyuncu ve rol ortalamasını birleştirme | 78.653 | 202,00 sn | 175,07 sn | Kayıtlı tahminlerin bağımsız karşılaştırmasında hata 26,94 sn azaldı. |

Kadro düzeltmesi tahmini değiştirdiği ve en az bir öncelikli oyuncunun eksik olduğu 2.373 kayıtta beklentiyi ortalama 12,73 sn artırdı. Bu alt grupta mutlak hata trend tahminine göre 6,81 sn arttı.

Son 5 ortalaması 108.812, birleştirilmiş yöntem 79.201 kaydı kapsadı. Hata azalması tablodaki ortak kayıtlarda geçerlidir. Sonuçlar, trendin dakika artışını incelemede kullanılabileceğini, ancak bu deneyde trendi doğrusal olarak ileri taşımanın tahmini kötüleştirdiğini gösteriyor.

## Oyuncunun rotasyonu nasıl incelenir?

**H2 süre modeli → R05** bölümünden yeni koşu başlatılabilir. **Reports** listesindeki R05 başlığı sonuçları modalda açar. Sezon ve transfer dönemi seçimiyle yöntemlerin kapsamı ve ortak oyuncu-maçlardaki hata değişimi görülebilir. Oyuncu detayına maç listesinden veya örnek transfer tablosundan ulaşılır.

- Son 5, 10 ve 20 uygun maçta H1 ve H2 sürelerinin ortalaması ve eğimi, ilk beşte başlama sıklığı, H2 oynama oranı ve oynadığında ortalama H2 incelenir. Oyuncunun kadrodayken 0:00 aldığı maçlar geçmişe girer. Eğimin birimi bir uygun maç başına saniyedir. Son 5 maçın ortalaması önceki 5 ile karşılaştırılır.
- Eğilimli tahmin son 5 H2 ortalamasına son 10 gözlemin doğrusal eğiminin üç katını ekler. Beş gözlemin merkeziyle tahmin edilecek maçın sıra numarası arasında üç maç vardır. On geçerli gözlem oluşana kadar son 5 ortalaması kullanılır.
- Oyuncunun ana pozisyonunda kendisinden önde sıralananlar devre kadrosunda aranır. Her biri için geçmiş H2 kullanımı ve güncel H1 görülebilir. Öncelik sırası belirsizse grup bilinmiyor olarak gösterilir. Önündeki oyuncu kadrodayken H1’i 0:00 ise kadroda grubuna dahildir. Birden fazla oyuncu öndeyse en az birinin eksik olması eksik grubunu oluşturur.
- Aynı takım döneminde ve aynı pozisyon/sırada, önündekilerin tamamının kadroda olduğu maçlarla en az birinin eksik olduğu maçların H2 sonuçları karşılaştırılır. Genel H2 farkı ve benzer H1 süresine göre fark ayrı verilir. Her grupta en az 5 geçerli gözlem olduğunda fark raporlanır. H1 sıfırı yalnız tam sıfırla eşleşir. Kadro düzeltmesi, bugünkü koşulun ortalaması ile iki grubun ortak ortalaması arasındaki farkı trend tahminine ekler. Takım kadrosu ile süre arasındaki ilişki gözlemseldir.
- Birinci tercih sıraları sezon genelini yansıtan onaylı depth chart’tan gelir. Maçtaki ilk beş ayrı bir gözlemdir. Bir oyuncunun ilk beş sıklığı, H2 oynama oranı ve süreleri, önündekiler kadrodayken de artıyorsa araştırmacı bu maçları rol artışı açısından inceleyebilir.

## Yeni takımda kaç maçta öğrenildi?

Takım değişikliğinde her yeni takım dönemi kendi süresiyle başlar. Eski takımın o sezonki gözlemleri zaman çizelgesinde görünür. Sezonlar arası geçişte önceki sezondaki son gözlenen takım yalnız takım değişimini tanımaya yardım eder. Arşivde karşılaştırılabilir önceki takım bilgisi yoksa ilk görünüm doğrulanmış transfer sayılmaz. Maç sırası oyuncunun yeni takımda aday olduğu karşılaşmaları sayar.

Kişisel örnekler aynı takım dönemi, pozisyon, sıra, gerçek ilk beş durumu, kadro koşulu ve benzer H1 ile seçilir. Rol ortalaması aynı takımın ve sezonun diğer oyuncularından, benzer rol, ilk beş, kadro ve H1 koşullarıyla hesaplanır. Aynı pozisyondaki örnek sayısı yetersizse aynı rol grubundaki diğer pozisyonlara genişletilir. Bir maçtan birden fazla takım arkadaşı gelirse önce o maçın ortalaması alınır. Kişisel ve rol örneklerinin sayısı ve pozisyon kapsamı oyuncu detayında görünür.

Geçerli bir rol ortalaması varken kişisel ağırlık **n / (n + k)** olarak hesaplanır. Burada n oyuncunun benzer geçmiş maç sayısı, k ise UI’dan seçilen başlangıç ağırlığıdır. n sıfırken rol ortalaması kullanılır. Rol örneği yetersizken yalnız yeterli kişisel örnek varsa beklenti verilir.

| Rol ağırlığı k | İlk 5 maç MAE · 1.713 kayıt | 6–10. maç MAE · 1.973 kayıt | 11. maç ve sonrası MAE · 13.923 kayıt |
| ---: | ---: | ---: | ---: |
| 2 | 165,09 sn | 161,69 sn | 173,90 sn |
| 5 | 165,50 sn | 160,36 sn | 174,02 sn |
| 10 | 166,29 sn | 160,36 sn | 175,09 sn |

Her sütunda üç koşu aynı oyuncu-maçlar üzerinde ölçüldü. İlk beş maçtaki toplam 3.561 adayın 1.713’ünde birleşik yöntem tahmin üretti. Bu grupta kendi geçmişine dayanarak beş benzer maç toplamak henüz mümkün değildir. Rol ortalaması tek başına aynı 1.713 kayıtta 167,70 sn hata verdi. k=5 ile kişisel bilgi eklendiğinde hata 165,50 sn oldu. Ağırlık seçiminin etkisi döneme göre değişti. k=5 başlangıç ayarı olarak korundu.

**Robert Covington, 8 Kasım 2023.** Clippers’tan 76ers’a geçen Covington yeni takımdaki dördüncü uygun maçında H1’de 5:37 oynadı. Bir benzer kişisel maçta H2 süresi 12:00, altı benzer rol maçında H2 ortalaması 7:27 idi. Kişisel ağırlık 1/6 ile beklenti **8:12**, gerçekleşen süre **9:24** oldu. Maç kimliği 1346, oyuncu kimliği 541.

## Arşiv ve doğrulama

| Kayıt | Reports kimliği |
| --- | --- |
| Düzeltilmiş dört sezonluk R03 kaynağı | `f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64` |
| R05 · k=2 | `efc6708e-85b6-4731-8463-6657781ba91e` |
| R05 · k=5 · varsayılan | `ac13c237-6711-4989-8680-07f7115529c4` |
| R05 · k=10 | `cd7326ea-99c6-4501-bcdf-3fcf1d464f69` |

Bağımsız hesap 110.942 kaydın devredeki H1 süresini, takım dönemindeki maç numarasını, son 5 ortalamasını ve trend tahminini doğruladı. Kaydedilen tahminler ve R03 sonuçlarıyla sezon ve transfer gruplarındaki hata ölçümleri tekrar hesaplandı. Covington örneğinde benzer altı takım maçı ve kişisel maç ayrıca kontrol edildi. İzole PostgreSQL ve HTTP doğrulamasında 422 kontrol, özel R05 kronoloji ve transfer testinde 14 kontrol geçti. 233 UI testi ve gerçek rapor üzerinden masaüstü/mobil görüntülemeyi de kapsayan 20 tarayıcı kontrolü geçti.

[Makinece okunabilir sonuçlar ve kanıt](../verification/h2-r05-trend-ve-transfer-2026-11-14.json) · [Araştırma checklist’i](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md)
