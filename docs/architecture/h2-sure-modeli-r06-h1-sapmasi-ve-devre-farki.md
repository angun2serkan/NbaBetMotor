# R06 · İlk yarı kullanımı ve devre farkına göre tahmin hatası

R06 iki soruyu ayrı raporlarda inceler. Birincisi, oyuncunun bugünkü ilk yarı süresini kendi yakın geçmişiyle karşılaştırmanın ve sürenin Q1 ile Q2 arasındaki dağılımını bilmenin ikinci yarı tahminine katkısını ölçer. İkincisi, yayımlanmış R05 tahminlerinin devredeki skor farkına göre hangi yönde ve ne kadar saptığını gösterir. Hedef her oyuncunun normal sürede Q3 ve Q4'te oynadığı toplam saniyedir.

## Oyuncunun alışılmış süresi ve çeyrek dağılımı

Varsayılan deney, oyuncunun aynı takım dönemindeki son 10 aday maçına bakar. Sıfır süre gözlemdir. En az 5 geçerli H1 varsa geçmiş ortalaması ve örnek standart sapması hesaplanır. Güncel H1 eksi geçmiş ortalama oyuncunun süre sapmasını verir. −2 ile +2 dakika arasındaki farklar (sınırlar dahil) raporda aynı grupta gösterilir. Model sapmayı saniye cinsinden sürekli değer olarak kullanır. Standart sapma sıfırsa standartlaştırılmış fark boş bırakılır. Takım değişiminde ve sezon başında kişisel geçmiş yeniden başlar.

Ham karşılaştırma, güncel H1 süresi, H1'in sıfır olup olmadığı, gerçek ilk beş ve sezonluk depth chart rolünü kullanır. İkinci sürüm H1 sapmasını, üçüncü sürüm ayrıca Q2 süresi eksi Q1 süresini alır. Toplam H1 sabitken bu son değer sürenin hangi çeyrekte yoğunlaştığını söyler. Üç Ridge deneyi her maç gününde yalnız o sezonun önceki günlerindeki aynı eksiksiz örneklerle yeniden eğitilir. En az 30 eğitim kaydı gerekir. Süre girdileri 720 saniyeye bölünür, ceza katsayısı 1'dir ve sabit terim cezadan muaftır. Tahminler 0–24 dakika arasında tutulur. Devre skor farkı yalnız hata incelemesinde kullanılır.

| Aynı oyuncu-maçlarda karşılaştırma | Kayıt | Başlangıç mutlak hatası | Yeni mutlak hata | Kazanım |
| --- | ---: | ---: | ---: | ---: |
| Ham H1 ve rol → H1 sapması eklenince | 100.338 | 184,48 sn | 183,85 sn | 0,63 sn |
| H1 sapması → Q1/Q2 dağılımı da eklenince | 100.338 | 183,85 sn | 183,71 sn | 0,14 sn |
| Yayımlanmış R05 → H1 sapması ve Q1/Q2 kullanan Ridge | 76.164 | 175,71 sn | 175,74 sn | −0,03 sn |

Özelliklerin ikisi birlikte ham karşılaştırmanın mutlak hatasını 0,77 saniye azalttı. Ortak kapsamdaki R05 ile hata hemen hemen aynı kaldı. Bu koşu R05'i değiştirmek için bir iyileşme göstermedi. R06, H1 sapması ve çeyrek düzeni için bir özellik deneyi olarak arşivlendi.

R05 ile son sürüm arasındaki küçük genel farkın altında grup farkları var. R06 ile ilk beşte ortalama mutlak hata 0,62 saniye, H1'de süre alan yedeklerde 3,20 saniye azaldı. H1'i sıfır olan yedeklerde ise 4,22 saniye arttı. Her grupta aynı oyuncu-maçlar karşılaştırıldı.

## Devrede skor farkı açıldığında hata nasıl değişiyor?

Tablo, varsayılan R05 birleşik tahmini ve gerçekleşen H2 süresi bilinen 79.201 oyuncu-maçı kapsar. İşaretli hata tahminden gerçekleşen süre çıkarılarak hesaplanır. Eksi değer eksik, artı değer fazla tahmini gösterir. Son sütundaki ortalama mutlak hata iki yöndeki hataların büyüklüğünü ölçer.

