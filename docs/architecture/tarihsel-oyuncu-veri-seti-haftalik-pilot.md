# Tarihsel oyuncu veri seti: bir haftalık izole eşitlik ve performans pilotu

Tarih: 1 Kasım 2026

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 18. görevinin uygulama mantığını ve ölçüm sonuçlarını tutar. Pilot, mevcut günlük üretim ile ortak frozen kaynak kullanan tarihsel üretimi aynı sentetik girdiler üzerinde karşılaştırır. Model eğitimi, tahmin başarı ölçümü, cron veya gerçek sezon üretimi yapılmaz.

## 1. Amaç ve kabul ölçütü

Bir haftalık maç günü kapsamı için şu sorular doğrulanır:

- Aynı oyuncu/gün ve önceki sabit yayınla iki yol aynı kayıtlı istatistikleri üretiyor mu?
- H1/H2, sezon ve 5/10/20 pencerelerindeki decimal/null değerler ile destek, rol, isabet dengelemesi ve kalite açıklamaları korunuyor mu?
- Aynı isteğin tekrarı yeni sonuç satırı oluşturuyor mu?
- Birkaç tam gün kaydedildikten sonra kesilen iş aynı frozen girdilerle devam edip kesintisiz sonuçla eşleşiyor mu?
- Hazır günlerin kimlik/hash/zamanları korunuyor mu?
- Süre, istemci komut sayısı, saklanan satır ve byte ölçümleri hangi aşamalara ait?

Kabul, yaklaşık veya toleranslı sayısal eşitlik değildir. Karşılaştırılabilen kayıt alanları decimal/null olarak birebir eşleşmelidir. Ölçüm için bir hızlanma eşiği konulmaz; küçük sentetik pilotta görülen sonuç raporlanır. Tam sezon süresi bu haftadan çarpılarak tahmin edilmez.

## 2. İzolasyon ve ortak girdiler

Çalıştırıcı, yerel uygulama veritabanından yalnız şema/migration metadata'sı ve koruma fingerprint'lerini okur. Sentetik veri yalnız benzersiz isimli geçici test veritabanına yazılır. Gerçek NBA/ML satırları pilot veritabanlarına kopyalanmaz.

Sentetik ortak taban hazırlandıktan sonra üç ayrı kopya kullanılır:

1. Mevcut günlük yol: her günün tam prefix snapshot'ı ve günlük üretim/yayın akışı.
2. Kesintisiz tarihsel yol: ortak sezon kaynağı, kalıcı kuyruk, kronolojik hesap, atomik yayın ve model okuma.
3. Kesintili tarihsel yol: aynı kapsam, tamamlanmış günlerden sonra kontrollü kesinti ve frozen retry.

Ayrı kopyalar gerekir: aynı source/reference/profile/tarih kapsamı bir veritabanında tek semantic dataset kimliğine sahiptir. İkinci bir asıl iş yaratmak için bu üretim kuralı gevşetilmez. Kopyalar aynı sentetik canonical girdiler ve annual yayından başlar; kurulum/kopyalama maliyeti üretim aşamasının süresi gibi sunulmaz.

Fixture'da haftadan önce uzun geçmiş; DNP/unknown katılım, eksik alan/gerçek sıfır, kesirli dakika, review dışlaması, takım değişimi, eksik kişisel annual, dormant ve gelecekte ilk görünen oyuncular bulunur. Sabit sezon kartları mevcut üretim servisiyle hazırlanır. Sezon/katalog onayı sentetik test manifest'iyle verilir; gerçek saklanmış HTML/kapanış performansı ölçülmez.

## 3. Eşitliğin sınırı

İki farklı saklama biçiminin otomatik üretilen tüm satır kimliklerinin veya snapshot bağımlılık hash'lerinin aynı olması beklenmez. Eşitlik, modelin okuyacağı ortak sayısal ve açıklayıcı sözleşmede değerlendirilir. Source/ref/profile bağlarının kendi iç tutarlılığı ayrıca doğrulanır.

