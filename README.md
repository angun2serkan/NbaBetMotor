# NBA Bet Motor backend

R14 ikinci bölüm, dört modelde rol/grup düzeltmesi, iki aşamalı süre ve ortak takım senaryolarını karşılaştırır. 40 yöntem ve 41 rapor yayımlandı; en düşük MAE CatBoost grup düzeltmesiyle 168,35 saniye. [Deneyler, sonuçlar ve doğrulama](docs/architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).

R14 ilk bölüm, 276 geçmiş tahmin kaynağını oyuncunun maç öncesi süre ortalaması ve takım içi sırasına göre inceler. MAE ve fazla/eksik/tam eşleşme oranları H2 Süre Modeli ile Reports'ta görülebilir. [Kullanım, kapsam ve bağımsız kontroller](docs/architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md).

R13, dört model ve üç girdi kümesinde günlük ayar seçimini geçmiş tahmin hatalarıyla yapar. [Deney düzeni ve ekranlar](docs/architecture/h2-sure-modeli-r13-model-ayarlari.md).

R12 çalışması sekiz bilgi grubunun ikinci yarı süre tahminine katkısını dört modelde ölçer. [Deney tanımı, kapsam ve çalıştırma](docs/architecture/h2-sure-modeli-r12-bilgi-gruplari.md).

.NET 8 backend; PostgreSQL `nba_bet_motor` veritabanında canonical kaynaklar için `nba`, türetilmiş oyuncu kartları için `ml` şemasını kullanır.

12 Kasım 2026: eski ikinci yarı süre modeli temizlendi; kaynak box-score, oyuncu kartları ve tarihsel veri setleri korundu. H2 ekranında R00 kararları, R01 günlük protokol/test tanımları ve R02 veri envanteri hazır. Reports başlık listesinden model ve envanter raporları modalda açılır; dört modelin formülleri ayrı sayfadadır. Gerçek envanter dört sezonda 4.358 review dışı maçı, kart/kadro/depth chart kapsamını ve kaynak kalite sınırlarını gösterir. 14 Kasım 2026’da R03 tek maç ve dört sezon devre arşivleri üretildi. İlk raporun 93.219 oyuncu-maçlık örneklemi kontrol arşivinde saklanır. Güncel kaynak devre kadrosundaki uygun yedekleri ham Q1/Q2 listelerinden içerir. R04’te 4.356 maç analiz edildi. Benzer H1 sürelerinden hesaplanan H2 beklentileri, oyuncu geçmişi ve takımın gerçekleşen süre dağılımı H2 süre modeli sayfasında ve Reports’ta incelenebilir. R05 ile son 5/10/20 maçlık trendler, kadro koşulları ve transfer sonrası uyum dört sezonda ölçüldü. R06 iki raporla H1 sapmasını, Q1/Q2 kullanımını ve devre farkına göre hata yönünü inceler. R07 faul yükü ve devre farkına göre hata araştırması tamamlandı. R08 ham H1 istatistiklerini ve oyuncunun kendi normalinden sapmaları dört sezonda karşılaştırdı. Oyuncu-maç detayları ve dört kart penceresi Reports’ta. 16 Kasım 2026’da R04–R08 araştırmaları Ridge, Random Forest, CatBoost ve EBM ile dört sezonda günlük çalıştırıldı. Model Karşılaştırma sayfasında 21 girdi sürümü, 84 model deneyi ve dört modelin oyuncu-maç tahminleri incelenebilir. [Karşılaştırma sonuçları](docs/architecture/h2-sure-modeli-r04-r08-model-karsilastirma.md). R09’da dört model ve dört girdi sürümü çalıştırıldı. Model Karşılaştırma ve Reports, devre farkı ve geçmiş Q4 kullanımının katkısını ve H2’de en az 18 dakika oynayanlardaki büyük eksik tahminleri gösterir. R10 altı araştırma için kalibrasyon ve girdi katkısı raporlarını ve sekiz R12 adayını yayımladı. R11, üç sabit referansı ve dört modeli aynı oyuncu-maçlarda 120 dakika dağıtımından önce ve sonra karşılaştırdı. Sıradaki adım R12. [R11 sonuçları](docs/architecture/h2-sure-modeli-r11-referanslar-ve-takim-dakikalari.md). [R10 araştırma sonuçları](docs/architecture/h2-sure-modeli-r10-arastirma-sentezi.md). [R09 sonuçları](docs/architecture/h2-sure-modeli-r09-devre-farki-rol-q4.md). [R08 sonuçları](docs/architecture/h2-sure-modeli-r08-ilk-yari-performansi.md). [R07 sonuçları](docs/architecture/h2-sure-modeli-r07-fauller-ve-devre-farki.md). [R06 sonuçları](docs/architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md). [R05 sonuçları](docs/architecture/h2-sure-modeli-r05-sure-trendi-ve-transfer.md). [R04 sonuçları](docs/architecture/h2-sure-modeli-r04-h1-h2-rol-analizi.md). [R03 kullanımı ve doğrulama](docs/architecture/h2-sure-modeli-r03-devre-kayitlari.md). [19 adımlı plan](docs/plans/ikinci-yari-sure-arastirmasi-v2-gelistirme-plani.md), [checklist](docs/plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md), [R02 sonuç/doğrulama](docs/architecture/h2-sure-modeli-r02-veri-envanteri.md), [R01 altyapısı](docs/architecture/h2-sure-modeli-r01-protokol-ve-raporlar.md) ve [eski modül temizliği](docs/verification/ikinci-yari-sure-v1-temizlik-2026-11-11.md). Migration `20261111124640_RemoveLegacySecondHalfMinutes` eski beş tabloyu kaldırır; diğer ortamlarda öncesinde yedeklenmelidir. Sonraki `20261111192233_AddH2MinutesStudyDefinitions` tanım/sonuç tablolarını, `20261112113444_AddH2DataInventoryReports` yalnız ayrı envanter raporu tablosunu ekler.

Tarihsel üretimde durmuş ve yayımlanmamış çalışmaların hesap kayıtları UI'daki **Verileri kalıcı sil** önizlemesi ve yazılı onayla kalıcı bir temizleme işine alınır. Ayrı worker küçük partilerle siler; ilerleme UI'dan izlenir ve backend yeniden başlatıldığında korunur. Ortak veri setinin bütün denemeleri birlikte kaldırılır; başka veri setlerinin üretimi devam edebilir. İlk silme commit'inden sonra duraklat/devam et kullanılır. Kaynaklar, sabit yayınlar ve diğer veri setleri korunur. Migration: `20261104122422_AddDurableHistoricalCleanupJobs`. [Kalıcı temizleme akışı ve testleri](docs/architecture/tarihsel-veri-kalici-temizleme.md).

2 Kasım 2026: günlük ve tarihsel hesaplar yeni `daily-state-v3` profilinde aynı günün eşdeğer, çelişkisiz inactive kadro kayıtlarını birlikte destekler. Eski V2 sonuçlar ve 102 hazır günü bulunan 2024–25 veri seti korunur; yeni kurallar ayrı profil/dataset oluşturur. Kullanım, sürüm sınırı ve testler: [Aynı gün inactive düzeltmesi](docs/architecture/gunluk-ve-tarihsel-ayni-gun-inactive.md).

## Oyuncu kartlarının saf hesaplama çekirdeği

`NbaBetMotor.Application.PlayerCards`, H1/H2 sezon kartlarını ve tarih kesimli günlük durumu veritabanı/ağ/saat bağımlılığı olmadan hesaplar. Son 5/10/20 maç, aynı yarı ömürler, önceki sezonun aynı yarı/atış türündeki oranıyla 20 denemelik isabet dengelemesi, rol/form farkları ve gözlenen takım dönemleri desteklenir. Alan bazlı null/gerçek sıfır ve katılım paydaları ayrı korunur; aynı girdi/sürüm aynı sonucu verir.

Girdi sözleşmeleri, formüller, sınırlar ve çalıştırma örneği: [Oyuncu kartlarında saf hesaplama mantığı](docs/architecture/oyuncu-kartlari-saf-hesaplama.md). `PlayerCardsVerification` mevcut çevrimdışı doğrulama komutuna dahildir.

## Oyuncu kartlarının kalıcı saklama altyapısı

`CardInputReader`, review kurallarına göre görünen Q1–Q4 verilerini tutarlı bir kaynak görünümünden okur. `CardPersistenceStore` bu girdileri dondurur, saf hesaplayıcıların sezon/günlük sonuçlarını saklar ve üretim işi ile atomik yayın kayıtlarını yönetir. Aynı girdi/profil/annual bağımlılığı tekrar kullanılır; eski kart ve yayınlar değişmez. Tam yayın için sürümlü oyuncu evreni, maç kataloğu, kalite ve gerekiyorsa sezon kapanış kanıtı gerekir; altküme ve eski tarihli üretim güncel tam yayını geri götüremez.

`20261028105310_AddPlayerCardStorage` migration'ı, canonical `nba` kaynaklarını değiştirmeden `ml` şemasında ilk 11 tabloyu kurar. Günlük yönetim iki, sabit sezon yönetimi bir, tarihsel veri seti altyapısı sekiz, temizleme makbuzu ve kalıcı temizleme işi iki tablo ekleyerek toplamı 24'e çıkarır. Diğer ortamda kurulum: `dotnet ef database update --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure`. Annual/daily ve tarihsel kaynak/hesap/saklama/kuyruk/worker/yayın/model okuma/inceleme hizmetleri DI üzerinden kullanılabilir; tarihsel okuma ve üretim API'leri hazırdır. Tarihsel UI seçim/önizleme, üretim takibi ve salt okunur veri seti/oyuncu-gün incelemesi hazırdır. Günlük cron henüz etkin değildir. Tasarım, hash/transaction/yayın kuralları ve testler: [Oyuncu kartlarının veritabanı altyapısı](docs/architecture/oyuncu-kartlari-veritabani.md).

## Tarihsel oyuncu-gün veri seti altyapısı

`20261029201735_AddHistoricalPlayerDatasetStorage`, hedef sezonun hazır ham snapshot'ını bir kez paylaşan kaynak kataloğu, veri seti sürümü, maç günü, oyuncu-gün, sezon/5/10/20 pencereleri, tipli H1/H2 sayısal sonuçları ve kalıcı iş iskeletini ekler. Önceki sezonun tam annual yayını ayrı bağımlılıktır; hedef sezonun yıl sonu sonuç kartı geçmiş günlere verilmez. Günün evreni ve pencere üyeliği sıkı `< tarih` sınırıyla doğrulanır; ready gün ve published set değişmez.

