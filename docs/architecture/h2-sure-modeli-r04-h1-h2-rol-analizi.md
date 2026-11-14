# R04 · İlk yarı süresine göre ikinci yarı beklentisi

14 Kasım 2026 tarihli koşu şu soruya cevap verir. **Bir oyuncu bugün ilk yarıda Y dakika oynadıysa, önceki benzer maçlarında ikinci yarıda kaç dakika oynadı?** Başlangıç ayarları ±1 dakika ve en az 5 geçerli geçmiş maçtır. Dört sezonda incelenen 110.942 oyuncu-maç kaydının 63.457 tanesinde bu sayıya ulaşıldı (%57,2).

## Bir oyuncu üzerinden okuma

2 Mart 2024 Lakers–Nuggets maçında Anthony Davis ilk yarıda **19:08** oynadı. Bu maç gününden önce aynı sezonda devrede aday olduğu 57 maç vardı. Bunların 31’inde ilk yarı süresi 18:08–20:08 arasındaydı. O 31 maçtaki H2 ortalaması **16:53**, ortancası **17:54** ve ortadaki %50’nin sınırları 15:00–19:53 idi. Genel sezon içi H2 ortalaması **17:06** idi. İncelenen maçta gerçekleşen H2 ise **19:47** oldu. Ekranda genel ortalama, benzer geçmişten elde edilen beklenti ve gerçekleşen H2 aynı oyuncu için ayrı etiketlerle gösterilir. Tahmin hatasının ölçümü R06’da yapılacak.

**H2 süre modeli → R04 → Aç** son koşunun sonucunu ve yeni bir koşunun iki ayarını gösterir. **Maç ve oyuncu analizlerini aç** ile sezonu, takımı ve maçı seç. Örneği bulmak için 2023–2024, Los Angeles Lakers ve 2 Mart 2024 tarihli maçı seç (maç 2126, oyuncu 34). Oyuncu detayındaki grafikte her nokta önceki bir maçtır. Eşleşen maçların tarihlerini ve sürelerini alttaki listeden okuyabilirsin. **Reports → R04 · H1–H2 ve rotasyon → Aç** aynı koşunun ayrıntılarını modalda açar.

## Devre kadrosu nasıl doğrulandı?

İlk R04 koşusunda eski R03 arşivinin 93.219 aday kaydının 47.224’ünde (%50,7) beklenti üretildi. H1’i 0:00 olan 9.528 adayın 9.463’ünün H2’de oynaması üzerine ham çeyrek tablolarına dönüldü. İçe aktarıcının maç sonunda oynamayan oyuncuların çeyrek satırlarını istatistik tablolarına yazmadığı doğrulandı. Bu seçim hem H1 sıfırlarının oranını hem ikinci tercihin önündeki oyuncunun kadroda sayılmasını etkiliyordu.

Çeyrek kadrosu sürümü, arşivlenmiş Q1/Q2 tablolarında uygun yedek olarak listelenen oyuncuları o çeyrekte 0:00 ile alır. Kadro dışı, giyinmemiş, takımla bulunmayan veya cezalı oyuncular ayrı tutulur. H2 etiketi sonradan Q3/Q4’ten okunur. İlk kontrol maçında (24 Ekim 2023, maç 1231) Justin Holiday, DeAndre Jordan ve Julian Strawther iki ilk yarı çeyreğinde de Denver listesinde görünür. Bu üç oyuncu H1=0:00 ve H2=0:00 ile analize katılır. Sezonun ham HTML’i maç sonrasında arşivlendiği için geçmişte canlı bir yayın zaman damgası doğrulanmış sayılmaz. Hesap çeyrek listelerindeki oyuncu kimliğini, uygunluğunu ve o çeyreğin süresini kullanır.

Değerlendirme döneminde 17.723, öncesindeki geçmişte 2.169 uygun yedek kaydı geri kazanıldı. Düzeltilmiş değerlendirme evreninde H1’i 0:00 olan 27.251 adayın 9.463 tanesi (%34,7) H2’de oynadı. Bu adayların 21.572 tanesinde en az beş benzer geçmiş maç vardı. İlk kontrol arşivi ve raporu eski kaynak sürümüyle incelenebilir.

## Hangi kayıtlar eşleşir?