Tarihsel model sözleşmesi tam `DailyStateResult` JSON'unu kopyalamaz. Günlük yolun türetilmiş pencere farkları ve sezon boyunca büyüyen maç ID listeleri bu sözleşmede ayrıca saklanmaz. Yakın pencerelerin sınırlı üyelik listeleri, dört pencerenin istatistik/destek/tarihleri, rol/atış oranları ve uyarılar karşılaştırılır. Bu farklar gizlenerek bütün JSON'lar aynıymış gibi raporlanmaz.

## 4. Ölçüm ilkeleri

Kaynak hazırlığı, hesaplama/saklama/yayın ve okuma aşamalarının kapsamları raporda belirtilir. SQL istemci komut sayısı, sunucudaki trigger veya execution plan içindeki bütün işlemlerin sayısı değildir. Persist edilmiş satır sayıları ve PostgreSQL saklama byte'ları gerçek tablolar üzerinden alınır; JSON byte sayıları UTF-8 serileştirme boyutudur, ağ aktarımı veya WAL byte'ı olarak adlandırılmaz.

Veri tabanı sayfa/index/TOAST tahsisi küçük fixture'larda sonucu etkileyebilir. Aynı makinedeki tek pilotun sırası, cache/JIT ve transaction maliyetleri süreleri etkiler. Sonuçlar üretim SLA'sı, tam sezon kapasite sonucu veya model başarısı değildir. Bir aylık ölçek ölçümü 19. görevde ayrı yapılacaktır.

## 5. Çalıştırma ve doğrulama sonuçları

Uygulama dosyaları:

- [HistoricalWeeklyPilotFixture.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWeeklyPilotFixture.cs): sentetik canonical girdi, gerçek annual kart üretimi, ortak katalog ve günlük prefix istekleri.
- [HistoricalWeeklyPilotVerification.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWeeklyPilotVerification.cs): üç izole yol, gerçek servis çağrıları, tekrar/kurtarma ve ölçüm akışı.
- [HistoricalWeeklyPilotParity.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWeeklyPilotParity.cs): raw prefix ve ortak model sözleşmesinde tam decimal/null karşılaştırması.
- [HistoricalWeeklyPilotMeasurements.cs](../../tests/NbaBetMotor.Scraping.Verification/HistoricalWeeklyPilotMeasurements.cs): Stopwatch aşamaları ve EF komut sayaçları.
- [run_historical_weekly_pilot.py](../../tests/NbaBetMotor.Scraping.Verification/run_historical_weekly_pilot.py): güvenli geçici DB ailesi, gerçek kaynak koruması, temizleme ve atomik JSON raporu.

