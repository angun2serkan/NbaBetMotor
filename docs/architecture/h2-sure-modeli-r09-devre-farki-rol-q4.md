# R09 · Devre farkı, oyuncu rolü ve geçmiş Q4 kullanımı

16 Kasım 2026 tarihli dört sezon araştırmasında en düşük ortalama mutlak hatayı Ridge verdi. Devre farkını oyuncu rolüyle birlikte kullanmak ve geçmiş son çeyreklerden yararlanmak, temel Ridge tahmininin hatasını oyuncu-maç başına 7,12 saniye azalttı. Uzun oynayanlarda büyük eksik tahminler azaldı. Bu iyileşmenin hangi maç koşullarında tersine döndüğü aşağıdaki rol sonuçlarında görülebilir.

## Hangi bilgi hangi sırayla eklendi?

| Sürüm | Devrede modele verilen bilgi | Ölçülen katkı |
| --- | --- | --- |
| Temel | Güncel H1 süresi ve sıfır H1 işareti, ilk beş ve sezonluk depth chart rolü, öncelikli takım arkadaşının kadro durumu, faul düzeyi ve ham H1 istatistikleri | Ortak başlangıç. R08 ham istatistiklerinin girdi tanımı R09 eğitim örnekleminde yeniden eğitildi. |
| + Devre farkı | Takım açısından imzalı fark, farkın mutlak değeri ve eksik değer işareti | Skoru bilmenin ek katkısı. Örneğin takım 12 sayı gerideyse imzalı değer −12, büyüklük 12. |
| + Rol × fark | İmzalı ve mutlak farkın ilk beş, ilk yarıda hiç süre almayan yedek ve rolü bilinmeyen oyuncular için ayrı çarpımları | Açık rol etkileşimlerinin ek katkısı. Referans grup H1’de oynayan yedekler. Ağaçlar önceki sürümde de skor ve rolün birlikte etkisini öğrenebilir. |
| + Geçmiş Q4 | Aynı sezon ve aynı takım dönemindeki önceki dört kadro maçında geçerli gözlem sayısı, Q4’te oynama oranı ve ortalama Q4 saniyesi | Bir oyuncunun son çeyrek rotasyonundaki yerini bilmenin ek katkısı. |

Dört maçlık pencereye kadroda olup Q4’ü 0:00 geçen oyuncular dahil. Geçmişi bulunmayan bir oyuncunun gözlem sayısı sıfırdır. Takım değişiminde, eski takıma dönüşte ve yeni sezonda pencere yeniden başlar. Her maç gününün bütün tahminleri o günden önceki maçlarla hazırlanır. Depth chart öncelikleri, proje kararına uygun olarak geçmiş sezonlar için düzenlenen sezonluk rol sıralamasından gelir. Puanlama hedefi uzatmalar hariç Q3 + Q4’tür. Bu araştırmada takım dakika tahsisi henüz uygulanmadı.

## Dört sezonun sonucu

1 Ocak 2023’ten itibaren 2022–2023, 2023–2024, 2024–2025 ve 2025–2026 normal sezonları kapsandı. İlk sezonun önceki 545 maçı eğitim geçmişi sağladı. R03’te geçersiz süre nedeniyle dışlanan iki maç kapsam dışında tutuldu. Gerçek 4.356 maçta 110.942 aday kaydedildi. Son üç sezonun açılış gecelerindeki altı maçta modelin gerektirdiği 30 önceki sezon içi eğitim satırı henüz oluşmamıştı. Ortak ölçüm 4.350 maç ve 110.785 oyuncu-maçı kapsıyor.

| Model | Temel MAE (sn) | + Devre farkı | + Rol × fark | + Geçmiş Q4 | Baştan sona kazanım (sn) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Ridge | 181,58 | 181,69 | 176,15 | **174,46** | 7,12 |
| Random Forest | 183,34 | 177,50 | 177,23 | 176,24 | 7,09 |
| CatBoost | 184,40 | 179,01 | 179,29 | 178,04 | 6,37 |
| EBM | 183,83 | 179,14 | 178,26 | 176,19 | 7,65 |

