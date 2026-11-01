# Tarihsel oyuncu veri seti: bir aylık ölçek ölçümü

Tarih: 1 Kasım 2026

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 19. görevinin geliştirme mantığını ve ölçüm sonuçlarını tutar. [Haftalık pilotun](tarihsel-oyuncu-veri-seti-haftalik-pilot.md) hesaplama, frozen kaynak, kalite ve decimal/null eşitliği kuralları korunur. Model eğitimi, gerçek sezon üretimi ve üretim optimizasyonu bu ölçüme dahil değildir.

## 1. Karşılaştırma tasarımı

Ocak 2024'ün 31 maç günü, haftadan önceki 40 günlük geçmiş ve ay sonrasındaki bir sentinel maç aynı sentetik canonical/annual tabandan hazırlanır. Aynı aylık kaynak üzerinde dört ayrı koşul çalıştırılır:

1. Mevcut günlük yol — ilk 7 gün.
2. Ortak kaynaklı tarihsel yol — ilk 7 gün.
3. Ortak kaynaklı tarihsel yol — 31 gün.
4. Mevcut günlük yol — 31 gün.

Koşullar paralel çalıştırılmaz. Her biri aynı sentetik tabanın ayrı PostgreSQL kopyasında ve **yeni .NET sürecinde** çalışır. Böylece önceki koşulun tuttuğu nesneler, GC geçmişi ve process yüksek bellek noktası sonraki koşula taşınmaz. OS/PostgreSQL cache sıfırlaması yapılmadığı için bu, çok tekrarlı istatistiksel bir benchmark değildir.

Kontrollü 7 günlük ölçüm, aylık karşılaştırmanın esas haftalık bazıdır: ikisi de aynı aylık ham kaynak kataloğunu kullanır. 18. adımın JSON kanıtı değiştirilmez; daha küçük kaynak kataloğu ve farklı test akışıyla alınan tarihsel sonuç olarak ayrıca karşılaştırılır. Oradaki ölçümde bellek sayacı bulunmadığından sonradan RAM değeri üretilmez.

## 2. Bellek ölçümünün sınırı

Legacy yol günleri sırayla capture → üretim/yayın olarak işler; benchmark kodu bütün ayın snapshot'larını veya tam günlük sonuçlarını bir listede tutmaz. Shared yol gerçek ortak kaynak/timeline üretimini kullanır. Üretim tamamlandıktan sonra sonuçlar sınırlı partilerle okunup normalize edilmiş hash'lere dönüştürülür; eşitlik için yüzlerce tam payload bellekte biriktirilmez.

Ayrı aşamalarda şu değerler kaydedilir:

- Duvar saati süresi ve EF istemci komutları.
- `GC.GetTotalAllocatedBytes` farkı ve Gen0/1/2 koleksiyon adetleri.
- Başlangıç/bitiş ve 50 ms örneklenen yönetilen heap/RSS yüksek değerleri.
- Platform destekliyorsa süreç ömrü boyunca gözlenen OS peak working set.

Allocation, canlı heap ve RSS aynı kavram değildir. Allocation toplam tahsis hacmidir; bellekte aynı anda kalan miktar değildir. Örneklenen yüksek değerler gerçek tepenin alt sınırı olabilir. Süreç ömrü yüksek değeri runtime başlangıcı ve denetim/okuma işlerini de içerebilir; faza ait RSS gibi sunulmaz. PostgreSQL sunucusunun belleği veya ağ paket byte'ları ölçülmüş sayılmaz. Zorlanmış GC yapılmaz; ölçüm aracının küçük maliyeti iki yolda da vardır.

## 3. Doğruluk ve saklama ölçümleri

Her koşul gerçek mevcut servisleri kullanır. Sonuçlar aynı canonical oyuncu/kesim, sabit annual yayın, profil ve kaynak bağlarıyla karşılaştırılır. Ortak model sözleşmesinin 4 pencere × H1/H2 metrikleri, oranları, isabet dengelemesi, destekleri, yakın maç üyelikleri, durum/kalite, rol, recency, takım dönemleri ve uyarıları canonical decimal gösterimiyle hash'lenir. Raw prefix ve review dışlama kanıtları da ayrı eşleştirilir.