Server dizininden:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
python3 tests/NbaBetMotor.Scraping.Verification/run_historical_weekly_pilot.py --timeout-seconds 600
```

Özel C# modu `--historical-weekly-pilot-only` olur; yalnız runner'ın ürettiği `nba_scrape_workflow_test_weekly_...` adlı veritabanını kabul eder. Varsayılan backend paketine performans denemesi otomatik eklenmez. Diğer API/parser/storage kontrolleri mevcut genel çalıştırıcıyla ayrıca doğrulanır.

Makine raporu yalnız pilot, kaynak koruması ve temizleme birlikte başarılı olduğunda atomik olarak güncellenir. Bağlantı bilgileri, parola ve raw kaynak içeriği rapora yazılmaz. Başarılı çalışmanın tam kanıtı: [historical-weekly-pilot.json](../verification/historical-weekly-pilot.json).

### 5.1 Ortam ve veri kapsamı

1 Kasım 2026'da son kodla **17.241 izole kontrol** geçti. Ortam: .NET SDK 8.0.406 / runtime 8.0.13, PostgreSQL 18.1 Homebrew, ARM64 macOS/Darwin ve 8 mantıksal işlemci. Tek başarılı ölçüm turu legacy → shared → recovery sırasındadır; cache/JIT için sıfırlama veya istatistiksel tekrar yapılmadı.

| Alan | Değer |
| --- | --- |
| Hedef sezon / pilot kesimleri | 2023–24 / **1–7 Ocak 2024**, 7 maç günü |
| Kaynak katalog | 40 geçmiş + 7 pilot + 1 sonraki sentinel maç = **48 maç**, **2 review dışlaması** |
| Oyuncular | **27 canonical oyuncu**, önceki sezondan **24 yayımlanmış annual kart** |
| Kesim başına oyuncu | **25 / 25 / 25 / 26 / 26 / 26 / 26**; toplam **179 oyuncu-gün** |
| Saklanan pencere / yarı | **716 pencere**, **1.432 H1/H2 satırı** |
| Kurulum ve üç DB kopyası | **5.940,115 ms**; aşağıdaki üretim sürelerine dahil değil |

Legacy yolu gerçek `CaptureAsync` ve `DailyStateGenerationService.GenerateAsync(Publish=true)` kullanır. Shared yolu gerçek source capture, frozen enqueue, `HistoricalDatasetJobProcessor`, atomik yayın ve `IHistoricalModelReader` kullanır. HTTP taşıma, gerçek katalog HTML doğrulaması veya live scraping bu ölçüme dahil değildir. Test manifest'i yalnız kaynak katalog/onay kanıtını sağlar; sayısal üretim, okuma ve saklama gerçek servislerdir.

### 5.2 Süre ve istemci komutları

| Aşama | Mevcut günlük yol | Ortak kaynaklı tarihsel yol | EF komutu: günlük / tarihsel |
| --- | ---: | ---: | ---: |
| Frozen girdi hazırlığı | 4.072,527 ms — 7 prefix capture | 636,882 ms — 1 sezon capture | 129 / 29 |
| Hesap, kalıcı sonuç ve yayın | 6.802,567 ms — 7 günlük üretim/yayın | 3.465,741 ms — kuyruk, kronolojik üretim/yayın | 4.243 / 221 |
| **Üretim toplamı** | **10.875,094 ms** | **4.102,623 ms** | **4.372 / 250** |
| 179 sonucun okunması | 1.132,603 ms — tam günlük payload | 119,389 ms — 100+79 model kaydı | 179 / 11 |
| Aynı isteğin tekrarı | 5.975,567 ms | 377,963 ms | 824 / 46 |

Üretim toplamı ilk iki satırın toplamıdır; model okuma, tekrar, kurulum ve eşitlik karşılaştırması dahil edilmez. Aşamalarda servislerin ve testteki tamamlanma/durum okumalarının EF komutları sayılır. Model okumanın 11 komutu 9 SELECT ve 2 salt okunur transaction komutudur. Legacy okuma 179 tekil kayıt sorgusuyla daha geniş günlük payload'ı taşır; shared okuma bounded model sözleşmesidir. Bu payload farkı gizlenerek aynı HTTP yanıt boyutu karşılaştırılmış gibi sunulmaz.

Komut sayısı azalmasına karşın üretimdeki **SQL metni UTF-8 byte toplamı** günlük yolda **2.679.884**, shared yolda **13.572.964** oldu. Geniş tipli insert komutları daha büyük SQL metni oluşturur. Bu sayaç parametre değerlerini veya protokol paketlerini içermez; dolayısıyla ağ aktarımı daha azdır iddiası yapılmaz. Aylık ölçümde komut/payload, bellek ve saklama büyümesi birlikte değerlendirilmelidir.

### 5.3 Gerçek satır ve saklama farkı

Aşağıdaki farklar iki yolun aynı annual/canonical seed durumuna göre **22 ML tablosunun tamamındaki** üretim artışıdır. Replay öncesi kaydedilir; replay'in değiştirmediği ayrıca fingerprint ile doğrulanır.

| Ölçüm | Mevcut günlük yol | Ortak kaynaklı tarihsel yol |
| --- | ---: | ---: |
| Yeni raw snapshot | **7** | **1** |
| Yeni raw oyuncu-maç satırı | **6.966** | **1.110** |
| Raw input/provenance JSON UTF-8 byte | **38.950.813** | **6.206.758** |
| Yeni sonuç | 179 günlük durum JSON'u | 179 oyuncu-gün + 716 pencere + 1.432 yarı |
| Tam günlük sonuç JSON byte | **31.793.737** | **0** — typed sonuçlarda saklanmaz |
| Toplam yeni ML satırı | **7.533** | **3.497** |
| Tüm yeni satırların `to_jsonb` metin byte farkı | **73.350.033** | **21.937.758** |
| `pg_total_relation_size` farkı | **22.626.304 byte / 21,578 MiB** | **7.159.808 byte / 6,828 MiB** |

Shared artışın diğer satırları 48 frozen maç kataloğu, bir source/dataset/job ve 7 hazır gündür. Legacy tarafta run/item, 7 günlük yayın/yayın üyeleri ve head kayıtları yer alır; iki yolda da yeni günlük profil sayılır. Önceki annual kartları ortak seed'dir, yeniden üretilmez. Raw source gelecekteki sentinel maçı da kapsar; bu oyuncu/gözlem haftalık kesimlere sızmaz. Storage byte farkı heap, index ve TOAST tahsisini kapsar; `to_jsonb`/payload byte'ı ile aynı ölçüm değildir.

### 5.4 Eşitlik, tekrar ve kurtarma

| Kabul ölçütü | Sonuç |
| --- | --- |
| Aynı frozen girdiler | Her kesimde observation JSON, maç katalog kimlikleri, önceki annual + strict-prefix oyuncu evreni ve review dışlama kanıtlarının digest'leri legacy snapshot ile eşleşti. |
| Tam model değerleri | 179 kaydın H1/H2 × 4 penceresinde 20 metrik, 9 oran ve 3 atış grubunun bütün decimal/null/weighted/destek alanları eşleşti. Pencere tarih/üyelikleri, rol, recency, annual bağları, durum/kapsam, takım dönemleri ve uyarılar eşleşti. |
| Türetilen legacy alanlar | Tam kapsam, frozen katalogdan yeniden kuruldu; legacy form/rol farkları mevcut engine ile saklanan yakın pencerelerden türetilerek karşılaştırıldı. Sezonun sınırsız üyelik listelerinin modelde tutulmadığı doğrulandı. |
| Zaman/evren sınırı | Aynı gün ilk görülen newcomer ilk uygun sonraki kesimden önce bulunmadı. Sonraki sentinel oyuncu haftada hiç bulunmadı. Eksik kişisel annual ve dormant referans oyuncu durumları korundu. |
| Özdeş tekrar | İki yol da aynı snapshot/source/job veya hazır sonuçları kullandı. **22 ML tablosunun tüm satır fingerprint'i değişmedi**; ek sonuç veya publication oluşturulmadı. |
| Kesinti noktası | Üç tam gün commit edildikten sonra eski çalışan kontrollü bariyerde bekletildi. Kalıcı checkpoint üçüncü gündü; hazır gün sayısı 3'tü. |
| Yeni sağlayıcıyla kurtarma | Aynı test sürecinde yeni DI sağlayıcısı açıldı; `RecoverAsync` parent'ı interrupted yaptı, yeni child aynı dataset/source/ref/profile bağlarıyla yalnız **kalan 4 günü** yazdı ve yayımladı. Gerçek OS process kill veya ayrı HTTP host gecikmesi bu süre ölçümünün parçası değildir. |
| Hazır prefix'in korunması | Gün, oyuncu-gün, pencere ve yarı tablolarının üç günlük bütün satırları; ID, değer, hash ve zamanlarıyla aynı kaldı. |
| Kaynak düzeltmesine dayanıklılık | Yalnız resume test DB'sinde canonical review onaylandı. Frozen retry bu farklı güncel veriyi almadı; aynı sealed kaynağı kullandı. |
| Kesintisiz sonuç ve geç eski çalışan | Resume sonuçları legacy ve clean model değerleriyle; ayrıca clean input/result hash'leriyle eşleşti. Eski çalışan serbest bırakılınca ML fingerprint ve parent/child terminal durumları değişmedi. |

Üç günün commit edilmesine kadar **1.464,810 ms / 78 EF komutu**; yeni sağlayıcıyla recovery, child retry ve yayın **2.050,044 ms / 172 komut**; geç eski çalışanın kapanışı **2,907 ms / 2 komut** ölçüldü. Bu süreler, temiz üretimin yerine geçen ikinci bir genel benchmark değildir; kaynak capture/önceki kurulum ve kontrol bariyerinde bekleme ayrı kalır.

### 5.5 Ortamın korunması ve diğer kontroller

JSON kanıtı, source veritabanındaki **32 NBA + 22 ML tablosunun tüm satır fingerprint'lerini**, migration geçmişini, şema envanterini ve **14 view tanımını** önce/sonra aynı doğrular. Satır fingerprint digest'i iki tarafta da `b97e760185f60efebb58fedc45cc92a7de5188bbb8c942a0d2b750632140a6ce` oldu. Gerçek günlük durum, tarihsel source/dataset/job veya kart üretimi yapılmadı.

C# pilotun `cloneCleanup` kaydı üç sentetik alt DB'nin kaldırıldığını; Python runner temizliği ortak taban DB ve geçici dosyaların kaldırıldığını doğrular. `noOwnedDatabaseRemains=true`; toplam dört geçici DB kalmadı. Başarılı rapor yaklaşık **34 KiB** olup yalnız kapsam, hash ve ölçüm metadata'sını içerir.

İlk denemede pilotun envanter sorgusu `__EFMigrationsHistory` tablo adını quotesuz okuyarak durmuştu. Identifier quoting düzeltildi; son başarılı rapor yukarıdaki ölçümlere aittir. İlk denemenin geçici DB'leri de temizlendi. Üretim hesap formülü, profil, kaynak şeması veya migration değiştirilmedi.

Son solution build **0 uyarı / 0 hata**; EF kontrolü **bekleyen model değişikliği yok** sonucunu verdi. Ölçümlü pilot tamamlandıktan sonra genel backend/API paketi ayrı çalıştırıldı ve geçti:

```sh
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Genel paket; 97 saf kart, 478 timeline, 77 annual/103 daily generation, 153 persistence, 55 tarihsel storage, 41 source, 2.140 player-day, 78 queue, 48 runtime, 16 iki-host tarihsel worker, 60 publication, 2.213 model okuma, 243 read API ve 140 production API kontrolünü geçti. Günlük/annual yönetim ve worker, parser/provider/workflow, veri inceleme, liste ve diğer API grupları da başarılıdır. Gerçek API entry-point'i geçici DB'de başlatılarak health/Swagger doğrulandı. Genel paketin geçici DB'leri de kaldırıldı; gerçek günlük durum sayısı **0**, mevcut 32 NBA/22 ML satırları ve migration geçmişi aynı kaldı. UI kaynakları değişmediği için UI paketi yeniden çalıştırılmadı.

18. görevin haftalık pilot kabul ölçütleri tamamlandı. Sıradaki 19. görev, aynı kurallarla bir aylık ölçek ölçümü; UI'dan gerçek tam sezon pilotu 20. görevde kalır. Bu laboratuvar sonucu tam sezon kapasitesi veya model tahmin başarısı olarak yorumlanmaz.