`IHistoricalCardSourceService`, sezon/aralık/önceki yayın kapsamını salt okunur önizler; ortak hedef sezon ham kaynağını snapshot ve frozen maç/roster kataloğuyla tek transaction'da dondurur. Aynı hash'li kaynak tekrar kullanılır; kaynak düzeltmesi yeni sürüm oluşturur. Bağımsız kaynak capture'ı önceki kart veya hesap profili gerektirmez. 41 yeni izole kontrol ve mevcut backend/API paketi geçti; gerçek kaynak üretimi yapılmadı. Bu hizmet kaynak hazırlığı yapar; oyuncu-gün hesabı ve saklaması aşağıdaki ayrı hizmetlerdedir. Akış ve doğrulama: [Tarihsel kaynak hizmetleri](docs/architecture/tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md).

`IHistoricalCalculationInputReader` frozen girdileri ve seçili önceki annual kartları bir kez toplu yükler. `HistoricalPlayerDayCalculator` bağımsız tek gün, `HistoricalPlayerDayTimeline` sezon toplamlarını ve ayrı roster/Played tamponlarını taşıyarak kronolojik hesap yapar. `IHistoricalPlayerDatasetStore` building dataset zarfını hazırlayıp tüm oyuncuların 4 pencere/8 yarı sonuçlarını tek transaction'da ready gün olarak saklar; aynı içerik tekrarı veri yazmaz. 478 yeni saf hesap ve 2.140 PostgreSQL kontrolü ile mevcut paket geçti. Gerçek kaynak/gün üretimi yapılmadı. Mantık ve kanıt: [Tarihsel hesaplama ve saklama](docs/architecture/tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md).

`IHistoricalDatasetQueue`, seçilmiş frozen kaynak/annual yayın/profil/dataset/aralık için kalıcı `queued` iş oluşturur. Profil, dataset ve iş birlikte commit edilir; aynı anahtarın tekrarı aynı işi döndürür. Mevcut annual/daily Start–Retry yollarıyla ortak admission kilidi ve aktif iş kontrolleri farklı üretimlerin birlikte kabul edilmesini önler. 78 yeni izole kontrol ve tüm backend/API paketi geçti; gerçek iş oluşturulmadı. Akış ve doğrulama: [Kalıcı sezon hazırlama kuyruğu](docs/architecture/tarihsel-oyuncu-veri-seti-kalici-kuyruk.md).

`IHistoricalDatasetJobProcessor`, mevcut worker'ın tek lider/lease düzeninde açık historical istekleri çalıştırır. Owned gün ve kesintisiz checkpoint birlikte commit edilir; SQL guard'ları durmuş parent'tan yazımı engeller. Cancel/Retry aynı frozen dataset'i ve ready satırların ID/hash/zamanlarını korur. Hesaplamanın sonucu `prepared` durumudur. `20261031180808_AddHistoricalDatasetRuntime` yerel DB'ye veri korunarak kuruldu; 48 runtime + 14 iki-host kontrolü ve bütün backend/API paketi geçti. Mantık ve kanıt: [Worker ve kurtarma](docs/architecture/tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md).

`IHistoricalDatasetPublicationProcessor` aynı liderin her turunda hazır işleri sonlandırır. `IHistoricalDatasetPublicationService`, tam gün/oyuncu/pencere kapsamını ve frozen kaynak/ref/profil bağlarını doğrular; sürümlü manifest hash'i ile dataset `published` ve tam sahibi job `succeeded` tek transaction'da kaydedilir. Hata/iptal ready sonuçları korur; tekrar ve eşzamanlı yayın aynı manifest'i döndürür. `20261031183954_AddHistoricalDatasetPublication` SQL owner/deferred guard ve tek yayıncı indeksi ekler. Gerçek historical üretim yapılmadı; API/UI ve cron açılmadı. Mantık ve doğrulama: [Atomik dataset yayını](docs/architecture/tarihsel-oyuncu-veri-seti-atomik-yayin.md).

`IHistoricalModelReader`, belirli bir published dataset'in hazır oyuncu-gün özelliklerini tarih/oyuncu filtresi ve yayın/filtreye bağlı cursor ile sınırlı partilerde okur. İlk dolu parti dört, devamı beş veri sorgusu kullanır; sayfadaki ID'ler için dört pencere/sekiz H1/H2 satırı topluca yüklenir. Sayısal değerler aynen korunur; raw gözlemler, değişken latest head veya hedef maçın bilgileri okunmaz. Yeni migration veya gerçek üretim gerekmez. Sözleşme, kullanım sınırları ve doğrulama: [Toplu model okuma](docs/architecture/tarihsel-oyuncu-veri-seti-toplu-model-okuma.md).