MAE, mutlak tahmin hatasının oyuncu-maç başına ortalamasıdır. Ridge’de devre farkını tek başına eklemek MAE’yi 0,11 saniye artırdı. Açık rol etkileşimleri önceki sürüme göre 5,53 saniye, geçmiş Q4 bilgisi de 1,69 saniye kazandırdı. Diğer üç modelde en büyük artımlı kazanım devre farkı ilk kez eklendiğinde geldi. Geçmiş Q4, önceki sürümün MAE’sini dört modelde de düşürdü.

Ridge’in toplam 7,12 saniyelik kazanımının maç bazında kümelenmiş yaklaşık %95 aralığı 6,31–7,92 saniye. Dört ayrı sezondaki kazanımlar sırasıyla 6,77, 7,75, 7,26 ve 6,52 saniye. Arşivlenmiş R05 referansının da tahmin verdiği 79.201 oyuncu-maçta R05’in MAE’si 174,96, tam R09 Ridge’in MAE’si 165,34 saniye. R05 karşılaştırmasının paydası daha küçük.

## H2’de en az 18 dakika oynayanlarda en az 3 dakika eksik tahmin

Aşağıdaki her satır aynı 13.014 oyuncu-maçı kullanır. Gerçekleşen H2 en az 1.080 saniye ve gerçekleşen H2 eksi tahmin en az 180 saniyeyse olay sayılır. Tam 18:00 ve tam 3:00 eşiklere dahildir. Hatalar yuvarlanmamış tahminle hesaplanır.

| Model | Temel sürümde sayı / oran | Tüm girdilerle sayı / oran | Eksik tahmin sayısındaki azalma |
| --- | ---: | ---: | ---: |
| Ridge | 8.647 / %66,44 | 7.835 / %60,20 | 812 |
| Random Forest | 9.165 / %70,42 | 8.531 / %65,55 | 634 |
| CatBoost | 9.908 / %76,13 | 9.225 / %70,89 | 683 |
| EBM | 8.746 / %67,20 | 7.888 / %60,61 | 858 |

Ridge’in tam sürümünde uzun oynayan grubun MAE’si 242,14 saniye. Genel örneklemdeki 174,46 saniyenin üzerinde. **Devreyi 1–5 sayı önde kapatan ilk beş oyuncularında**, uzun oynayan 2.233 oyuncu-maçtaki büyük eksik tahminler 1.366’dan 903’e indi. **Devreyi 21+ sayı geride kapatan ilk beş oyuncularında** aynı sayı 230 oyuncu-maçta 169’dan 219’a yükseldi. Bu son grubun bütününde ortalama mutlak hata azalırken, ikinci yarıda uzun süre sahada kalanların dakikaları daha sık düşük tahmin edildi.

Ekrandaki diğer grup devrede tanımlanabilir. Her modelin temel sürümünde en az 18 dakika beklediği oyuncular, o modelin dört sürümünde sabit tutulur. Bu grupta Ridge’in 2.300 tahmininde büyük eksik sayısı 207’den 219’a çıktı. Random Forest 52, EBM 1.671 oyuncu-maçta temel tahminini bu eşiğe çıkardı. CatBoost’un temel tahmini hiçbir oyuncu-maçta 18 dakikaya ulaşmadı. Bu durumda oran tanımsızdır.

## Ekranlar ve doğrulama

H2 Süre Modeli sayfasında R09 bölümünü açın. Model Karşılaştırma ekranında sezon, oyuncu grubu, devre farkı aralığı ve önde/geride durumuyla aynı soruyu daha dar koşullarda inceleyebilirsiniz. Oyuncu-maç tablosundaki model filtresi, gerçekleşen H2’si 18+ dakika olup seçili modelde en az üç dakika eksik tahmin edilen kayıtları açar. Reports’ta özet karşılaştırma ve 16 model/sürüm deneyi ayrı başlıklardan açılır.

Karşılaştırma kimliği `aac579aa-8080-4cab-9382-1262b2437806`, kaynak R08 yayını `e0b6fe0c-7268-4425-9528-f82862b2ba83`. Bağımsız doğrulama R03 kaynağından Q4 geçmişini yeniden oluşturdu, 2.316 eğitim günü/model kaydını, dört modelin tahmin arşivini, 1.680 filtre ve girdi sürümü sonucunu ve bunların 13.440 uzun süre grubu ölçümünü kontrol etti. [Sayısal sonuçlar ve doğrulama kaydı](../verification/h2-r09-devre-farki-rol-q4-2026-11-16.json).
