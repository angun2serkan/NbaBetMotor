# R08 · İlk yarı performansı ikinci yarı süre tahminini iyileştiriyor mu?

1 Ocak 2023’ten 2025–2026 sezonunun sonuna kadar 4.356 maçta 110.942 aday oyuncu-maç incelendi. Dört tahminin de üretilebildiği 105.772 oyuncu-maçta en düşük ortalama mutlak hatayı **ham H1 istatistikleri** verdi. Temel tahmine göre kazanım oyuncu-maç başına **0,575 saniye** oldu. Kazanım, iki tahminin aynı oyuncu-maçtaki mutlak hataları arasındaki ortalama farktır.

## Hangi tahminler karşılaştırıldı?

Temel tahmin güncel H1 süresi, maça ilk beşte başlama, sezonluk depth chart sırası, öndeki oyuncuların kadro durumu ve H1 faul düzeyini (0, 1, 2, 3, 4+) kullanır. Buna üç farklı biçimde performans bilgisi eklenir. Ham sürüm ikilik, üçlük ve serbest atışların isabet ve denemelerini, hücum ve savunma ribaundunu, asist, top kaybı, top çalma ve bloğu kullanır. Örneğin 1/1 ile 7/7 şut farklı girdilerdir. Sayı oyuncu ekranında görünür. Modelde sayıyı oluşturan isabetler bir kez sayılır.

Bir istatistik ve bir kart penceresi için beklenti ve sapma şöyle hesaplanır.

```text
Geçmiş H1 üretim hızı = geçmiş H1 istatistik toplamı / bu gözlemlerdeki H1 dakika toplamı
Beklenen H1 istatistiği = bu maçın H1 dakikası × geçmiş H1 üretim hızı
Kişisel sapma = bu maçta gerçekleşen H1 istatistiği − beklenen H1 istatistiği
```

Yayımlanan koşuda sezon içi, son 5, son 10 ve son 20 maç pencereleri aynı tahminde **ayrı girdiler** oluşturur. Tek pencere seçimi ayrı bir koşu olarak kaydedilebilir. Tam kapsama sahip maç öncesi karttan istatistik ve süre ortalamaları alınır. Kart eksik olduğunda, o oyuncunun aynı takım dönemindeki önceki maçlarda hem istatistiğin hem sürenin geçerli olduğu H1 gözlemleri kullanılır. Transferden sonra yeni takım geçmişi esas alınır. Bir hız için en az 12 dakika geçerli geçmiş H1 gerekir. H1 süresi sıfır olduğunda o süreye karşılık beklenen üretim sıfırdır. Oyuncu H2 adayı olarak kalır.

Ridge her sezon başında sıfırdan başlar. Her maç günü katsayılar o sezonun **daha önceki günlerinde** tamamlanan en az 30 eksiksiz oyuncu-maçla hesaplanır. Ceza katsayısı 1’dir ve sabit terim ceza dışıdır. Tüm R08 sürümleri aynı geçmiş örneklerle eğitilir. Oyuncu başına çıktı 0–1.440 saniye aralığındadır. Hedef gerçekleşen Q3 + Q4 süresidir. Tahminler maç paketlerine kaydedilir, ardından gerçekleşen süreler ayrı hedef arşivinden okunur. Skor farkı R08’de sonuçları incelemek için kullanılır.

## Performans bilgisinin ek katkısı

Ortak örneklem 4.317 maçta 105.772 oyuncu-maçtır. Temel ve ham sürümler tek başlarına 109.856 oyuncu-maça tahmin üretebildi. Karşılaştırma tablosunda hepsi dört sürümün de tahmin verebildiği kayıtlarda puanlandı. Kazanım temel MAE eksi aday MAE’dir. Belirsizlik aralığında aynı maçtaki oyuncular birlikte ele alınır.

| Tahmine eklenen bilgi | Ortalama mutlak hata (sn) | Temele göre kazanım (sn) | Yaklaşık %95 aralık (sn) |
| --- | ---: | ---: | ---: |
| Temel | 181,575 | — | — |
| Ham H1 istatistikleri | 181,000 | +0,575 | +0,380 ile +0,770 |
| Kişisel sapmalar | 182,453 | −0,878 | −1,151 ile −0,605 |
| Ham H1 ve kişisel sapmalar | 181,280 | +0,295 | +0,047 ile +0,543 |

İstatistik grupları tek tek eklendiğinde kazanım şutlarda +0,223 sn, ribaundlarda +0,213 sn, asist ve top kaybında +0,063 sn, top çalma ve blokta +0,076 sn oldu. Son iki grubun belirsizlik aralıkları sıfırı kapsıyor. Her grup ayrı bir tahminde sınandığından bu değerler toplanmaz.

| Değerlendirme sezonu | Maç | Aday oyuncu-maç | Dört tahminin ortak kapsamı | Ham H1 kazanımı (sn) | Ham H1 + sapma kazanımı (sn) |
| --- | ---: | ---: | ---: | ---: | ---: |
| 2022–2023, 1 Ocak’tan itibaren | 684 | 17.344 | 16.889 | +1,22 | +1,725 |
| 2023–2024 | 1.224 | 31.557 | 29.992 | +0,48 | −0,122 |
| 2024–2025 | 1.227 | 31.207 | 29.661 | +0,43 | +0,198 |
| 2025–2026 | 1.221 | 30.834 | 29.230 | +0,45 | −0,005 |