Tarihsel inceleme API'leri `/api/player-cards/historical-options`, `historical-jobs/preview`, `historical-jobs` ve `historical-datasets` GET yollarıyla seçenek, kaynak önizlemesi ve sayfalı set/iş bilgisi sunar. Dataset altında gün/oyuncu metadata'sı, published oyuncu ayrıntısı ve `model-batch` vardır. `IHistoricalReadQueryService` dar READ ONLY/RR sorguları kullanır; henüz day satırı olmayan frozen maç günleri pending görünür. Sayısal okumalar yayın/owner kapısını korur; GET ve sayfa yenileme iş oluşturmaz, worker hazır olmasına bağlı değildir. Rotalar, cursor, `400/404/409`, no-store ve test kanıtı: [Salt okunur tarihsel API'ler](docs/architecture/tarihsel-oyuncu-veri-seti-salt-okunur-api.md).

Tarihsel üretim API'leri `POST historical-jobs`, `POST historical-jobs/refresh-source`, `POST historical-jobs/{jobId}/cancel` ve `POST historical-jobs/{jobId}/retry` yollarıyla mevcut ortak kuyruğu kullanır. Kaynak yoksa önizlemedeki `ExpectedSourceHash` kalıcı isteğe bağlanır; worker aynı sürümü dondurup dataset'e bağlar ve hazır sonuçları yayımlar. HTTP içinde raw capture çalışmaz. Aynı anahtar aynı işi döndürür; retry yeni canonical kaynağa geçmez. `20261031195536_AddHistoricalDatasetCaptureRequests` iki seçim alanı ve ek SQL korumaları ekler. Akış ve doğrulama: [Üretim yönetimi API'leri](docs/architecture/tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md).

**Oyuncu kartları → 3. Tarihsel veri setleri** (`#/player-cards/historical`) ekranında geçmiş sezon, önceki sabit yayın ve tarih aralığı seçilir. **Kapsamı kontrol et** yalnız GET önizlemesidir; seçili aralıktaki maç/gün/oyuncu-gün ile tüm kaynak sezonunun sayımları ayrı gösterilir. Referans sayfaları ve URL'deki explicit yayın kimliği korunur; geciken eski yanıt yeni seçime uygulanmaz. Akış ve doğrulama: [UI seçim ve önizleme](docs/architecture/tarihsel-oyuncu-veri-seti-ui-secim-ve-onizleme.md).

Başarılı kapsam kontrolünden sonra açık **Üretimi başlat** veya **Kaynağı yenileyerek üret** eylemi mevcut üretim API'lerine bağlanır. Sayfalı çalışma geçmişi, gün/oyuncu-gün ilerlemesi, checkpoint, iptal ve aynı frozen girdilerle yeniden deneme izlenebilir. GET takibi yalnız sayfa görünürken sürer; kaynak bağlanmadan bilinmeyen sayımlar sıfır yapılmaz ve `prepared` henüz yayın değildir. Belirsiz POST'un isteği/anahtarı oturumda korunur; yalnız açık tekrar gönderme aynı isteği yollar. Açılış/yenileme/yeniden bağlantı üretim başlatmaz. Mantık ve doğrulama: [UI üretim takibi](docs/architecture/tarihsel-oyuncu-veri-seti-ui-uretim-takibi.md).

**Veri setlerini incele**, sayfalı set → maç günü → oyuncu-gün akışını salt okunur açar. Eski veri setleri exact kaynak/ref/profil ve yayın manifest'iyle korunur; H1/H2, sezon/5/10/20, toplam/maç başı/ağırlıklı değerler, atış yüzdeleri, rol ve kalite desteği görünür. Building set ve pending gün metadata'sı incelenebilir; sayısal ayrıntı yalnız doğrulanmış yayımdan gelir. Filtre/sayfa/gösterim URL'de taşınır, yanlış veya gecikmiş sürüm yanıtı yeni seçime uygulanmaz. Akış ve doğrulama: [UI veri seti inceleme](docs/architecture/tarihsel-oyuncu-veri-seti-ui-inceleme.md). İnceleme tesliminde backend/migration veya gerçek üretim yapılmadı; gerçek üretim kullanıcıya bırakılır.


Bir haftalık izole pilot tamamlandı: aynı sentetik canonical/annual tabanın üç PostgreSQL kopyasında günlük snapshot/üretim/yayın yolu ile ortak kaynak yolu karşılaştırıldı. **17.241 kontrol, 7 kesim günü ve 179 oyuncu-gün** eşitliği; idempotent tekrar ve üç hazır gün ardından kesinti/kurtarma geçti. Süre, EF komutları, satır ve byte ölçümleri [haftalık pilot belgesinde](docs/architecture/tarihsel-oyuncu-veri-seti-haftalik-pilot.md), makinece okunabilir sonuçlar [JSON kanıtında](docs/verification/historical-weekly-pilot.json) bulunur. Gerçek 32 NBA + 22 ML tablo, 14 view ve migration geçmişi korundu; geçici veritabanları kaldırıldı. Üretim kodu/migration/UI veya gerçek sezon üretimi değiştirilmedi. Tek sentetik haftadan tam sezon kapasitesi çıkarılmaz.

Bir aylık izole ölçek ölçümü tamamlandı: aynı 72 maçlık sentetik kaynaktan dört taze süreçte 7/31 günlük legacy/shared kohortları seri çalıştırıldı. **35.410 kontrol** ile haftalık yollarda **179**, aylık yollarda **803 oyuncu-gün** eşitliği ve ilk haftanın korunması doğrulandı. Aylık legacy/shared üretim 62,335/16,615 sn, EF komut sayısı 19.588/692 ve fiziksel saklama artışı 114,281/22,523 MiB oldu. Shared daha az allocation üretirken örneklenmiş RSS 271,688/354,641 MiB ile daha yüksek çıktı; daha düşük resident RAM kullanımı iddia edilmez. Bu bulgu ayrı profiling işi olarak [aylık ölçek belgesinde](docs/architecture/tarihsel-oyuncu-veri-seti-aylik-olcek.md), ölçümler [JSON kanıtında](docs/verification/historical-monthly-scale.json) kayıtlıdır. Gerçek veriler/view/migration geçmişi korundu ve geçici DB'ler kaldırıldı. Üretim kodu optimize edilmedi. Sıradaki 20. görev, kullanıcının UI'dan başlatacağı gerçek tam sezon pilotunu doğrulamaktır; ajan kendiliğinden gerçek üretim başlatmaz.

20. görevin boş review kadrosu engeli, kullanıcı onaylı [tam dışlama politikasıyla](docs/architecture/tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md) giderildi. Yeni `exclude_review_games_v2` kaynak / `historical-player-day-v2` setlerde review maçlarının istatistikleri ve roster kimlikleri birlikte dışlanır; yalnız denetim kaydı kalır. Oyuncuya ait dışlama sayısı bilinmiyorsa API `null`, UI **Bilinmiyor** gösterir. Migration kuruldu; tam backend/API ve 161 UI testi geçti, mevcut veriler/view'lar korundu. Üç gerçek sezon önizlemesi hazır: 2023–24 1.224 dahil/6 dışlanan, 2024–25 1.227/3, 2025–26 1.223/7 maç. [JSON kanıtı](docs/verification/historical-full-review-exclusion.json). **Gerçek üretim başlamadı; 20 açık**, kullanıcı UI'dan başlatınca [tam sezon yayın kabulüne](docs/architecture/tarihsel-oyuncu-veri-seti-tam-sezon-pilot.md) devam edilir.

Alanlar ve örnekler: [Oyuncu-gün sözleşmesi](docs/architecture/tarihsel-oyuncu-veri-seti-sozlesmesi.md). Şema, mevcut yapılarla eşleme ve kurulum doğrulaması: [Tarihsel veritabanı tasarımı](docs/architecture/tarihsel-oyuncu-veri-seti-veritabani.md). Küçük görevlerin ilerlemesi: [Tarihsel veri seti checklist'i](docs/plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md).

## Sabit sezon kartı üretimi

**Oyuncu kartları → Sabit sezon kartları** (`#/player-cards/annual`) ekranında tamamlanmış sezonu seçip kapsamı kontrol edin; ardından üretimi açıkça başlatın. Bu akış yalnız seçilen sezonun ham verilerini kullanır ve **önceki sezon kartı istemez**. İlk yayın sonraki sezonun günlük referans listesinde görünür. Mevcut yayınlar, oyuncu kartları, iş geçmişi ve iptal/yeniden deneme de bu ekrandadır. Günlük ve sabit üretim aynı güvenli worker'ı paylaşır. Yeni migration: `20261029140337_AddAnnualCardManagement`. Kurulum, API ve doğrulama: [İlk kurulum ve sabit sezon yönetimi](docs/architecture/oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md).

`SeasonCardGenerationService`, kapanışı doğrulanmış tam annual snapshot'tan oyuncu kartlarını üretir; başarılı sonuçları tekrar kullanır, teknik run başarısını yayın hazırlığından ayrı raporlar. Sezon session kilidi, aynı anahtarla devam, terminal retry ve açık head kontrolüyle yayın düzeltmesi desteklenir. Webhost/scraper başlatmayan CLI:

```sh
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- --help
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- prepare --season 2026 --output /absolute/path/annual-2026-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- inspect --manifest /absolute/path/annual-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- capture --manifest /absolute/path/annual-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- generate --snapshot 123 --key annual-2026-v1 --publish
```

`prepare`, hash'i doğrulanan yerel takvim zinciri, postseason sınırı ve Cup box-score sınıflandırmasıyla katalog/kapanış kanıtını hazırlar. Kullanıcı onaylı `exclude_pending_reviews_v1`, inceleme bekleyen maçları bütün hesap ve paydalardan çıkarırken tam maç/oyuncu evrenini ve dışlama kanıtını korur. Varsayılan `block` değişmedi.

28 Ekim 2026'da 2022–23 / 2023–24 / 2024–25 / 2025–26 sezonları için **2.340 `season-card-v3` kartı dört tam manifestle yayınlandı**; 17 maç dışlandı. Tekrar çalıştırma aynı kimlikleri kullandı; 9.360 bağımsız toplam/payda kontrolünde uyuşmazlık olmadı. 32 NBA tablosu ve 14 view korundu. `AddPlayerCardReviewExclusions` migration'ı yerel DB'ye uygulandı. Üretim mantığı, sürüm geçmişi, testler ve gerçek sonuçlar: [Sabit sezon kartlarının üretimi](docs/architecture/oyuncu-kartlari-sezon-uretimi.md).

## UI'dan günlük oyuncu verisi üretimi

UI'da **Oyuncu kartları** (`#/player-cards/daily`) ekranından hedef sezon, tarih aralığı ve önceki sezonun sabit kart yayını seçilir. **Kapsamı kontrol et** salt okunur doğrulama yapar; **Üretimi başlat** kalıcı bir iş oluşturur. Günler sırayla hesaplanıp tam manifestlerle yayımlanır. Durum takibi, durdurma, başarısız günleri frozen girdilerle yeniden deneme ve H1/H2 sezon/5/10/20 sonuçlarını inceleme desteklenir. GET veya uygulama açılışı yeni üretim isteği oluşturmaz; cron etkinleştirilmedi.

DB migration'ı `20261028155257_AddDailyCardManagement`; günlük profil coverage bilgisiyle `daily-state-v2` oldu. Bu teslimde gerçek günlük kayıt üretilmedi. Mimari, API, kullanım, kaynak/retry/yayın kuralları ve doğrulama: [Günlük üretim yönetimi](docs/architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md).

29 Ekim 2026'da güvenli manuel üretimin 8. adımı tamamlandı: sahip iş/run bağı, terminal günlerin korunması ve manifest ile gün başarısının ortak transaction'ı uygulandı. Eşzamanlı aynı istek tek iş/run/yayın kullandı; iki gerçek API host'unda tek lider/yedek 503, lease kaybıyla devralma/frozen retry ve yayın sonrası hata/iptal/kurtarma korumaları doğrulandı. 64 yönetim ve 22 worker kontrolü dahil backend paketi geçti; derleme 0 uyarı/0 hata. Yeni migration, sayısal profil veya UI akışı değişmedi; gerçek günlük üretim ve cron başlatılmadı. Pilot ve cron etkinleştirmesi ayrı adımlardır.

## Players ve hesaplanan sezon istatistikleri

- `GET /api/players?search=Luka&seasonEndYear=2027&page=1&pageSize=25`: canonical `PlayerId` başına tek oyuncu, ad araması, sezon ve isteğe bağlı kesin `teamSeasonId` filtresi. Sezon seçenekleri, seçili sezonun takımları ve sayfalama aynı yanıttadır. Sezon belirtilmezse ortak NBA sezon takvimi kullanılır.
- `GET /api/players/{playerId}/seasons/{seasonEndYear}?page=1&pageSize=10`: oyuncu kimliği, sezon/takım seçenekleri, kaynak takım/pozisyon ilişkileri, `seasonSummary`, `last5`, `last10`, sayfalanmış `gameLog` ve genel `seasonHistory` tek yanıtta döner. İsteğe bağlı `teamSeasonId` seçili sezonla eşleşmelidir; verilmezse sezonun bütün takımları kapsanır. Sezon geçmişi her zaman tüm takımları kapsayan sezon başına tek satırdır.

Kalıcı kaynak maç kayıtlarıdır; yeni ortalama tablosu veya migration eklenmez. Mevcut `v_player_game_boxscore`, `v_player_season_totals`, `v_player_season_per_game` ve `v_player_team_season_totals` kullanılır. Bunlar yalnız tamamlanmış normal sezon maçlarının maç toplamlarını ve mevcut Review görünürlük kurallarını uygular. Sezon içinde takım değiştiren oyuncu tek canonical kimlikle hem genel hem takım bazında okunur. Seçilebilir sezon/oyuncu kapsamı katılım kayıtları ve güncel kaynak depth chart üyeliklerinin birleşimidir; DNP-only ve henüz oynamamış depth-only oyuncular kaybolmaz. Manuel kart taşıma/kopyalama/silme, kaynak takım/pozisyon ilişkisini değiştirmez.

Ortalamaların paydası yalnız `played` katılımlarıdır; 0 saniye olarak kaydedilmiş gerçek katılım da sayılır. DNP/DND/inactive kayıtları maç günlüğünde durumlarıyla görünür, ortalamaya girmez. Son 5/10 maç seçili sezon/takım filtresindeki oynanmış maçlardan `game_date DESC, game_id DESC` sırasıyla, pagination uygulanmadan önce alınır. Eksik katkı alanı ilgili toplam ve ortalamayı null bırakır; `gamesWithBasicBoxscore`/`gamesMissingBasicBoxscore` kapsamı açıklar. Yüzdeler 0–1 oranıdır ve toplam isabet/toplam denemeden hesaplanır; sıfır denemede null kalır. Yuvarlama görüntüleme aşamasındadır.

Ortak profil okuması salt okunur repeatable-read transaction kullanır; aynı istek sırasında bir scrape veya Review değişikliği sonuçlansa bile bölümler farklı veritabanı anlarını karıştırmaz. Yeni maç veya düzeltme sonraki istekte hesaplamalara yansır. `calculatedAt` yanıtın hesaplama zamanıdır, kaynak çekim zamanı değildir. Bilinen oyuncunun maçsız sezonu boş profil döndürebilir; bilinmeyen oyuncu 404, geçersiz/sezonla uyumsuz filtre 400 döndürür. İstatistik kaynağı, eksik değer ve onay kuralları bypass edilmez.

## Teams ve ortak sezon görünümü

- `GET /api/teams`: günümüz sezonundaki takımlar, franchise başına tek kayıt ve alfabetik sıra; `defaultSeasonEndYear` ile varsayılan sezonu da döndürür.
- `GET /api/teams/{franchiseId}/seasons/{seasonEndYear}?page=1&pageSize=5`: takım, seçili sezon, kullanılabilir sezonlar, etkin depth chart düzeni ve sayfalanmış maçları tek yanıtta döndürür. UI sezon ve maç sayfası değişimlerinde bu ortak yanıtı kullanır.

Takım adresi kalıcı `FranchiseId`, sezon içindeki bütün okumalar kesin `TeamSeasonId` kullanır. Eksik depth chart veya maçlar kendi alanında boş döner; başka sezonun verisiyle doldurulmaz. Maçlar yalnız tamamlanmış normal sezon maçlarıdır; `game_date DESC, game_id DESC` sırasıyla PostgreSQL'de sayfalanır. Varsayılan sayfa büyüklüğü 5, üst sınır 100'dür. Günümüz sezonu saat sağlayıcısından hesaplanır; Ekim–Aralık bir sonraki bitiş yılını, Ocak–Eylül aynı bitiş yılını kullanır. Gelecek yıla ait placeholder kayıtlar varsayılan sezonu değiştirmez.

Ortak endpoint mevcut depth chart layout servisinden yararlanır; manuel düzen kaydetme/sıfırlama ve kaynak sürümü endpoint'leri aynı kimlik ve revision kontrollerini kullanmaya devam eder. Maç detayı `GET /api/games/{gameId}?scopeNo=0` üzerinden alınır. Takım görünümünün altında ayrı takım ve maç sorgu servisleri bulunur; oyuncu içeren yanıtlar canonical `PlayerId` taşır. Böylece sonraki oyuncu sayfaları kaynak kimliği veya görünen isim üzerinden yeni bir eşleştirme gerektirmez.

Bu özellik için yeni tablo veya migration gerekmez. Mevcut franchise/sezon tekilliği, sezon eşleşmesini koruyan foreign key'ler ve takım-maç/tarih indeksleri kullanılır. Yerel salt okuma kontrolünde 2022–23 ile 2026–27 arasındaki beş sezonun her birinde aynı 30 franchise doğrulanmıştır.

## ESPN depth charts — 2026–27

ESPN desteği yalnız `seasonEndYears: [2027]` içindir. Geçmiş sezonların Basketball Reference kayıtları korunur. Yeni depth-chart tablosu eklenmez; `AddEspnDepthCharts` migration'ı sağlayıcı/iş/sezon kontrollerini ve `current_snapshot` kaynak türünü ekler. Uygulamadan önce `dotnet ef database update --project src/NbaBetMotor.Infrastructure` çalıştırılmalıdır.

```json
{
  "seasonEndYears": [2027],
  "provider": "espn",
  "forceRefresh": true
}
```

İstek mevcut `POST /api/depth-charts/runs` endpoint'ine gönderilir. Lakers sayfasındaki tam ESPN takım kataloğu doğrulanır; 30 takım kendi canonical 2026–27 kaydına bağlanır. Beş pozisyonda yalnız görünen Starter/2nd/3rd/4th/5th tercihleri alınır; gömülü JSON'daki görünmeyen altıncı ve sonraki oyuncular alınmaz. Boş hücre sonraki oyuncunun sırasını değiştirmez. Aynı oyuncu farklı pozisyonlarda ayrı yerleşimler taşır. İstatistik/sakatlık alanları işlenmez; ESPN kaynak sürümlerinde eski istatistik kolonları null kalır. Sayfadaki sezon, takım kimliği, oyuncu bağlantıları ve görünür tablo gömülü veriyle karşılaştırılır.

ESPN ve NBA/BRef oyuncu kimlikleri birbirinin yerine kullanılamaz. Yalnız önceden doğrulanmış ESPN alias'ı otomatik çözülür. İlk çekimde yeni kimlikler `identity_unresolved` takım sonucu üretir; ham HTML/hash saklanır, mevcut chart değişmez. Scrape sayfasındaki kimlik panelinde mevcut oyuncu veya açık yeni oyuncu seçimi ve gerekçe kaydedilir; ardından takım yeniden denenir. İsim benzerliği yalnız aday önerir. Kaynak snapshot token'ı, bilinen alias'ın değişmezliği ve transaction kontrolleri stale/çakışan eşleştirmeleri reddeder.

- `GET /api/depth-charts/runs/{runId}/identities`: tamamlanmış ESPN çalışmasının okunabilir kaynakları ve kimlik adayları.
- `POST /api/depth-charts/runs/{runId}/teams/{teamSeasonId}/identities`: `{ "expectedSnapshotId": 123, "bindings": { "teamSeasonId": 138, "players": [{ "espnAthleteId": "3945274", "playerId": 42, "createNew": false }], "reason": "Kimlik eşleştirmesi doğrulandı." } }`.

Bir takımın **ilk** ESPN yayını etkin düzeni ESPN'e geçirir; önceki manuel revision ve BRef kaynak sürümleri silinmez. Yeni reset revision önceki head'i parent olarak saklar. Sonraki ESPN yenilemeleri geçişten sonra kaydedilen manuel düzeni korur ve yeni kaynak uyarısı verir. Eski kaynak/revision üzerinden kaydetme `409` döndürür. Geçiş yapmış bir takımı BRef retry veya yeni BRef çalışması eski kaynağa çeviremez. Başarısız kaynak/parsing/identity işlemi son başarılı chart'ı değiştirmez.

Liste/detail/version/layout/run yanıtları gerçek `provider` ve kaynak metadata'sını taşır. Aynı global iş slot'u iptal, retry ve çalışma ilerlemesini korur; ESPN'in HTTP limiter'ı BRef/NBA'dan ayrıdır. 403 sonrasında ESPN istekleri duraklatılır; hata sayfası boş veya başarılı chart sayılmaz.

Yerel uygulama: 25 Ekim 2026 tarihinde migration uygulandı; 32 tablo/14 view sayısı korundu. Gerçek ilk kaynak çalışması `25` bütün 30 takımda HTTP 200 aldı. Lakers pilotu `26` ile 23 yerleşim/13 oyuncu doğrulandı. Tam yayın çalışması `27` 29 yeni takım + değişmeyen Lakers ile 30/30 tamamlandı: toplam 728 yerleşim, 455 ESPN oyuncu kimliği. 454 mevcut oyuncu kullanıldı; kaynak profiliyle doğrulanan RJ Nembhard Jr. için bir yeni canonical oyuncu oluşturuldu. Ronald Holland II, BRef `hollaro01` profilindeki Ronald Dewayne Holland II/Ron Holland ile açıkça eşleştirildi. İlk geçişten önceki 32 tabloya alınan koruma hashleriyle box-score satırları, diğer sezonlar, mevcut oyuncular ve önceki kaynak/manuel sürüm kayıtlarının değişmediği doğrulandı.

Doğrulama sınıfları `EspnDepthChartParserVerification`, `EspnTransportVerification`, `EspnIdentityVerification` ve `EspnDepthChartWorkflowVerification`dır. Gerçek HTTP 200 Lakers fixture'ı `Fixtures/Espn` altındadır; parser/transport testleri çevrimdışı, kalıcılık ve ilk geçiş testleri geçici PostgreSQL veritabanlarında çalışır.

## Çalıştırma

`src/NbaBetMotor.Api/appsettings.json` içinde `ConnectionStrings:NbaBetMotor` yapılandırılmalıdır. Bu dosya Git tarafından yok sayılır. Şema ve sürüm takibi EF Core migrations ile yönetilir; yeni kurulumda aşağıdaki migration komutunu çalıştırın.

```sh
dotnet run --project src/NbaBetMotor.Api --launch-profile http
```

API: `http://localhost:5080`; Swagger: `http://localhost:5080/swagger`.
Veritabanı kontrolü: `GET /health/database`.

## Takım keşfi ve depth chart

`AddDepthCharts` migration'ı beş tabloyu ve `scrape_runs.job_type` alanını ekler. Yeni veya farklı ortamda `dotnet ef database update --project src/NbaBetMotor.Infrastructure` çalıştırılmalıdır. API açılışında otomatik migration yapılmaz. Yerel uygulama veritabanına migration uygulanmıştır.

`GET /api/depth-charts/coverage`, normal sezon box-score'u bulunan sezonları döndürür. Seçilen sezonun bütün NBA takımları keşfedilir; her takımın kendi box-score kaydı olması gerekmez. Tam sezon kataloğu konferans ve division standings üyelikleri karşılaştırılarak doğrulanır; takım sayısı sabit kodlanmaz. Eksik `team_seasons` kayıtları mevcut franchise kimliklerine bağlanır. Katalog ve hedef kümesi atomik kaydedilir; kısmi keşif başarı sayılmaz.

`POST /api/depth-charts/runs` isteği:

```json
{
  "seasonEndYears": [2023, 2024, 2025, 2026, 2027],
  "forceRefresh": false
}
```

Yanıt `202 Accepted`, `runId` ve durum adresini veren `Location` başlığıdır. Keşif bitene kadar `progress.totalTargets=null` olabilir. Önce bütün sezon keşifleri sonuçlanır; ardından takım chart'ları çekilir. Bir sezonun keşfi başarısızsa diğer hedeflerin tamamlanması çalışmayı `succeeded` yapmaz.

| Uç | Amaç |
| --- | --- |
| `GET /api/depth-charts/coverage` | Sezon uygunluğu, bilinen takım sayısı, tam katalog ve chart kapsamı |
| `GET /api/depth-charts?seasonEndYear=2027&page=1&pageSize=50` | Takımlar ve mevcut/eksik chart kayıtları; takım ve durum filtresi |
| `GET /api/depth-charts/teams/{teamSeasonId}` | Güncel chart, kaynak, uyarılar ve son deneme |
| `GET /api/depth-charts/teams/{teamSeasonId}/versions` | Saklanan içerik sürümleri |
| `GET /api/depth-charts/teams/{teamSeasonId}/versions/{versionId}` | Takıma ait belirli sürüm |
| `GET /api/depth-charts/runs?limit=25` | Yalnız depth çalışma geçmişi |
| `GET /api/depth-charts/runs/{runId}` | Keşif sonuçları ve chart ilerlemesi |
| `GET /api/depth-charts/runs/{runId}/teams?group=unsaved&page=1&pageSize=50` | Kalıcı takım hedefleri; `all`, `saved`, `unsaved` |
| `POST /api/depth-charts/runs/{runId}/cancel` | Aktif işi durdurma |
| `POST /api/depth-charts/runs/{runId}/retry` | `{ "teamSeasonId": 123 }`, `{ "seasonEndYear": 2027 }` veya `{}` ile tek/toplu eksikleri yeni run'da deneme |
| `GET /api/scraping/active-run` | Türden bağımsız aktif iş; boşsa `{ "run": null }` |

Maç ve depth işleri tek coordinator ile aynı kaynak limiter'ını paylaşır. Çakışan başlatma `409` ve aktif `runId`/`jobType` döndürür. Son durum kaydı başarısızsa aktif slot korunur; kapanma sırasında başarılı işin sonucu kaybolmaz. Restart, chart hedefleri oluşmadan kesilen sezon keşiflerini de `interrupted` kapatır. Eski maç endpointleri yalnız `box_scores` işleri döndürür.

Oyuncular `bref_player_id` ile eşleşir; mevcut profil alanları değiştirilmez. Başarılı güncel veri, sonradan gelen kaynak/parse hatasında korunur. Aynı içerik aynı parser ile yeni sürüm oluşturmaz; A → B → A dönüşünde eski A sürümü yeniden kullanılabilir. Kaynak HTML ile her denemenin snapshot'ı ayrı korunur. `forceRefresh=false` mevcut parser ile kaydı olan chart'ı indirmez; devam eden sezonu güncellemek için `forceRefresh=true` kullanılır.

Chart `season_summary` verisidir. Kaynak sırası günlük ilk beş veya aktif kadro anlamına gelmez; çekim tarihi geçmiş maç gününün kadro tarihi olarak kullanılmaz. MP kaynak dakikasıdır; saniyeye çevrilmez. Eksik sayı `null`, geçerli sıfır `0`, negatif WS geçerlidir. Beş pozisyon kutusu doğrulanmışsa bazı grupların veya hepsinin boş olması geçerli kaynak verisidir. Eksik ana bölüm ya da engel sayfası geçerli boş chart sayılmaz.

Altı gerçek HTTP 200 HTML örneği ve kaynak manifesti `tests/NbaBetMotor.Scraping.Verification/Fixtures/DepthCharts` içindedir. Normal doğrulama bunları çevrimdışı kullanır. PostgreSQL doğrulaması ayrıca tam takım keşfi, atomik rollback, sürüm tekrarları, kısmi işler, iptal/restart ve gerçek HTTP API kilidini geçici veritabanlarında sınar. Veri koruma fingerprint'i büyük tablolar için tam satırların hash'lerini sıralayıp birleştirir; bütün tabloyu tek JSON değerine dönüştürmez.

Tablo alanları, kaynak selector'ları, ilişkiler ve 18 geliştirme adımının kaydı [geliştirme planında](docs/plans/depth-chart-gelistirme-plani.md) bulunur.


## EF Core ve migration kullanımı

.NET 8 ile uyumlu EF Core 9 ve Npgsql EF provider 9 kullanılır. `DataAccess/NbaDbContext.cs` mevcut 32 tabloyu ve 14 view’ı eşler. Ayrı `Configurations` dosyaları kolonları, birleşik anahtarları, ilişkileri, kimlik üretimini, varsayılanları, indeksleri ve check kısıtlarını tanımlar. View modelleri `DataAccess/Views` altında keyless ve salt okunurdur; LINQ ile sorgulanabilir.

Standart okumalar LINQ ve `AsNoTracking` davranışıyla yapılır. Franchise ve venue kayıtları EF üzerinden yazılır. Scraper’ın `ON CONFLICT`, toplu kayıt, kaynak/provenance ve kısmi veri koruma işlemleri SQL olarak kalır. `PostgresSession`, bu komutları aynı scoped `NbaDbContext` bağlantısı ve transaction’ına bağlar; EF ve SQL kayıtları birlikte commit/rollback olur. Katmanlar arasındaki repository arayüzleri değişmez. EF paketleri Infrastructure katmanındadır.

`stat_count`, `stat_ratio` ve `nonnegative_numeric` PostgreSQL domain’leri korunur; özel type mapping ile EF’den okunup yazılır. `game_scopes.label`, veritabanındaki üretilmiş kolona shadow property olarak eşlenir; Domain nesnesi etiketi scope numarasından hesaplamayı sürdürür.

Komutları **server** klasöründe çalıştırın:

```sh
dotnet tool restore
dotnet ef database update --project src/NbaBetMotor.Infrastructure
```

`AdoptExistingNbaSchema`, boş veritabanında bütün tablo, domain ve view’ları kurar. Mevcut şemada kolonları, anahtarları, varsayılanları, indeksleri ve domain yapısını kontrol eder; uyumsuz bir şemayı devralmaz. Referanslanmayan UNIQUE constraint’ler aynı isimli unique index’lere çevrilir; benzersizlik kuralları korunur ve sonraki EF index migration’larıyla uyum sağlanır. Referanslanan alternate key constraint’leri korunur. Mevcut maç ve istatistik kayıtları değiştirilmez. Uygulanan migration’lar `nba.__EFMigrationsHistory` tablosunda tutulur. İlk migration’ın SQL/JSON kaynakları assembly içine gömülüdür; kardeş `database` klasörüne ihtiyaç duymaz.

Entity veya configuration değişikliğinden sonra:

```sh
dotnet ef migrations add DegisiklikAdi --project src/NbaBetMotor.Infrastructure --output-dir DataAccess/Migrations
dotnet ef migrations script --project src/NbaBetMotor.Infrastructure --output migration.sql
dotnet ef database update --project src/NbaBetMotor.Infrastructure
```

Oluşan migration’ı inceleyip uygulayın. Migration dosyaları ve `NbaDbContextModelSnapshot.cs` Git’e eklenir. Yalnızca uygulama kodu değiştiyse yeni migration gerekmez. Kontrol için:

```sh
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure
```

Design-time factory API’yi veya scraper’ı başlatmadan bağlantıyı API `appsettings.json` dosyasından okur. `ConnectionStrings__NbaBetMotor` ortam değişkeni verilirse onu kullanır. Parola migration dosyalarına yazılmaz. API açılışında otomatik migration çalıştırılmaz.

View SQL’i veya domain tanımı değişecekse yeni migration’ın `Up`/`Down` metodunda `migrationBuilder.Sql(...)` ile açıkça yönetin; EF bunların SQL gövdesindeki değişikliği kendiliğinden üretmez. İlk migration’daki gömülü kaynakları değiştirmeyin. Dolu veritabanını devralan başlangıç migration’ının `Down` işlemi engellenir; sonraki migration’lar kendi `Down` işlemleriyle geri alınabilir.

## Scrape başlatma

`POST /api/scraping/runs`:

```json
{
  "seasonEndYear": 2026,
  "mode": "daily",
  "fromDate": "2025-10-21",
  "toDate": "2025-10-21"
}
```

`seasonEndYear: 2026`, 2025–26 sezonudur. Tarihler Basketball Reference takvimindeki maç tarihini ifade eder. `daily` aynı iki tarih ister. `historical` ve `manual` isteğe bağlı bir tarih aralığı kabul eder; tarihler verilmezse sezonun bütün ayları okunur. İlk UI testi için tek günlük bir aralık uygundur.

Yanıt `202 Accepted`, `{ "runId": 123, "status": "running" }` ve durum adresini veren `Location` başlığıdır. İstek tamamlandıktan sonra scrape arka planda devam eder. Aynı anda bir scrape çalışır; ikinci başlatma `409` döndürür. Parser sürümünü backend belirler.

| İstek | Amaç |
| --- | --- |
| `GET /api/scraping/runs?limit=25` | Son çalışmalar |
| `GET /api/scraping/runs/123` | Durum, ilerleme ve kaynak yanıtları |
| `POST /api/scraping/runs/123/cancel` | Aktif işi durdurma |
| `GET /api/games?seasonEndYear=2026` | Kaydedilen normal sezon maçları |
| `GET /api/games?seasonEndYear=2026&fromDate=2025-10-21&toDate=2025-10-21` | Tarih aralığındaki maçlar |
| `GET /api/games/456?scopeNo=0` | Maç toplamı |
| `GET /api/games/456?scopeNo=1` | İlk çeyrek |
| `GET /api/games/456?scopeNo=5` | İlk uzatma |

`scopeNo=0` maç toplamı, `1–4` çeyrekler, `5` ve sonrası uzatmadır. Maç detayında takım/oyuncu isimleri, basic/advanced istatistikler, line score, mevcut dönemler ve `coverage` döner. Eksik kaynak veri `null`/`unavailable` olarak kalır. Eksik dönem yeniden scrape edildiğinde önceki başarılı veri korunabilir; `coverage` ve `sourceSnapshotId` verinin hangi kaynaktan geldiğini gösterir. DNP/DND/inactive oyuncular kadroda görünür, kendilerine sıfır istatistik üretilmez.

Durum yanıtı `{ "run": { ... }, "sourceSnapshots": [...] }` biçimindedir. `run.status` PostgreSQL'deki `running`, `succeeded`, `partial` veya `failed` değeridir. `run.progress` toplam, kaydedilen, atlanan ve başarısız maç sayılarını, aşamayı ve işlenen kaynak maç kimliğini taşır. UI, 1–2 saniyede bir sorgulayabilir. `canCancel` düğmenin kullanılabilirliğini gösterir. `executionState=finalization_pending` durumunda veri tabanına son durum yazılması tekrar denenir; yeni iş kabul edilmez.

`partial` bazı maçların kaydedildiğini, bazı maçların hata verdiğini belirtir. İptal edilen çalışma mevcut şema nedeniyle `failed` ve `Scrape cancelled.` mesajıyla kapanır. Yeni çalışmaların ilerleme sayaçları ve istek tarihleri PostgreSQL’de saklanır; yeniden başlatmadan sonra okunabilir. Eski çalışmalarda tarih aralığı tahmin edilerek geri yüklenir. Kalıcı durum ve kaynak snapshot kayıtları PostgreSQL'den okunur. Backend yeniden başladığında yarıda kalmış işler hata durumuna alınır; otomatik yeniden çalıştırılmaz.

## Kaynak erişimi

Takvim ayları keşfedilir, tamamlanmış maçlar tek tek okunur. Box-score başlıklarında hem `at` hem `vs` desteklenir; Londra/Berlin gibi tarafsız sahadaki normal sezon maçları başlık farkı nedeniyle reddedilmez. Playoff, play-in, preseason ve NBA Cup finali kaydedilmez; normal sezona sayılan diğer Cup maçları alınır. Tamamlanmamış maçlar şimdilik atlanır. Oyuncu kimlikleri box-score bağlantılarından oluşturulur; oyuncu profil parser'ı mevcut olsa da her oyuncu için ayrı profil isteği yapılmaz.

Tek backend sürecinde tüm Basketball Reference HTTP istekleri aynı limiter'dan geçer. İstekler arasında en az 3,1 saniye beklenir; yönlendirmeler ve yeniden denemeler de 20/dakika sınırına dahildir. `429` yanıtında `Retry-After` beklenir. `403` erişimi durdurur; backend yeniden başlatılana veya limiter açıkça sıfırlanana kadar yeni kaynak isteği gönderilmez. Yeniden başlatmak kaynak engelini kaldırmaz; kaynak erişimi düzelmeden tekrar başlatılmamalıdır. Bu düzen bir API süreci içindir; birden fazla backend süreci için ortak kuyruk ve dağıtılmış limiter gerekir.

React geliştirme sunucuları `localhost` / `127.0.0.1` üzerindeki `5173` ve `3000` portlarından bağlanabilir. Başka adresler için `Cors:AllowedOrigins` yapılandırılmalıdır.

## Doğrulama

```sh
dotnet run --project tests/NbaBetMotor.Scraping.Verification
```

Bu komut sentetik, kaynak yapısına benzeyen HTML fixture'larını ve HTTP/limiter testlerini çalıştırır; Basketball Reference'a istek göndermez.

```sh
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

İkinci komut `psql` ve `pg_dump` gerektirir. Yerel ayarlardan bağlantıyı okur, mevcut şemayı geçici bir test veritabanına kopyalar ve gerçek parser → iş akışı → PostgreSQL → HTTP API akışını temsilî HTML ile test eder. EF migration’ını mevcut şemada ve boş bir veritabanında doğrular. Test veritabanlarını kaldırır ve mevcut NBA tablolarındaki verilerin ve EF migration geçmişinin değişmediğini kontrol eder. Kalıcı veritabanı testlerinin tek başına çalıştırılması için önce CLI dahil çözüm derlenmiş olmalıdır; annual testleri CLI DLL’ini izole DB ile ayrı process olarak çalıştırır.

Otomatik entegrasyon kontrolleri sentetik kaynak HTML’i kullanır ve Basketball Reference’a istek göndermez. Kaydedilmiş canlı 2022–23 HTML’leri ayrıca çevrimdışı incelenmiştir; kaynak erişimi ve yeni sezonların HTML yapısı ayrı koşullardır.

## Maç bazında scrape takibi

Önceki `002_scrape_game_tracking.sql` değişiklikleri ilk EF migration’ına dahildir. Yeni kurulum ve sonraki şema değişiklikleri için EF migration komutlarını kullanın.

`scrape_run_games`, takvimde bulunan maçları işlenmeden önce kaydeder. Durumlar: `pending`, `processing`, `succeeded`, `already_saved`, `failed`, `interrupted`, `not_ready`, `excluded`, `needs_review`. Başarılı durum, box-score kayıtlarıyla aynı işlemde kaydedilir. İptal veya backend yeniden başlatması bekleyen/işlenen maçları `interrupted` olarak kapatır. Her maçın hata nedeni kalıcı saklanır; çalışma özetindeki ilk beş hata sınırı maç listesini etkilemez.

- `GET /api/scraping/runs/{runId}/games?group=saved&page=1&pageSize=50`: kaydedilenler ve zaten kayıtlı olanlar.
- `GET /api/scraping/runs/{runId}/games?group=unsaved&page=1&pageSize=50`: hatalı, yarıda kalan, bekleyen ve henüz tamamlanmamış maçlar. Sayfa boyutu en fazla 100’dür.
- `POST /api/scraping/runs/{runId}/retry` ve `{ "gameKey": "202210190UTA" }`: yalnızca bu maçı yeni çalışmada tekrar dene. `{ "gameKey": null }`: çalışmanın yeniden denenebilir tüm eksik maçlarını seç. Eski çalışma geçmişi korunur; yeni çalışmada `parentRunId` bulunur.

Aynı sezon/aralık tekrar başlatıldığında, final skoru ile maç toplamı, Q1–Q4 ve varsa bütün uzatmaların takım/oyuncu temel verileri ve coverage kayıtları kontrol edilir. Tamamlanmış maç için box-score HTTP isteği gönderilmez. Sezon takvimi yine okunur. Eksik bir çeyrek tekrar çekilmeyi gerektirir; isteğe bağlı gelişmiş istatistiklerin kaynakta bulunmaması tamamlanmış bir maçı yeniden çekmeye zorlamaz. Bilinçli düzeltme için API isteğinde `forceRefresh: true` kullanılabilir; UI’nın normal başlatması bu seçeneği göndermez.

Eski çalışmaların tarih aralığı saklanmadığından, backend saklanan takvim HTML’lerinden geçmişi kaynak isteği göndermeden oluşturur ve `historyInferred` ile işaretler. Eski kesin hata nedenleri geri getirilemeyebilir; yeni çalışmaların sezon, tarih aralığı, sayaçları ve maç durumları kalıcıdır. Saklanan kaynak dosyaları silinirse eski geçmişin geri yüklenmesi sınırlanır. Normal sezon sınırı, takvimdeki play-in/playoff başlangıcından önceki maçlarla belirlenir; box-score sınıflandırması da korunur.

## Hatalı kaynak istatistikleri

`AddBoxScoreWarnings` migration’ı `nba.box_score_warnings` tablosunu ekler. Yerel veritabanına uygulandıktan sonra backend yeniden başlatılmalıdır. Başka bir ortamda `dotnet ef database update --project src/NbaBetMotor.Infrastructure` komutuyla uygulanır.

Parser, kaynak sayıları alanın anlamına göre kontrol eder. Negatif temel sayımlar ve negatif oran/rating değerleri `null` yapılır; negatif `plusMinus`, `gameScore` ve `bpm` korunur. `threePaRate` 0–1 aralığıyla sınırlıdır; TS%, eFG% ve diğer tahmini oranlara topluca %100 üst sınırı uygulanmaz. Çelişen atış sayılarında hangi değerin doğru olduğu seçilmez; ilgili iki değer `null` tutulur. Desteklenen decimal hassasiyetini aşan değerler de uyarıya dönüşür. Eksik kaynak verilerinde ve geçerli sıfırlarda uyarı üretilmez.

Uyarı; maç, takım, oyuncu (varsa), dönem, dataset, alan adı, özgün `data-stat`, kaynak değeri, neden ve snapshot kimliğini taşır. Örneğin Denver–Utah 19 Ekim 2022 maçında Nickeil Alexander-Walker’ın kaynak AST% değeri `-505.3` olarak saklanır; `astRatio=null`, temel `ast=1` kalır. Kaynağın orijinal HTML’i korunur.

Uyarılar ve maç verileri aynı transaction’da kaydedilir. Yeni başarılı dataset, önceki uyarılarını değiştirir; kaynak düzeldiğinde uyarı kaldırılır. Dataset eksikse tutulan eski verinin uyarısı ve snapshot’ı da tutulur. Silinen oyuncu/dönem/faktların eski uyarıları temizlenir. Veri kalitesi uyarısı maçın durumunu `failed` yapmaz; bilinen anomali sürekli otomatik yeniden çekime yol açmaz. Bilinçli bir düzeltme çekimi için `forceRefresh=true` kullanılabilir.

`GET /api/games/{gameId}?scopeNo=...` yanıtında `warnings` seçilen döneme göre döner. React, ilgili hücrede `— ⚠` ve açıklama gösterir; maç detayında kaynak değerini ve nedenini listeler. Tanınmayan HTML yapısı, okunamayan sayılar, kimlik uyuşmazlıkları ve kendi içinde tutarsız line-score mevcut parser doğrulamasına tabidir; sessizce düzeltilmez. Box-score ile güvenilir line-score arasındaki farklar aşağıdaki inceleme akışına alınır.

Saklanan gerçek sayfayı ağ isteği göndermeden ayrı test veritabanında doğrulamak için:

```sh
NBA_SAVED_UTA_HTML=/tam/yol/202210190UTA.html python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

## Line-score / box-score incelemesi

`AddDataReviews` migration’ı `nba.data_review_cases` ve `nba.data_review_changes` tablolarını, `needs_review` maç durumunu ve incelemeyi dikkate alan view tanımlarını ekler. Maç sonucunda tam line-score, ardından raporlanan skor esas alınır. Kimlik ve line-score bütünlük kontrolleri korunur.

Box-score takım sayısı line-score’dan farklıysa, takımın çeyrek sayıları maç toplamını vermiyorsa veya eksiksiz süre bilgisiyle karşılaştırılabilen oyuncu sayıları uyuşmuyorsa maç için inceleme açılır. İlk sürümde maçın box-score istatistiklerinin tamamı onaya kadar normal sorgulardan ayrılır; güvenilir maç ve periyot skorları gösterilir. Önceden kaydedilmiş box-score satırları inceleme açılırken silinmez. EF sorgu filtreleri ve SQL view’ları bunları gizler; ham tabloları doğrudan sorgulayanlar bu inceleme koşulunu ayrıca dikkate almalıdır.

| Uç | Amaç |
| --- | --- |
| `GET /api/data-reviews?seasonEndYear=2023&status=pending&page=1&pageSize=20` | Güncel incelemeler; ayrıca `team`, `fromDate`, `toDate` filtreleri |
| `GET /api/data-reviews/{id}` | Kaynak, taslak, sorunlar, isimler ve onay geçmişi |
| `PUT /api/data-reviews/{id}/draft` | İstatistikleri değiştirmeden taslak kaydetme |
| `POST /api/data-reviews/{id}/approve` | Doğrulanmış düzeltmeleri atomik yayınlama |
| `POST /api/data-reviews/{id}/reopen` | Önceki onaylı verileri koruyarak yeni düzeltme taslağı açma |

Taslak/onay isteği: `{ "version": 1, "edits": [{ "teamSeasonId": 123, "playerId": null, "scopeNo": 1, "field": "pts", "value": 41 }], "reason": "Kontrol açıklaması", "reviewer": "Yerel kullanıcı" }`. Takım toplamı için `playerId=null`, oyuncu için ilgili kimlik kullanılır. Düzenlenebilen alanlar temel tam sayı istatistikleridir; kimlik, süre, line-score ve gelişmiş rating alanları düzenlenmez. Bilinen değer silinerek uyuşmazlık kapatılamaz. Yeni taslak açma isteği `{ "version": 3 }` biçimindedir.

Onay için gerekçe ve onaylayan adı zorunludur. Bu ad yerel kullanıcı tarafından girilir; kimlik doğrulama sistemi değildir. Şut ilişkileri, şut-sayı formülü, line-score ve eksiksiz periyot toplamları kontrol edilir. Oyuncu sayı toplamları yalnızca eksiksiz süre kapsamıyla karşılaştırılır; takım ribaundu/faulü gibi bütün istatistiklerin oyuncu toplamına eşitliği varsayılmaz. Eksik değerler sıfır kabul edilmez. Uyuşmazlık `400`, eski sürümle işlem `409` döndürür.

Onay, box-score yayını, geçmiş ve `needs_review` takip satırlarının kaydedilenlere taşınması aynı transaction ve maç kilidi içindedir. Kaynak HTML ve kaynak JSON korunur. Temel veri değiştiğinde eski gelişmiş istatistikler ve Game Score sorgulara verilmez; şut yüzdeleri temel sayılardan view’larda hesaplanır. Yeniden hesaplanamayan rating değerleri tahmin edilmez.

Aynı normalize edilmiş kaynak istatistikleri yeni inceleme açmaz ve onaylı düzeltmeyi ezmez. HTML hash’i yerine istatistik içeriği karşılaştırılır. İlgili kaynak değişirse önceki inceleme/onay geçmişi korunarak yeni inceleme açılır. İnceleme bekleyen maçlar olağan tekrar çekimde atlanır; bu davranış onların istatistiklerinin eksiksiz/onaylı olduğu anlamına gelmez. Önceden parser hatasıyla kalmış maçlar güncel backend üzerinden yeniden denenmelidir.

Gerçek saklanmış Houston–Milwaukee örneğini çevrimdışı, yalnızca geçici test veritabanında doğrulamak için:

```sh
NBA_SAVED_MIL_HTML=/tam/yol/202210220MIL.html python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

### İnceleme kontrol kutuları

`AddReviewChecklist` migration’ı inceleme taslağına ve onay geçmişine `confirmed_checks_json` alanını ekler. Önceden saklanan istatistikler ve taslak düzeltmeler korunur; eski kayıtların kontrol listesi boş başlar. Geçmişte verilmiş onaylar geri alınmaz.

Detay yanıtındaki `checklist`, kaynakta tespit edilen tüm kontrol maddelerini içerir. Sayısal sorun giderilse de madde kaybolmaz; `resolved=true` olur. `checked` kullanıcının geçerli değerleri açıkça kontrol ettiğini belirtir. Her maddeyi tanımlayan `key` ve kontrol edilen değerleri bağlayan `evidence` döner. Taslak/onay isteklerine işaretlenmiş maddeler `checks: [{ "key": "...", "evidence": "..." }]` olarak eklenir. Tüm maddeler çözülüp işaretlenmeden, gerekçe ve onaylayan adı girilmeden onay verilmez. Kutular sayısal doğrulamaların yerini almaz.

İlgili değer değiştiğinde kontrol işareti geçersizleşir; ilgisiz alanları değiştirmek diğer işaretleri kaldırmaz. İşaretler taslakla saklanır ve tekrar açıldığında yüklenir. API eksik, bilinmeyen, yinelenen ve eski değerlere ait işaretlerle onayı reddeder. Yeni bir düzeltme taslağı veya değişen kaynak için yeniden kontrol gerekir; önceki insan kontrolü otomatik taşınmaz. Onay geçmişinde o onay sırasında işaretlenen maddeler de saklanır.

### Takıma yazılan top kayıpları

Takım TOV maç toplamı, bir oyuncuya yazılmayan takım top kayıplarını da içerebilir. Basketball Reference'ın çeyrek tabloları bu kayıpları aynı kapsamda içermeyebilir. Bu nedenle oyuncu TOV toplamı ile takım toplamı arasında ve takımın çeyrek TOV toplamıyla maç toplamı arasında zorunlu eşitlik aranmaz. Oyuncunun kendi çeyrek TOV toplamı ile kendi maç toplamı kontrolü korunur. Kaynaktaki gerçek takım TOV değeri değiştirilmez; bu eski yanlış kontrol maddeleri inceleme ve onay listesinden çıkarılır. Kaynak: https://faq.sports-reference.com/portal/en/kb/articles/team

### Oyuncu düzeltmelerinde toplamların güncellenmesi

Veri İnceleme ekranında bilinen bir oyuncu sayısı değiştirildiğinde, değişiklik farkı aynı dönemin takım değerine uygulanır. Q1–Q4 veya uzatma düzenlemesi aynı oyuncunun ve takımın maç toplamına da uygulanır. Maç toplamı düzenlemesi çeyreklere dağıtılmaz. Takım toplamları oyunculardan yeniden hesaplanmaz; oyuncuya yazılmayan takım top kayıpları gibi mevcut farklar korunur. Yalnızca düzenlenen istatistik alanı etkilenir; şut değişikliği PTS gibi başka alanları tahminen değiştirmez. Takım hücresinin doğrudan düzenlenmesi yalnızca o hücreyi değiştirir.

Bilinmeyen önceki oyuncu değeri için fark hesaplanmaz. Eksik/bilinmeyen hedef toplamlar oluşturulmaz veya sıfır sayılmaz; ekranda manuel kontrol açıklaması gösterilir. Herhangi bir hesaplanan toplam negatif veya tam sayı sınırının dışında olursa düzenlemenin tamamı reddedilir. Sayı alanını geçici olarak temizlemek toplamları değiştirmez; boş bırakıp çıkıldığında son geçerli değer geri gelir.

Line-score, orijinal kaynak ve diğer oyuncular değişmez. Otomatik değişen hücreler de kaynak farklarıyla vurgulanır, taslak isteğinin `edits` listesine son değerleriyle katılır ve mevcut API üzerinden kaydedilip onay geçmişine girer. Backend bu son değerlere farkı tekrar uygulamaz. İlgili kontrol kutuları yeniden doğrulanır. Var olan tutarsızlıklar fark uygulamakla kendiliğinden giderilmiş sayılmaz; tüm kontroller ve insan onayı geçerlidir. Bu davranış için yeni migration gerekmez.

### İnceleme taslağını sıfırlama

Veri İnceleme ekranındaki **Taslağı sıfırla** düğmesi, ekrandaki onaydan sonra kaydedilmiş taslağı ve kaydedilmemiş düzenlemeleri orijinal kaynak değerlerine döndürür. Oyuncu/takım düzeltmeleri (otomatik toplam değişiklikleri dahil), kontrol işaretleri, gerekçe ve onaylayan adı temizlenir. İnceleme **İnceleme bekliyor** durumuna döner. İşlem veritabanında saklanır; sayfa yenilendiğinde eski taslak geri gelmez.

`POST /api/data-reviews/{id}/reset` isteği `{ "version": 4 }` alır. Application servisi işlemi maç kilidi ve transaction içinde yürütür, sürümü artırır. Güncel olmayan veya onaylanmış kayıtlar `409` ile reddedilir. Orijinal kaynak, sorun kayıtları, onay geçmişi ve maç istatistikleri değiştirilmez. Önceki onaydan sonra açılmış bir taslak sıfırlanırsa önceki onaylı veriler normal sorgularda kullanılmaya devam eder. Sıfırlama sonrası önceki onaylı verinin gelişmiş istatistik koruması `ProtectApprovedStatsOnReviewReset` migration’ıyla view’lara da uygulanır. Bu migration yalnızca sorgu tanımlarını günceller; tablo/sütun veya maç verisi değiştirmez.


## Sayfalı veri listeleri

- `GET /api/box-scores`: normal sezon maçları; her satır bir maç. Opsiyonel `seasonEndYear`, `team` (isim/kod), `fromDate`, `toDate`, `dataStatus` (`available`, `partial`, `missing`, `all`), `reviewStatus` (`none`, `pending`, `draft`, `approved`, `all`), `page` ve `pageSize`.
- `GET /api/box-scores/filter-options?seasonEndYear=2026`: yalnız bu listenin sezon/takım seçenekleri.
- `GET /api/data-reviews/filter-options?seasonEndYear=2026`: güncel review kayıtlarının sezon/takım seçenekleri; depth kapsamından bağımsızdır.
- Review ve depth listeleri aynı `{items,total,page,pageSize}` sözleşmesini kullanır. Üç listenin varsayılan sayfa boyutu 25, üst sınırı 100'dür; filtre/toplam/sıralama/sayfalama PostgreSQL'de uygulanır. Depth metadata'sı yalnız seçili sayfa için toplu okunur.

Box-score `dataStatus`, scope 0 için review filtrelerine tabi etkin takım temel satırlarını sayar: iki taraf `available`, bir taraf `partial`, sıfır `missing`. Takvim skoru veri varlığının kanıtı değildir. `reviewStatus` ayrı bir alandır; pending/draft kayıtlarında önceki onaylı veri korunduysa kullanılmaya devam eder. Tarih ve game ID ile azalan deterministik sıralama kullanılır. Eski `/api/games` dizi sözleşmesi korunur. Yeni tablo veya migration yoktur.

`BoxScoreListingVerification` ve `DepthChartListingVerification`, ayrı geçici PostgreSQL veritabanlarında sayfa sınırları, filtreler, tek maç satırı, katalog üyeliği, review izolasyonu ve sabit sorgu sayısını denetler. Ortak runner: `python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py`.


## Manuel depth-chart yerleşimleri

`AddDepthChartLayouts` migration'ı, kaynak sürümlerinden bağımsız `team_depth_chart_layout_revisions` ve `team_depth_chart_layout_entries` tablolarını ve takım chart'ına `current_layout_revision_id` ekler. Manuel revizyonlar değişmez; kaydetme ve kaynak düzenine dönme yeni revizyon oluşturur. Kart kimliği UUID'dir: aynı oyuncu aynı/farklı pozisyonda birden fazla kart olabilir; oyuncu/pozisyon için unique kısıt yoktur. Kart silmek kaynak satırını veya oyuncuyu silmez. Boş manuel düzen geçerlidir.

```text
GET  /api/depth-charts/teams/{teamSeasonId}/layout
PUT  /api/depth-charts/teams/{teamSeasonId}/layout
POST /api/depth-charts/teams/{teamSeasonId}/layout/reset
```

GET istatistiksiz `cards` ve güncel kaynağın `sourceCards` dizilerini, kaynak/base sürümlerini, revision token'ını ve `newSourceAvailable` bilgisini döndürür. PUT; `expectedRevisionId`, `expectedSourceVersionId`, `baseSourceVersionId`, `placements:[{cardId,playerId,positionCode,order}]` alır. Reset yalnız iki expected alanını alır. En fazla 500 kart; benzersiz/dolu UUID, temel kaynak kadrosundan oyuncu, PG/SG/SF/PF/C pozisyonu ve pozisyon içinde 1'den başlayan kesintisiz sıra doğrulanır.

Yazmalar takım chart satırını transaction içinde kilitler. Eski kaynak/revizyon `409`, geçersiz düzen `400` alır. Kaynak scraper'ı manuel başlığı değiştirmez. Manuel düzen eski temel sürümünde korunur; yeni kaynak ayrıca bildirilir. Reset revizyonu concurrency token'ını korur ve etkin görünüm sonraki scrape'lerde güncel kaynağı izler. Kaynak istatistikleri ve sürüm geçmişi korunur.

Migration: `dotnet ef database update --project src/NbaBetMotor.Infrastructure`. API'yi sonrasında yeniden başlatın. `DepthChartLayoutPersistenceVerification` ve layout workflow/API kontrolleri geçici test veritabanında çalışır.

## NBA.com: ilk erişim ve alan eşleme kontrolü

25 Ekim 2026 tarihinde CLE–PHI (`0022600006`, kaynak maç günü `2026-10-22`) için erişim ve alan eşlemeleri kontrol edildi. NBA.com desteğinin ilk sürümü, tek maç bağlantısıyla tamamlanmış normal sezon maçlarını işler. Basketball Reference mevcut varsayılan sağlayıcıdır; günlük/tarih aralığı akışı korunur. NBA günlük/tarih aralığı keşfi henüz tamamlanmadı: sayfada gözlenen takvim JSON kaynağına erişim 403 döndüğü için sezonu ve şeması doğrulanamadı.

| Resmî kaynak | İlk doğrudan HTTP denemeleri |
|---|---|
| `https://cdn.nba.com/static/json/liveData/boxscore/boxscore_0022600006.json` | HTTP 403; HTML erişim engeli yanıtı |
| `https://cdn.nba.com/static/json/staticData/scheduleLeagueV2.json` | HTTP 403 |
| Tarayıcıda gözlenen `scheduleLeagueV2_33.json` | 14:59:40 UTC tarihli tek GET yine HTTP 403; 432 byte `Access Denied` |
| `https://www.nba.com/game/cle-vs-phi-0022600006/box-score` | HTTP 403 |
| NBA Stats `boxscoretraditionalv3` (aynı GameID) | 30 saniyede zaman aşımı; veri alınamadı |
| `https://statsdmz.nba.com/pdfs/20261022/20261022_CLEPHI.pdf` | 30 saniyede zaman aşımı; veri alınamadı |

Tarayıcıda aynı maçın sayfası açıldı ve DOM'daki `script#__NEXT_DATA__` belgesi alındı. `props.pageProps.game` ve `analyticsObject` gerçek takım/oyuncu kimliklerini, sezon türünü, temel istatistikleri ve periyot skorlarını sağlıyor. Kaynak değerleri değiştirilmeden azaltılmış fixture ile SHA256/provenance manifesti `tests/NbaBetMotor.Scraping.Verification/Fixtures/Nba/` altındadır. Araştırma aracı ayrıca resmî gamebook PDF'ini okuyabildi. İlk HTTP denemelerinden sonra yeni backend üzerinden gerçek pilot çalıştırıldı: run `23`, snapshot `5240`, `2026-10-25T14:57:28Z` tarihinde HTTP `200` ve `text/html; charset=utf-8` ile tamamlandı. Body SHA256: `0f4a88176172f1216faa3ce9b7bc09328d407985766b985ec993a971c59c42e9`. Parser aynı CLE–PHI finalini 106–114 ve 34 oyuncuyla okudu; kaynak kayıt `1`, açık kimlik eşleştirmeleri için `pending_identity` durumunda saklandı. Canonical maç/istatistik tablosuna henüz yayımlanmadı. Önceki 403 sonucu bu son pilotun sonucu değildir; erişimin bütün NBA uçları veya sonraki istekler için sürekli açık olduğu varsayılmaz.

NBA HTTP istemcisi ayrı limiter, 10 MiB sınırı, timeout, güvenli yönlendirme ve sınırlı geçici hata denemeleri kullanır. 403 sonrasında otomatik yeni istek göndermez; NBA erişimi uygulama süresince duraklar ve BRef limiter'ı etkilenmez. Ağ erişimi düzeldikten sonra backend yeniden başlatılarak yeniden denenebilir. Engelli yanıtlar başarılı maç verisi olarak kaydedilmez. Gerçek yanıt alınmadan tarih/takım bilgisi içeren yapay bir run-game satırı oluşturulmaz; bu durumda yeniden deneme aynı NBA maç URL'sini kullanır.

### PDF ile doğrulanan semantik eşlemeler

Kaynaklar: [NBA CLE–PHI sayfası](https://www.nba.com/game/cle-vs-phi-0022600006/box-score) ve [resmî gamebook](https://statsdmz.nba.com/pdfs/20261022/20261022_CLEPHI.pdf). Parser gömülü NBA verisini kullanır; PDF otomatik import kaynağı değildir.

| Kaynak bilgisi | Mevcut model / kontrol |
|---|---|
| Final skor CLE 106, PHI 114 | `game_teams.reported_score`, scope 0 `team_box_scores.pts` |
| Periyot skorları CLE 35/34/21/16; PHI 18/27/37/32 | `line_scores`, scope 1–4; toplamları final skora eşit |
| `MIN` oyuncu 30:27; takım 240:00 | `SecondsPlayed`: 1827 ve 14400; takım süresi beş oyuncunun toplam süresi |
| `FG/FGA`, `3P/3PA`, `FT/FTA` | `Fgm/Fga`, `Fg3m/Fg3a`, `Ftm/Fta`; PHI `2*42 + 7 + 23 = 114` |
| `OR/DR/TOT`, `A`, `ST`, `BS`, `PF`, `PTS`, `+/-` | `Orb/Drb/Trb`, `Ast`, `Stl`, `Blk`, `Pf`, `Pts`, `PlusMinus` |
| PHI toplam satırı `TO=16`, alt satır `TOT TO=17`; sayfa JSON'u `turnovers=16` | Canonical takım `Tov` toplam anlamındadır; sayfa toplamı doğrulanmadığı için parser `null` + ham değerli warning üretir |
| `TM REB` | Oyuncuların rebound toplamına eklenmez; ham kaynak kanıtında korunur |
| `DNP - Coach's Decision`, inactive açıklamaları | `game_players.ParticipationStatus/StatusRaw`; oynamayan oyuncu için sıfır box-score satırı üretilmez |
| Ayrıntılı periyot box-score'u ve advanced alanlar | Bu PDF'den doğrulanamadı; eksik veri sıfır kabul edilmez |

Sayfa `personId`, `teamId` ve string `gameId` sağlar; `0022600006` başındaki sıfırlarla saklanır. `gameCode` içindeki maç günü kaynak takvim tarihidir. `gameTimeUTC` ayrıca saklanır (örnekte 22 Ekim 23:00 UTC, 23 Ekim 02:00 Türkiye). Eksik periyot basic/advanced verileri `unavailable` kalır; gerçek sıfır üretilmez.

### Kaynak kimlikleri, inceleme ve API

`20261025143133_AddNbaSourceImports` migration'ı; üç FK tabanlı external-ID tablosunu, `box_score_source_imports` kaynak gözlemlerini ve run/snapshot sağlayıcı bilgilerini ekler. Mevcut BRef kimlikleri backfill edilir; BRef alanı olmayan NBA oyuncu/takım kayıtları gerçek `null` kullanır. Kimlik triggerları sonraki BRef yazmalarını da eşleme tablolarına taşır. Migration 25 Ekim 2026 tarihinde yerel veritabanına uygulandı; önceki 28 tablonun mevcut kolonları/satırları ve 14 view tanımı değişmedi. 4.934 maç, 968 oyuncu ve 150 takım-sezon BRef kimliği eşleme tablolarına aktarıldı. Kaynak JSON'u/hash/snapshot değişmez; inceleme sonucu sürümlenir. Down migration, sağlayıcı verisi kaybedecek geri dönüşü reddeder.

```json
{
  "seasonEndYear": 2027,
  "provider": "nba",
  "mode": "manual",
  "sourceGameUrl": "https://www.nba.com/game/cle-vs-phi-0022600006/box-score"
}
```

Bu gövde mevcut `POST /api/scraping/runs` endpoint'ine gider. `provider` belirtilmezse BRef kullanılır. İki kaynak aynı global scrape slot'unu paylaşır; retry kaynak/URL/sezon kapsamını korur. NBA kaynak başarısı BRef işini `already_saved` yapmaz.

- `GET /api/source-imports?status=pending_identity&page=1&pageSize=25`: sürümlü NBA kaynak kayıtları.
- `GET /api/source-imports/{id}`: ham kaynağın normalize edilmiş değerleri, kimlik adayları ve mevcut veriyle farkları.
- `POST /api/source-imports/{id}/resolve`: `version`, açık `players`/`teams` eşleştirmeleri ve `reason`; isteğe bağlı `publishConflicts`.
- `GET /api/games/{gameId}/sources`: aynı canonical maça bağlı NBA kaynak geçmişi.
- `GET /api/box-scores?provider=nba`: NBA gözlemi bulunan maçlar; her maç tek satırdır. `sources` kullanılan tek sağlayıcı değil, elde bulunan kaynak kanıtlarını belirtir.

İsim benzerliği yalnız aday gösterir; otomatik oyuncu birleştirme yapmaz. Yeni oyuncu veya franchise'tan sezon takımı oluşturmak açık seçim gerektirir. NBA-only oyuncuya doğrulanmış BRef kimliği `brefPlayerId` ile sonradan eklenebilir; bilinen kimlik başka oyuncuya atanamaz. Kaydedilmemiş seçimler ile gerekçe UI gezinmesinde korunur; stale version `409` döndürür.

Eşit kaynak veri `matched`, çözümlenmemiş kimlikler `pending_identity`, uyuşmazlıklar `conflict`, güvenli yayın `published` olur. Yayın aynı maç kilidi/transaction'ı altında yapılır. Eksik NBA dataset'i eski BRef verisini/coverage'ını silmez; onaylı veya açık canonical review bulunan maçlar otomatik değiştirilmez. Mevcut bilinen alanları silecek veya eski Game Score/advanced verileri geçersiz kılacak eksik bir NBA replacement, kaynak uyuşmazlığı olarak korunur. Bu sürüm bu tür grupları yayınlamak yerine mevcut veriyi muhafaza eder.
