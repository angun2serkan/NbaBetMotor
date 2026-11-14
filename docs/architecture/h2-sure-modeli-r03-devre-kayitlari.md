# R03 · Sürümlü devre kayıtları

**İlk yayının kapsamı.** Aşağıdaki sayılar eski normalize edilmiş çeyrek satırlarını kullanan ilk R03 yayınını belgeler. R04 sırasında kaynak HTML ile karşılaştırıldığında maç boyunca oynamayan uygun yedeklerin çeyrek satırlarının arşive eksik aktarıldığı saptandı. Güncellenen R03 sürümü uygun yedekleri çeyrek listelerinden alır. [Düzeltme ve dört sezonluk sonuçlar](h2-sure-modeli-r04-h1-h2-rol-analizi.md).

14 Kasım 2026 tarihinde dört geçmiş sezonun her uygun maçı için devre girdileri ve gerçekleşen H2 süreleri üretildi. **H2 süre modeli → R03 → Aç** bölümünden tek bir maç seçilebilir veya dört sezon için yeni sürüm hazırlanabilir. **Reports** listesinden kayıt açıldığında sezon özeti, maçlar, aday kadro ve oyuncunun kullandığı kart sürümleri incelenebilir.

| Sezon | Değerlendirme maçı | Oyuncu-maç | İlk yarı 0:00 | Geçerli Q3+Q4 | Değerlendirme döneminde dışlanan maç |
| --- | ---: | ---: | ---: | ---: | ---: |
| 2022–2023 (1 Ocak'tan itibaren) | 684 | 14.268 | 1.215 | 14.268 | 0 |
| 2023–2024 | 1.224 | 26.264 | 2.988 | 26.264 | 6 |
| 2024–2025 | 1.227 | 26.233 | 2.767 | 26.233 | 3 |
| 2025–2026 | 1.221 | 26.454 | 2.558 | 26.454 | 9 |
| Toplam | **4.356** | **93.219** | **9.528** | **93.219** | **18** |

2022–2023’ün değerlendirmeden önceki 545 uygun maçında ayrıca 11.600 oyuncu-maç kaydı hazırlandı. Aynı dönemde bir maç dışlandı. Reports'taki sezon dışlama sayısı bütün kataloğu kapsar. Toplam 4.920 katalog maçının 4.901'i girdi üretimine uygundu. Değerlendirme başlangıcından sonraki 18 dışlamanın 16'sı review, kalan ikisi 4073 ve 4300 numaralı maçlardır. 2026–2027 kapsam dışıdır.

## Devrede bilinen alanlar

- **Aday ve ilk yarı.** Oyuncunun Q1 veya Q2 listesinde yer alması adaylık kanıtıdır. Açık oynamama satırının süresi 0 olarak korunur. Eksik çeyrek, bilinmeyen katılım veya tutarsız süre, boş değer ve kalite gerekçesiyle saklanır. Q1/Q2 box-score'ları, H1 toplamı, fauller, takım ve rakibin devre skorları, skor farkı ve kaynak kimlikleri girdiye dahildir. Geniş kadro tablosunda olup iki listede de bulunmayanlar kapsam detayında gerekçeleriyle görünür. Gerçek değerlendirme döneminde bu durumdaki 58.931 oyuncu-maç kaydının hiçbirinde pozitif Q3/Q4 süresi bulunmadı.
- **Maç öncesi kart.** Aynı maç günündeki tüm maçlarda aynı tarih kesimi uygulanır. Kartlar yalnız önceki kaynak maç günlerindeki uygun gözlemleri içerir. Sezon içi, son 5, son 10 ve son 20 pencere için geçmiş H1/H2, istatistikler ve örnek sayıları saklanır. Önceki sezon sabit kartına varsa yayın ve oyuncu kimliğiyle bağlanılır. Sezon başlangıcında oyuncu için önceki veri yoksa bu durum açıkça kaydedilir.
- **İlk sezon ve dışlamalar.** 2022–2023’te günlük yayın bulunmadığı için ortak kart hesaplayıcısı aynı sezonun önceki uygun ham gözlemlerini kullanır. Diğer sezonlarda yayın üyeliği, oyuncu, tarih kesimi, pencereler ve önceki sezon bağı denetlenir. Tarihsel yayın bugünkü dışlama listesinde yer alan bir maçı içeriyorsa etkilenen oyuncunun sonraki kartı uygun geçmişten hesaplanır. 93.219 kaydın 76.040'ı tarihsel günlük kart, 16.050'si uygun önceki maçlardan hesaplama, 953'ü yalnız önceki sezon kartı ve 176'sı önceki gözlemi olmayan ilk görünümdür.
- **Depth chart.** Kullanıcının sezon genelini değerlendirerek düzenlediği pozisyon ve sıralar sisteme doğrudan girer. Maç arşivinde iki takımın düzeni, kaynak sürümü, taban sürümü ve varsa manuel düzen revizyonu bulunur. Bir oyuncunun birden fazla pozisyondaki sıraları korunur. Değerlendirme dönemindeki tüm adaylar en az bir pozisyona eşleşti. Sezon geneli sıralama kullanımı, tarihsel çalışmanın belgelenmiş varsayımıdır. Canlı akışta tahmin anında geçerli sürüm kullanılacaktır.
- **Hedef.** Girdi kayıtları kalıcılaştıktan sonra ayrı aşama yalnız adayların Q3 ve Q4 sürelerini ve kaynaklarını okur. Gerçekleşen H2, normal sürede Q3+Q4 saniyesidir. Model eğitimi, süre tahmini ve performans karşılaştırması sonraki adımlardadır.

## Saklama ve tekrar üretim

Migration `20261114163318_AddH2HalftimeSnapshots` dört tablo ekledi. `ml.h2_snapshot_runs` kalıcı istek, kapsam, ilerleme ve raporu tutar. `ml.h2_snapshot_games` maçların kapsam nedenini ve kullanılan girdi/hedef sürümlerini bağlar. İçerik adresli `ml.h2_snapshot_inputs` ve `ml.h2_snapshot_targets` aynı içeriği farklı çalışmalarda paylaşır. Kaynak düzeltmesi veya depth chart düzenlemesi sonrasında yeni çalışma başlatılabilir. Eski çalışma üzerinden görüntülenen değerler arşivden okunur.

Girdi üretimi PostgreSQL üzerinde tutarlı bir kaynak görünümünden çalışır. İşçi oturum kilidiyle aynı anda tek çalışmayı yürütür. Aynı istek anahtarıyla yeniden gönderim aynı çalışmayı döndürür. İptal veya kesinti tamamlanmamış sonucu Reports'ta yayımlamaz. Sunucu yeniden başlarsa işçi kalıcılaşan aşamadan devam eder. Girdi aşamasının ortasında kesilirse o aşama yeniden üretilir. Geçmiş H2 verileri önceki maçın kartında yer alabilir. Güncel maça ait H2 değerleri yalnız hedef belgesindedir.

## Gerçek arşiv ve doğrulama

| Çalışma | Reports kimliği | Sonuç |
| --- | --- | --- |
| 24 Ekim 2023 Lakers–Nuggets, maç 1231 | `46df08f9-9109-49a2-a0fe-48302a9ce8e4` | 24 aday, 5 ilk yarı sıfırı, 24 hedef. Tek maç ve toplu koşudaki girdi/hedef hash'leri birebir aynı. |
| Dört sezon | `3824c1a0-4156-4017-9cb3-a105efcac6b7` | Sezonların tamamı, sezon bazında girdi/hedef manifestleri ve dışlama gerekçeleri hazır. |

İzole PostgreSQL ve HTTP testinde 286 kontrol, UI testinde 230 kontrol geçti. Sunucu ve UI derlemeleri tamamlandı. Regresyonlar Q3 değişiminde yalnız hedefin, manuel depth sırası değişiminde yalnız yeni devre girdisinin değişmesini, aynı isteğin tekrarını, iptali, hedef yazma hatasında girdi arşivinin korunmasını ve kapanmış raporun sabit kalmasını doğruladı. Gerçek dışlama denetiminde iki maçın toplam 71 oyuncusunun maç öncesi kartları korundu, ertesi günün uygun geçmişi birer gözlem azaldı. Tarayıcıda 14 sentetik ve 17 gerçek veri kontrolü geçti. Mobil görünüm, Reports'tan oyuncuya geçiş, H1 sıfırı, devre ve gerçekleşen süre gösterimi ile tarihsel kart bağlantısı denetlendi.

Son kodla, salt okunur bir veritabanı oturumunda 4.901 maç girdisinin içerik hash’i doğrulandı. Eğitim geçmişi dahil 104.819 kart tekrar okundu veya uygun geçmişten yeniden hesaplandı. Serileştirilen kartların tamamı arşivdeki oyuncu kartıyla birebir eşleşti.

Sıradaki araştırma R04'tür. Oyuncunun normal H1/H2 süreleri, süre dağılımı ve bu ölçümlerin kaç geçmiş maça dayandığı bu arşiv üzerinden değerlendirilecektir.

[Makinece okunabilen kapsam, sürüm ve test sonuçları](../verification/h2-r03-devre-kayitlari-2026-11-14.json)