| Devrede mutlak fark | Oyuncu-maç | İlk beş ortalama hatası | H1'de oynayan yedek | H1'de oynamayan yedek | Tüm oyuncularda ortalama mutlak hata |
| --- | ---: | ---: | ---: | ---: | ---: |
| Berabere | 2.398 | −55 sn | +19 sn | +53 sn | 2:36 |
| 1–5 sayı | 26.028 | −36 sn | +5 sn | +38 sn | 2:38 |
| 6–10 sayı | 21.269 | −17 sn | −1 sn | +21 sn | 2:42 |
| 11–15 sayı | 14.482 | +24 sn | −17 sn | −23 sn | 2:58 |
| 16–20 sayı | 8.497 | +62 sn | −30 sn | −63 sn | 3:19 |
| 21+ sayı | 6.527 | +195 sn | −59 sn | −202 sn | 4:15 |

İlk beşte ortalama hata 6–10 ile 11–15 sayı aralıkları arasında yön değiştirdi. 1–5 sayılık farkta ilk beşin %63,9'u düşük tahmin edilirken 21+ farkta %74,9'u yüksek tahmin edildi. H1'de hiç oynamayan yedeklerde aynı iki aralıkta yön tersine döndü. Her iki grubun ortalama hatasındaki bu yön değişimi dört sezonun her birinde görüldü. Aralıklar devredeki farkı ölçer. Devrede yakın olan bir maçın son dakikalarda da yakın kalacağı varsayılmaz.

21+ sayı geride olan takımın H1'de hiç oynamayan yedeklerinde ortalama hata −3:44, 21+ sayı önde olanlarda −3:05 idi. Aynı koşullarda ilk beşin ortalama hataları sırasıyla +3:15 ve +3:16 idi. Karşıt yönler toplandığında 21+ fark grubunda tüm oyuncuların ortalama işaretli hatası yalnız −3 saniyedir.

Bu örüntünün birkaç oyuncunun aynı maçta benzer biçimde etkilenmesine ne kadar duyarlı olduğunu kontrol etmek için maçları sezon ve fark aralığı içinde 5.000 kez yeniden örnekledik. Oyuncular aynı maç içinde birlikte kaldı. 21+ ve 1–5 aralıklarının ortalama işaretli hata farkı ilk beşte +231 saniye (yüzdelik %95 aralık +210 ile +253), H1'de oynamayan yedeklerde −240 saniye (−263 ile −216) oldu. Bu karşılaştırma R09'da devre farkı ile oyuncu rolünü birlikte sınamayı destekliyor. Gelecek maçlarda tahmin başarısına katkıyı R09'daki kontrollü deney ölçecek.

## Arşiv ve kullanım

**H2 süre modeli → R06** bölümünde geçmiş penceresi ile en az gözlem sayısı ayarlanabilir. Tek koşu iki rapor üretir. **Reports** listesinden her birinin başlığı açılarak sezon ve oyuncu grubu seçilebilir. Skor farkı raporunda oyuncunun takımı açısından önde, geride veya berabere durumu ayrıca seçilir.

| Yayımlanmış kaynak veya sonuç | Reports kimliği |
| --- | --- |
| R03 devre kayıtları | `f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64` |
| R05 birleşik tahminleri, rol ağırlığı 5 | `ac13c237-6711-4989-8680-07f7115529c4` |
| R06 H1 sapması, Q1/Q2 ve hata yönü | `4f572497-42e0-4f0c-a4df-4e79880fd424` |
| R06 devre skor farkına göre R05 hata yönü | `2b64f617-8946-4e6f-859f-a9b999df67af` |

1 Ocak 2023'ten itibaren 4.356 maçtaki 110.942 aday oyuncu-maç incelendi. Önceki 545 maç yalnız sezon içi geçmiş sağladı. R05 birleşik tahmininin ve H2 sonucunun bulunduğu 79.201 kayıt devre farkı analizine girdi. Kaynakları sabitlenmiş dört sezonun tahminleri, sonuçlarla puanlanmadan önce içerik özetiyle veritabanına kaydedildi. Ayrı bir hesapla 110.942 oyuncu-maçın tahminleri, geçmiş ve eğitim örnek sayıları, H1 sapması, ortak örneklem sonuçları ve skor farkına ait 340 dolu rapor hücresi doğrulandı.

[Sayısal sonuçlar ve doğrulama kaydı](../verification/h2-r06-h1-ve-devre-farki-2026-11-14.json) · [Geliştirme checklist’i](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md)