31 günlük sonucun ilk 7 günü, aynı kaynağın 7 günlük koşuluyla eşleşmelidir. Farklı semantic dataset kapsamının operasyonel kimlik/hash'leri, aynı oyuncu-gün istatistiğiymiş gibi karşılaştırılmaz. Tam legacy JSON'daki sınırsız sezon maç listeleri ve türetilmiş farkların bounded modeldeki anlamı haftalık pilotta olduğu gibi açıklanır.

Satır ve byte artışları bütün 22 ML tablosunda ortak seed durumuna göre alınır. `pg_total_relation_size` heap/index/TOAST tahsisidir; JSON metin boyutu veya ağ aktarımı değildir. SELECT/write sayaçları EF command başlangıcıdır, sunucu içindeki trigger/SQL statement/gerçek disk I/O sayısı değildir.

## 4. İzolasyon ve tekrar çalıştırma

Çalıştırıcı, gerçek veritabanından yalnız şema/migration metadata'sı ve koruma fingerprint'lerini okur. Sentetik ortak taban ve dört koşul yalnız sahipliği doğrulanan geçici DB ailesinde oluşturulur. Herhangi bir hata halinde bu DB'ler ve geçici dosyalar temizlenir. Başarılı JSON kanıtı ancak doğruluk, veri koruma ve temizleme birlikte geçince atomik olarak güncellenir.

Kod ve yeniden çalıştırma:

- [HistoricalMonthlyScaleVerification.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalMonthlyScaleVerification.cs): setup/worker modları, streaming üretim, gerçek servisler ve ortak sözleşme hash'leri. Aynı dosyadaki küçük internal wrapper'lar haftalık pilotun provider/storage/canonical hash yardımcılarını yeniden kullanır.
- [HistoricalMonthlyScaleMeasurements.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalMonthlyScaleMeasurements.cs): 50 ms heap/RSS örnekleri, tahsis ve GC sayaçları.
- [HistoricalWeeklyPilotFixture.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWeeklyPilotFixture.cs): varsayılanı 7 olarak korunan 7/31 günlük sentetik kaynak seçeneği.
- [run_historical_monthly_scale.py](../../tests/NbaBetMotor.Scraping.Verification/run_historical_monthly_scale.py): dört taze worker, kapsam/parity doğrulaması, kaynak koruma/temizleme ve atomik rapor.
- [historical-monthly-scale.json](../verification/historical-monthly-scale.json): ölçümlerin ve hash kanıtlarının tam makine raporu.