1. Aday evreni ve H2 hedefi tamamlanmış R03 dört sezon arşivinden gelir. H1, Q1 ve Q2 saniyelerinin toplamıdır. Gerçekleşen H2, Q3 ve Q4 saniyelerinin toplamıdır. Uzatma hariçtir. R03’te dışlanan karşılaşmalar geçmişe veya sonuçlara girmez.
2. Her oyuncu-maç için yalnız aynı oyuncunun aynı sezondaki **daha önceki maç günleri** alınır. H1 pozitifse iki H1 arasındaki mutlak fark ayarlanan toleransı aşmamalıdır. H1 tam 0:00 ise yalnız geçmişteki tam 0:00 ile eşleşir. Kadroda H1 sıfırı korunur. H2 sıfırı geçerlidir, eksik H2 örneğin paydasından çıkarılır.
3. Oyuncu birden fazla pozisyonda listelenmişse en yüksek önceliği kullanılır. Eşit sıralarda sabit PG, SG, SF, PF, C sırası kullanılır. Gerçek maçın ilk beş bilgisi ayrı gösterilir. Depth chart, kullanıcının sezon genelini değerlendirerek düzenlediği R03 sürümüdür.
4. Önce pozisyonlarının birinci tercihleri, ardından ikinci ve diğer tercihler incelenir. İkinci tercihte aynı takım, ana pozisyon ve ikinci sıra şartına göre iki geçmiş grup oluşturulur. İlk grupta önündeki birinci tercih devre kadrosundadır, ikincisinde yoktur. Bugünkü durumla eşleşen gruptan beklenti hesaplanır. Kadroda olup H1’i 0:00 olan birinci tercih ayrıca işaretlenir ve kadroda grubuna dahildir. Tek bir birinci tercih belirlenemiyorsa bu koşul belirsizdir. Diğer rollerde karşılaştırma oyuncunun aynı sezon içindeki benzer H1 maçlarını kullanır.
5. En az beş geçerli maç varsa **beklenen H2 = eşleşen geçerli maçlardaki H2 saniyelerinin toplamı / geçerli maç sayısı**. Ortalama, ortanca, ortadaki %50, oynama oranı ve oynadığında ortalama H2 birlikte okunabilir. Bir ila dört karşılaştırmada tekil sonuçlar gösterilir. Benzer geçmişi olmayan oyuncuda varsa koşulsuz sezon ortalaması görülebilir. Hiç geçmişi bulunmayan oyuncuda süre boş kalır.
6. Sezon içi ve son 5/10/20 dağılımları devrede aday olunan geçmiş maçları kapsar. Maç öncesi kartın ve önceki sezon kartının örnekleri kendi kurallarıyla gösterilir. Kartın düz ve ağırlıklı ortalamaları kıyas bilgisidir. Sezonlar arası kart değerleri koşullu ortalamanın örneklerine eklenmez.

## Dört sezonun sonucu

| Sezon | Maç | Oyuncu-maç | En az 5 benzer geçmiş maç | Kapsam |
| --- | ---: | ---: | ---: | ---: |
| 2022–2023 (1 Ocak 2023 ve sonrası) | 684 | 17.344 | 12.240 | %70,6 |
| 2023–2024 | 1.224 | 31.557 | 17.583 | %55,7 |
| 2024–2025 | 1.227 | 31.207 | 17.129 | %54,9 |
| 2025–2026 | 1.221 | 30.834 | 16.505 | %53,5 |
| **Toplam** | **4.356** | **110.942** | **63.457** | **%57,2** |

2022–2023 sezonunun ilk 545 uygun maçından 13.769 oyuncu-maç geçmiş olarak kullanıldı. Bu nedenle o sezonun değerlendirmesi başlarken kullanılabilir geçmiş vardı. Diğer sezonların ilk maçları değerlendirmeye dahildir ve her yeni sezonda oyuncunun eşleştirme geçmişi sıfırdan başlar.

| Depth chart grubu | Oyuncu-maç | En az 5 | 1–4 | Geçerli eşleşme yok | Kapsam |
| --- | ---: | ---: | ---: | ---: | ---: |
| Birinci tercih | 33.453 | 22.777 | 7.886 | 2.790 | %68,1 |
| İkinci tercih | 31.821 | 14.156 | 12.299 | 5.366 | %44,5 |
| Diğer sıralar | 45.551 | 26.498 | 13.327 | 5.726 | %58,2 |
| Depth chart sırası bilinmeyen | 117 | 26 | 55 | 36 | %22,2 |