2022–2023’ün önceki 545 maçı eğitim geçmişinde kullanıldı. Değerlendirme kapsamı R03 ve R07 ile aynıdır. İnceleme bekleyen 16 maç ve hatalı çeyrek süreleri bulunan iki maç kapsam dışında tutuldu. R05 ve ham H1 tahmini birlikte mevcut olan 79.201 oyuncu-maçta R05’in MAE’si 174,960 sn, ham H1 tahmininin MAE’si 174,614 sn oldu. Kazanım +0,347 sn ve yaklaşık %95 aralık −0,266 ile +0,959 sn. R05 ile ham H1 + sapma karşılaştırması 77.520 ortak gözlemde +0,130 sn kazanım verdi (−0,488 ile +0,747 sn). Bu deneyden sonra R05 referansı korunuyor.

## Oyuncu normalini aşınca H2 süresi nasıl değişti?

Sezon içi kartına göre beklenen değeri en az bir birim aşan ilk yarılar, sapması −1 ile +1 arasında olan ilk yarılarla karşılaştırıldı. Aynı sezon, iki dakikalık H1 aralığı, ilk beş/yedek durumu, depth chart rolü ve kadro koşulunda her iki grupta en az iki farklı maç arandı. Beklentisine yakın grubun H2 ortalaması her hücrede beklentiyi aşan gözlem sayısıyla ağırlıklandırıldı. Bu karşılaştırmada H1’i pozitif oyuncular yer alır.

| H1 istatistiği | Beklentiyi aşan oyuncu-maç | Beklentisine yakın oyuncu-maç | Gerçekleşen ortalama H2 farkı (sn) |
| --- | ---: | ---: | ---: |
| Sayı | 28.283 | 18.551 | +20,6 |
| Asist | 14.787 | 51.710 | +12,3 |
| Hücum ribaundu | 7.692 | 66.392 | −12,3 |
| Savunma ribaundu | 16.449 | 45.641 | −0,6 |
| Top çalma | 6.389 | 69.285 | +3,9 |
| Blok | 3.731 | 72.188 | −9,5 |

Benzer koşullarda sayı ve asistte kişisel beklentiyi aşanlar ortalamada daha uzun H2 oynadı. Bu gözlem tek bir ek asistin bir oyuncuya 12 saniye kazandırdığı şeklinde yorumlanamaz. Aynı gruptaki gözlemler farklı oyunculardan gelebilir.

**Oyuncu örneği.** Anthony Davis 21 Kasım 2023’te ilk yarıda 18:56 oynadı ve 10 ribaund aldı. Sezon içi kartı bu sürede 1,38 hücum ve 4,40 savunma ribaundu öngörüyordu. Toplam kişisel sapma +4,22 ribaunddu. Son beş maç penceresiyle beklenen toplam 6,90’dı. O maç için temel H2 tahmini 17:00, ham H1 tahmini 16:56, yalnız sapma tahmini 18:35, ham H1 + sapma tahmini 17:41 ve gerçekleşen H2 10:15’ti. Lakers devrede 21 sayı öndeydi.

## İlk beşin eksik ve fazla tahminleri

Aşağıdaki yönlü hata, ham H1 + sapma tahmininden gerçekleşen H2 çıkarılarak bulunur. Düşük tahmin yüzdesi aynı ortak oyuncu-maçlarda hesaplanır.

| Devre farkı | İlk beş oyuncu-maç | Temel → ham + sapma MAE (sn) | Ham + sapma ortalama yönlü hata (sn) | Temel → ham + sapma düşük tahmin oranı |
| --- | ---: | ---: | ---: | ---: |
| Berabere | 1.285 | 188,49 → 186,45 | −56,95 | %66,5 → %66,0 |
| 1–5 | 14.033 | 183,49 → 182,72 | −35,25 | %63,2 → %62,1 |
| 6–10 | 11.460 | 188,48 → 188,10 | −18,32 | %60,0 → %58,9 |
| 11–15 | 7.838 | 201,12 → 200,42 | +18,58 | %52,9 → %52,3 |
| 16–20 | 4.633 | 221,82 → 221,97 | +63,60 | %45,5 → %44,6 |
| 21+ | 3.504 | 269,09 → 271,07 | +170,07 | %28,9 → %29,2 |

Devre farkı 1–5 sayı olduğunda ilk beşin süresi ortalama 35 saniye eksik, 21 ve üstünde 2 dakika 50 saniye fazla tahmin edildi. R09’da devre farkının büyüklüğü ve önde/geride olma durumunun oyuncunun rolüyle ilişkisi sınanacak.

## Ekran ve arşiv

**H2 süre modeli → R08** bölümünden dört pencere birlikte veya tek pencere seçilerek yeni koşu başlatılabilir. **Reports → R08 · İlk yarı performansı ve kişisel normal** raporunda dönemi ve oyuncu grubunu seçerek yöntemleri karşılaştırabilirsiniz. Devre farkı tablosunda takımı önde ve geride olanlar ayrı seçilebilir. Oyuncu-maç detayında 13 istatistiğin gerçekleşeni, bekleneni, sapması, geçmiş H1 dakika başına değeri ve geçmiş maç sayısı görüntülenir.

Yayımlanan koşunun kimliği `e0b6fe0c-7268-4425-9528-f82862b2ba83`. JSON kaydında aynı koşunun R07, R05 ve R03 arşiv bağlantıları, sezon hash’leri, kullanılan ayarlar ve sayısal karşılaştırmalar vardır. Ayrı bir hesapla 110.942 oyuncu-maçın eğitim sayısı ve tahminleri, 4.356 maç paketi, dört sezon hash’i, 260 yöntem karşılaştırması ve devre farkına göre 2.040 karşılaştırma doğrulandı. Ayrıca 2.608 istatistik hücresi ve 65 eşlenmiş H2 özetinin gözlem sayıları ve ortalamaları kontrol edildi.

[Sayısal sonuçlar ve doğrulama kaydı](../verification/h2-r08-ilk-yari-performansi-2026-11-15.json) · [Geliştirme checklist’i](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md)