Server dizininden:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
python3 tests/NbaBetMotor.Scraping.Verification/run_historical_monthly_scale.py --worker-timeout-seconds 600
```

C# girişleri `--historical-monthly-scale-setup` ve `--historical-monthly-scale-worker legacy|shared 7|31` olur. Bunlar yalnız runner'ın sahip olduğu `nba_scrape_workflow_test_monthly_...` DB ailesini kabul eder. Fixture ve ara rapor dosyaları özel geçici dizinde tutulur; bağlantı bilgileri rapora veya komut satırına yazılmaz.

## 5. Ölçek yorumu ve sonraki görev

Bu ölçüm zaman eksenindeki 7 → 31 gün büyümesini aynı oyuncu evreninde inceler. Gerçek bir NBA sezonunun oyuncu sayısı, veri yoğunluğu, kalite sorunları ve kaynağı farklı olabilir. Tam sezon için kesin süre/RAM taahhüdü bu fixture'dan çıkarılmaz. Kullanıcının seçtiği gerçek kapsamın kaynak/gün/oyuncu-gün sayıları ve ölçülen birim maliyetler birlikte değerlendirilmelidir.

Gerekli optimizasyon varsa bu belgede gerekçesi ve ayrı küçük görev olarak yazılır; 19. adım içinde hesap matematiği veya veri sözleşmesi değiştirilmez. Kullanıcının UI'dan gerçek tam sezon pilotu 20. görevde kalır.

## 6. Ölçülen sonuçlar

1 Kasım 2026'da **35.410 C# kontrolü** geçti: 7 günlük iki koşulda 179'ar, 31 günlük iki koşulda **803'er oyuncu-gün** üretildi. İki yolun bütün ortak sonuç ve raw prefix hash'leri eşleşti. Her yolun 31 günlük sonucundaki ilk hafta, kendi 7 günlük kontrolüyle aynı kaldı. Rapor, dört farklı worker PID'sini ve aynı sentetik seed digest'ini taşır.

Ortam .NET SDK 8.0.406 / runtime 8.0.13, PostgreSQL 18.1, ARM64 Darwin ve 8 mantıksal işlemcidir. Mevcut haftalık pilotla aynı `bin/Debug/net8.0` doğrulama derlemesi kullanılır; Release dağıtım kapasitesi ölçülmüş sayılmaz. Dört koşulun kaynak kataloğu **72 maç**, canonical oyuncu sayısı **27**, sabit annual kart sayısı **24** olur. Aylık oyuncu evreni ilk üç gün 25, kalan 28 gün 26 kişidir. Dışlanan iki review ve 3 Şubat sentinel maçı zaman sınırı testinde korunur.

### 6.1 Üretim ve saklama

Süre, kaynak capture + hesap/saklama + yayın aşamasının tamamıdır. Kurulum, clone fingerprint, sonuç okuma, semantic hash ve raw prefix denetimleri bu üretim fazına dahil değildir. Küçük tamamlanma kontrolleri ve aynı instrumentation maliyeti dahil kalır.

| Ölçüm | Günlük / 7 gün | Tarihsel / 7 gün | Günlük / 31 gün | Tarihsel / 31 gün |
| --- | ---: | ---: | ---: | ---: |
| Oyuncu-gün | 179 | 179 | 803 | 803 |
| Üretim süresi | 14,770 sn | 7,325 sn | **62,335 sn** | **16,615 sn** |
| EF komutu | 4.372 | 247 | **19.588** | **692** |
| SELECT / write komutu | 3.396 / 976 | 187 / 56 | 15.204 / 4.384 | 488 / 200 |
| Yeni raw oyuncu-maç satırı | 6.966 | 1.710 | **39.882** | **1.710** |
| Yeni toplam ML satırı | 7.533 | 4.121 | **42.417** | **12.257** |
| Raw input/provenance JSON | 37,147 MiB | 9,120 MiB | **212,689 MiB** | **9,120 MiB** |
| Fiziksel relation artışı | 21,617 MiB | 8,117 MiB | **114,281 MiB** | **22,523 MiB** |
| SQL komut metni | 2,556 MiB | 13,076 MiB | **13,296 MiB** | **57,257 MiB** |

Tarihsel üretimin komut sayısında 4 adet transaction/control komutu da vardır; SELECT/write toplamına eklenir. Yalnız komut sayısından ağ byte'ı çıkarılmaz: tipli satır yazımının ürettiği SQL metni bu ölçümde daha büyüktür. PostgreSQL heap/index/TOAST artışı ise daha küçüktür. Bunlar farklı sayaçlardır.

Aylık tarihsel sonuç **803 oyuncu-gün + 3.212 pencere + 6.424 yarı + 31 hazır gün** içerir. Kaynak snapshot'ı, 1.710 ham gözlem ve 72 frozen maç kataloğu bir kez saklanır. Legacy yol 31 prefix snapshot ve 803 tam günlük sonuç JSON'u saklar; toplam günlük sonuç payload'ı **143.096.793 byte** olur. Tarihsel tarafta bu tam günlük JSON kolonu kopyalanmaz.

### 6.2 Bellek ve tahsis

| Üretim fazı | Günlük / 7 gün | Tarihsel / 7 gün | Günlük / 31 gün | Tarihsel / 31 gün |
| --- | ---: | ---: | ---: | ---: |
| Toplam tahsis | 7,043 GiB | 2,418 GiB | **37,721 GiB** | **6,428 GiB** |
| Örneklenen canlı heap yüksek değeri | 151,778 MiB | 181,893 MiB | **194,474 MiB** | **195,665 MiB** |
| Örneklenen RSS yüksek değeri | 247,703 MiB | 323,734 MiB | **271,688 MiB** | **354,641 MiB** |
| Gen0 / Gen1 / Gen2 GC | 865 / 132 / 75 | 314 / 76 / 39 | 4.671 / 710 / 352 | 800 / 211 / 101 |
| Örnek adedi | 297 | 148 | 1.248 | 334 |

**Daha az toplam tahsis, daha düşük RSS anlamına gelmedi.** Aylık tarihsel yol toplam tahsisi ve GC sayısını azaltırken, gözlenen RSS yüksek değeri günlük yoldan yaklaşık %30,5 büyüktür. Canlı heap yüksek değerleri birbirine yakındır. Bunun source/timeline, EF/provider nesneleri, buffer/pool, native/runtime veya SQL parametrelerinden hangi ölçüde kaynaklandığı bu koşuda ayrıştırılmadı; kesin neden iddia edilmez.

Bütün koşullarda RSS okuma hatası **0**, örnek aralığı **50 ms** oldu. Bu platformda OS süreç-ömrü peak working set bilgisi desteklenmediği için raporda **null** kaldı; sıfır RAM gibi yorumlanmaz. Yukarıdaki RSS, çalışan örnekleme sayacının yüksek değeridir. Rakamlar tam anlık tepe veya PostgreSQL sunucu belleği değildir.

### 6.3 Sonuç okuma ve hash denetimi

| Aşama | Günlük / 7 gün | Tarihsel / 7 gün | Günlük / 31 gün | Tarihsel / 31 gün |
| --- | ---: | ---: | ---: | ---: |
| Okuma + ortak semantic hash | 2,150 sn | 0,815 sn | **9,508 sn** | **3,524 sn** |
| EF komutu | 179 | 11 | **803** | **53** |

Bu süreler yalnız API yanıtı süresi değildir; iki tarafta da aynı ortak değerlerin normalize edilip SHA-256 hesaplanmasını içerir. Legacy tam günlük kaydı tek tek, tarihsel yol en fazla 100 kayıtlık bounded model partilerini okur. Aylık tarihsel okuma 9 parti, 44 SELECT ve 9 salt okunur transaction komutu kullanır.

## 7. Kontrollü haftadan aya büyüme

Oyuncu-gün yükü **4,486 kat** büyüdü. Aşağıdaki oranlar yeni kontrollü 7 ve 31 günlük koşullara aittir:

| Büyüme oranı | Günlük yol | Tarihsel yol |
| --- | ---: | ---: |
| Üretim süresi | 4,220× | **2,268×** |
| EF komutu | 4,480× | **2,802×** |
| Fiziksel saklama artışı | 5,287× | **2,775×** |
| Raw JSON byte | 5,726× | **1,000×** |
| Toplam tahsis | 5,356× | **2,658×** |
| Örneklenen heap yüksek değeri | 1,281× | **1,076×** |
| Örneklenen RSS yüksek değeri | 1,097× | **1,095×** |

Aynı 72 maçlık ham kaynak iki tarihsel koşulda da bir kez hazırlandığından kaynak maliyeti gün sayısıyla çoğalmadı. Bu sabit maliyet aylık kapsamda amorti olur. Bu fixture'da tarihsel yolun süre/komut/disk büyümesi oyuncu-gün büyümesinden küçük; RSS büyümesi de gün sayısıyla aynı oranda değil. Bunlar tek koşunun gözlemleridir; bellek kaçağı olmadığı veya bütün oyuncu/sezon büyüklüklerinde aynı sınırın korunacağı sonucu çıkarılmaz.

18. adımın arşivinde üretim 10,875 / 4,103 sn ve disk artışı 21,578 / 6,828 MiB idi. Yeni kontrollü haftada 14,770 / 7,325 sn ve 21,617 / 8,117 MiB ölçüldü. Arşiv 48 maçlık kaynak ve farklı test nesnesi tutma davranışı kullanıyordu; yeni ölçüm 72 maçlık kaynak, taze süreç ve bellek örneklemesi kullanır. Fark doğrudan üretim regresyonu veya iyileşmesi olarak sunulmaz. Arşivde olmayan RAM değerleri sonradan doldurulmadı ve eski JSON değiştirilmedi.

### 7.1 Tam sezon için kullanılabilecek sınır

Sonuç satırları için yapısal bütçe kesindir: **D maç günü + 13 × N oyuncu-gün** (her oyuncu-günde 1 durum + 4 pencere + 8 yarı). Bu ay `31 + 13 × 803 = 10.470` typed sonuç satırı ölçüldü. Ortak kaynak ve operasyon satırları buna ayrıca eklenir; kaynak yeniden kullanılıyorsa ikinci kez raw kopya oluşturulmaz.

Gerçek tam sezonun `D`, `N` ve ham gözlem sayıları UI kapsam önizlemesinden alınmalıdır. Bu ölçümdeki birim süre/disk değerleri sabit source/başlangıç maliyetini de içerir; onları gerçek sezonun daha büyük oyuncu evreniyle çarpmak güvenilir kapasite taahhüdü vermez. 50 ms örnekleme de anlık bellek için kesin üst sınır sağlamaz. 20. görevde gerçek kapsamın sonuç sayıları ve kaynak/ref bağları doğrulanacaktır.

## 8. Ayrı küçük optimizasyon işi

- [ ] **Tarihsel tipli üretimin RSS ve SQL parametre profili:** Aynı kontrollü fixture'da source yükleme, timeline/projeksiyon ve tipli yazım fazlarını ayrıştırarak tahsis/heap/RSS farkının baskın sahibini belirle. Buffer/pool/native alanı ile yönetilen nesneleri ayır. Profil kanıtına göre sınırlı batch/parametre/serileştirme iyileştirmesini ayrı bir uygulama olarak değerlendir.

Kabul ölçütü: frozen girdiler, tam decimal/null eşitliği, gün atomikliği, owner/retry/manifest korumaları değişmeden; aynı koşullarda RSS, süre, tahsis ve SQL metni tekrar ölçülür. Bu adımda neden profili alınmadığı için belirli bir bileşen suçlanmaz ve production optimizasyonu yapılmaz. 19. görev ölçüm teslimidir; bu takip işi 20. görevin yerine tamamlandı sayılmaz.

## 9. Doğrulama ve veri koruma

Raporun eşitlik kapısı iki kapsamın legacy/shared row digest'lerini, raw prefix digest'lerini ve exact annual/profil kimlik/hash/sürümlerini eşleştirdi. Ayın ilk haftası iki yolda da kendi kontrollü haftasıyla aynı kaldı. Dört worker farklı PID ile çalıştı: **5550, 5672, 5808, 5931**. Tek tek üretilen/durum ve şekil kontrollerinin toplamı **35.410** oldu; bu model tahmin başarısı değildir.

Gerçek **32 NBA + 22 ML tablosunun bütün satır fingerprint'leri**, migration geçmişi, şema envanteri ve **14 view tanımı** aynı kaldı. Kaynak digest'i önce/sonra `b97e760185f60efebb58fedc45cc92a7de5188bbb8c942a0d2b750632140a6ce` oldu. Ortak taban ve dört clone olmak üzere **5 geçici DB** ile ara dosyalar kaldırıldı; `noOwnedDatabaseRemains=true`. Gerçek sezon üretimi veya cron başlatılmadı.

Son solution build **0 uyarı / 0 hata**; EF kontrolü **bekleyen model değişikliği yok** sonucunu verdi. Aylık ölçüm bitince mevcut genel backend/API paketi ayrı çalıştırıldı ve geçti: parser/workflow/API, 97 saf kart, 478 timeline, 77 annual, 103 daily generation, persistence/source/storage/queue/runtime/iki-host worker, publication, 2.213 model okuma, 243 read API ve 140 production API grupları dahil. Gerçek API entry-point health/Swagger doğrulandı; genel paketin geçici DB'leri temizlendi ve gerçek günlük durum sayısı **0** kaldı.

```sh
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Ortak fixture'a 31 günlük seçenek eklendiği için varsayılan haftalık pilot ayrıca geçici çıktı yolu ile tekrar çalıştırıldı: **17.241 kontrol, 48 maçlık kaynak ve 179 oyuncu-gün** geçti. Legacy/shared raw satır farkları **6.966 / 1.110** olarak korundu. Bu tekrarın JSON'u ve test DB'leri temizlendi; 18. adımın arşiv JSON'unun SHA-256'sı önce/sonra aynı kaldı. Bu regresyon tekrarının süreleri yeni aylık ölçüm tablosuna katılmadı.

Yerel Markdown bağlantıları, kanıt kapıları ve whitespace kontrolü tamamlandı. UI kaynakları ve production kodu/migration değiştirilmedi; UI paketi yeniden çalıştırılmadı. 19. görevin ölçüm kabul ölçütleri geçti; sıradaki 20. görev kullanıcı tarafından UI'dan başlatılacak gerçek tam sezon pilotunun doğrulanmasıdır.