İkinci tercihlerde, önündeki oyuncu kadrodayken 24.573 kaydın 12.589 tanesinde (%51,2), kadroda yokken 7.248 kaydın 1.567 tanesinde (%21,6) yeterli benzer geçmiş vardı. Bu yüzdeler ilgili kadro koşulunda kaç kez beklenti hesaplanabildiğini gösterir. Koşullar arasında dakika farkının yönünü incelemek için oyuncunun iki gruptaki süre dağılımlarına bakılır.

**Gerçekleşen takım süreleri.** Normal ikinci yarı bir takım için 24 × 5 = 120 oyuncu-dakikadır. 8.712 takım-maçın tamamında adayların H2 hedefleri doluydu. 7.961 toplam tam 120:00, 751 toplam farklıydı. Bunların 741’inde sapma 1–10 saniyeydi. En büyük mutlak fark 4:39 idi. Rol bazında takım-maç başına ortalama süre birinci tercihlerde **56:48**, ikinci tercihlerde **35:21**, diğerlerinde **27:51** idi. Bu değerler tüm gözlenen takım-maçların ham saniyelerinden hesaplandı. Birden fazla pozisyonda oynayanlar takım toplamında yalnız bir kez sayıldı. Raporda gerçekleşen toplam ve 120 dakika kontrolü birlikte görülebilir.

## Saklama ve doğrulama

Yeni R03 yayını ham dosyanın SHA-256 değerini doğrular. Her takım ve çeyreğin kaynak kimliğini, tablo adını ve uygun oyuncu listesinin özet değerini devre girdisine kaydeder. Geçerli H1 sıfırı, çeyrek boyunca oynamayan iki uygun oyuncu için aynı biçimde temsil edilir. Oyuncunun maç sonunda neden oynamadığını belirten metin gelecekteki süreyi ele verebileceği için devre girdisine taşınmaz.

Her çalışmanın ayarları ve kaynak yayını sabittir. PostgreSQL’de `ml.h2_role_analysis_runs` çalışmayı ve yayımlanan raporu, `ml.h2_role_analysis_seasons` sezon sonuçlarını, `ml.h2_role_season_data` oyuncu detaylarını yeniden oluşturmak için gereken sıkıştırılmış sezon kayıtlarını tutar. Yeni ayarla yapılan bir koşu aynı kaynak sürümünü paylaşabilir. Yeni bir R03 sürümüyle çalışıldığında önceki rapor kendi kaynaklarına bağlı kalır. İşçi sezon sonunda ilerlemeyi kaydeder. İptal edilen veya başarısız çalışma Reports listesinde yayınlanmaz.

- **R04 rapor kimliği** `450e8c0c-6f32-42c5-acff-784b67b06e95`
- **Kaynak R03 rapor kimliği** `f5d2baf2-a2cd-4f9e-8e29-47173b6e8f64`
- **Tekrar inceleme.** `GET /api/reports/{id}` sezon ve kapsam sonucunu döndürür. `GET /api/models/h2-minutes/role-analyses/{id}/games/{gameId}/players/{playerId}` geçmişi, grafiğin noktalarını, kartı, beklenen ve gerçekleşen süreyi verir. Tarih kesimi, kaynak içerik ve kontrol toplamları veri okuma sırasında doğrulanır.

Bağımsız hesap 4.901 arşiv dosyasının özet değerini, uygun oyuncuların H1 ve H2 sürelerini ve dört sezonun rol ve kadro gruplarını yayımlanan sonuçlarla karşılaştırdı. 124.711 oyuncu-maçın tamamı eşleşti. 24 Ekim 2023 kontrol maçının tek maç ve dört sezon koşularında girdi ve hedef özetleri eşitti.

İzole PostgreSQL ve HTTP doğrulamasında 379 kontrol, ayrıca 26 R04 kronoloji ve hesap kontrolü geçti. 15 çevrimdışı backend test grubu ve 233 UI testi başarıyla tamamlandı. 28 tarayıcı kontrolü yeni ve eski raporların ayrımını, masaüstü ve mobil görünümü, oyuncu grafiğini, ayarları ve iptal akışını doğruladı.

[Makinece okunabilen rapor ve doğrulama](../verification/h2-r04-rol-analizi-2026-11-14.json) · [R03 kaynak kapsamı](h2-sure-modeli-r03-devre-kayitlari.md) · [Araştırma checklist’i](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md)
