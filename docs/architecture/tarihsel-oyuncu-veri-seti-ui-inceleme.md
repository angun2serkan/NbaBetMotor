# Tarihsel oyuncu veri seti: UI veri seti ve oyuncu-gün incelemesi

Tarih: 1 Kasım 2026

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 17. görevinin geliştirme mantığını ve doğrulama sonuçlarını açıklar. Mevcut [salt okunur API'ler](tarihsel-oyuncu-veri-seti-salt-okunur-api.md), [toplu model okuma sözleşmesi](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) ve [üretim takibi](tarihsel-oyuncu-veri-seti-ui-uretim-takibi.md) korunur. Bu teslim kaynak üretimi, model eğitimi veya pilot çalıştırma değildir.

Temel dosyalar: [HistoricalDatasetInspector.jsx](../../../ui/src/components/HistoricalDatasetInspector.jsx) ve [historicalInspection.css](../../../ui/src/historicalInspection.css) görünümü; [useHistoricalInspection.js](../../../ui/src/useHistoricalInspection.js) bağımsız okuma yaşam döngülerini; [historicalInspection.js](../../../ui/src/historicalInspection.js) sürüm/kapsam doğrulamalarını içerir. [Tarihsel sayfa](../../../ui/src/pages/HistoricalPlayerCardsPage.jsx), [üretim paneli](../../../ui/src/components/HistoricalProductionPanel.jsx), [API istemcisi](../../../ui/src/api.js) ve [rotalar](../../../ui/src/routes.js) mevcut akışa bağlantıyı sağlar.

## 1. İnceleme akışı

`#/player-cards/historical` sayfasında kullanıcı belirli bir veri setini seçer, setin frozen maç günlerinden birine geçer ve o günün oyuncu kayıtlarından birini inceler. Önceki sürümler de kendi kimlikleriyle okunabilir; latest sürüm veya bugünkü oyuncu kartı otomatik olarak seçilmez.

Sezon/durum filtreli veri seti listesi, maç günü listesi ve oyuncu listesi bağımsız sayfalanır. Seçili set veya oyuncunun kimliği mevcut sayfada görünmüyor diye silinmez. Üretimi tamamlanan işten set incelemesine geçmek yalnız bir okuma seçimi yapar; yeni üretim başlatmaz.

Sayfanın üstündeki **Veri setlerini incele** düğmesi, uzun üretim formunu geçerek inceleme başlığına odaklanır; URL değiştirmez veya API çağırmaz. Yayımlanan çalışmadaki inceleme kısayolu exact dataset/manifest seçer ve önceki gün/oyuncu seçimini temizler.

URL'de ayrı alanlar kullanılır: `datasetId`, `expectedManifestHash`, `datasetStatus`, `datasetPage`, `datasetPageSize`; `asOfDateExclusive`, `dayPage`, `dayPageSize`; `playerId`, `playerFilterId`, `playerPage`, `playerPageSize`; `cardHalf`, `cardMode`. Referans yayını ve üretim geçmişinin eski sayfa alanları korunur. Sayfa boyutları 25/50/100'dür. `playerFilterId` liste filtresi, `playerId` ayrıntı seçimidir; birbirinin yerine kullanılmaz. Set değiştirme gün/oyuncu seçimini, gün değiştirme oyuncu seçimini temizler. Sezon/durum veya sayfa filtresi seçilmiş eski sürümü sessizce değiştirmez.

## 2. Sabit sürüm ve zaman sınırı

Veri seti kimliği ve hash'i operasyonel metadata ile sayısal ayrıntı arasında eşleştirilir. Yayımlanmış setin manifest hash'i URL'de `expectedManifestHash` olarak korunur ve oyuncu-gün ayrıntısı isteğine taşınır. Açıkça istenen manifest farklıysa yeni sürüme sessiz geçiş yapılmaz. Set, gün veya oyuncu seçimi değiştiğinde eski ayrıntı yeni seçim için kullanılmaz.

Manifest içermeyen eski bir bookmark, setin kendi GET yanıtı doğrulandıktan sonra o setin manifest'ine replace ile sabitlenir. Sayısal okuma ancak yayımlanmış metadata, sabit manifest ve hazır gün birlikte doğrulanınca yapılır. Yanıtın `historical-model-read-v1` sürümü; dataset/source/snapshot/reference/profile kimlik ve hash'leri; yayın sahibi/zamanı; kapsam ve beklenen sayımlar; oyuncu/gün kimliği doğrulanır. Dört pencere ve iki yarı şekli, 5/10/20 yarı ömürleri ve `<D` tarih sınırı da kontrol edilir.

Oyuncu liste satırı ile ayrıntının kayıt/girdi/sonuç/annual kart kimlikleri çelişirse ayrıntı gizlenir. Bu reddedilmiş yanıt, çelişkili satır başka sayfaya geçti diye tekrar görünmez; yeni doğrulanmış ayrıntı okuması veya açık yenileme gerekir. Geçerli bir off-page oyuncu bookmark'ı ise yalnız listede bulunmuyor diye reddedilmez.

`asOfDateExclusive=D`, yalnız **D gününden önceki maçlarla** hazırlanmış durumu gösterir. D gününün maçları, hedef maçın ilk yarısı veya gelecekteki gerçek sonuç etiketleri bu veriye eklenmez. Görünen oyuncu adı güncel görüntüleme etiketi olabilir; yeniden üretilebilir tarihi kaydın kimliği oyuncu/set/gün ve frozen hash'leridir.

`building` veya `failed` setlerin hazır/bekleyen gün metadata'sı incelenebilir. Sayısal oyuncu-gün ayrıntısı yalnız yayımlanmış set kapısından okunur. Bekleyen günün null hedef sayısı veya eksik istatistik sıfıra çevrilmez.

## 3. Gösterilen istatistikler

İlk yarı ve ikinci yarı ayrı seçilir. Sezon içi toplam geçmiş ve son 5/10/20 pencereleri yan yana gösterilir; backend'in sakladığı toplam, maç başı ve yakın maç ağırlıklı maç başı alanları okunur. UI pencere, ağırlık veya yüzde hesabını yeniden çalıştırmaz.

Temel süre, sayı, atış, ribaund, asist, top çalma, blok, top kaybı ve faul sayımlarıyla birlikte geçerli/eksik maç desteği görünür. FT/2P/3P ham, ağırlıklı ve dengelenmiş yüzdeler ayrı gösterilir. Dengelenmiş yüzde, seçili yarı/atış türündeki önceki sabit referansın 20 denemelik desteğini kullanan mevcut profilin sonucudur; eksik referans durumları gizlenmez.

Katılım, ilk beş sıklığı, ikinci yarı süre payı ve yarıya bağlı rol/atış dağılımı oranları pencerelerle birlikte incelenir. Sezon/5/10/20 değerleri gözlenen form/rol farklarını değerlendirmeye yarar; yeni bir nedensel gelişim veya model tahmini üretilmez. Süre toplamı ile üretim toplamı ayrı istatistiklerdir; 36 dakika başına gösterim eklenmez.

## 4. Kalite ve kaynak ayrıntıları

Oyuncunun referans durumu/sezonu, varsa exact annual kart kimliği, dahil/dışlanan kadro gözlemleri, son gözlem/katılımdan geçen günler, takım dönemleri ve veri uyarıları gösterilir. Sabit kart bağlantısı seçili referans yayını/kart kimliğine gider; bugünkü latest karta yönlendirmez.

Kaynak/snapshot, önceki yayın, profil/hesaplayıcı/sayısal sözleşme sürümleri ve hash'ler gerektiğinde açılan kayıt ayrıntısında yer alır. Bunlar model performans özelliği veya gelecekteki sonuç değildir. Hata ve veri eksikliği ayrı açıklanır; `—` bilinmeyen/hesaplanamayan, `0` gerçek sıfırdır.

Pencere/yarı düzeyindeki saklanmış uyarılar da seçili yarı için ayrı açılır ayrıntıda gösterilir. Metriklerde geçerli/eksik maç sayıları; ağırlıklı görünümde varsa etkin maç desteği bulunur. Kişisel annual kart yoksa bu açıkça belirtilir; seçilen sabit yayın yine kendi kimliğiyle incelenebilir. Temel sayım hücrelerinde, gösterimden önceki API değeri title bilgisinde de bulunur.

## 5. GET yaşam döngüsü ve kapsam

İnceleme yalnız mevcut GET endpoint'lerini kullanır. Liste ve alt ayrıntı istekleri sınırlı sayfalarla alınır; oyuncu başına ayrı çağrı döngüsü veya tüm sezonun sayısal sonuçlarını indirme yoktur. Abort ve seçim/istek kimliği denetimi geç yanıtların yeni sürüm/gün/oyuncuyu ezmesini önler. Yenileme pinned sürümü tekrar doğrular; yeni manifest seçmez.

| UI istemcisi | GET yolu |
| --- | --- |
| `historicalDatasets` | `historical-datasets` — sezon/durum ve sayfa filtresi |
| `historicalDataset` | `historical-datasets/{datasetId}` |
| `historicalDatasetDays` | `historical-datasets/{datasetId}/days` — sınırlı sayfa |
| `historicalDatasetDay` | `historical-datasets/{datasetId}/days/{date}` |
| `historicalDayPlayers` | `historical-datasets/{datasetId}/days/{date}/players` — oyuncu ID ve sayfa filtresi |
| `historicalPlayerDay` | `historical-datasets/{datasetId}/days/{date}/players/{playerId}` — beklenen manifest |

Yolların kökü `/api/player-cards` olur. Kimlik ve tarih path parçaları encode edilir; sorgu alanları ilgili metotta izin verilenlerle sınırlandırılır. Alt API'lere UI sayfalaması, üretim anahtarı veya başka sayfanın filtreleri taşınmaz. GET istekleri AbortSignal alır; body/POST eklenmez.

Her kaynak ayrı key ve istek nesli taşır. Üst kaynağın sürüm/kimlik değişimi alt görünümü hemen geçersiz kılar. Bağlantı gidip gelmesi ve açık yenileme yeni okuma epoch'u oluşturur; set yeniden doğrulanmadan eski alt sonuçlar gösterilmez. H1/H2 ve toplam/maç başı/ağırlıklı görünüm değişiklikleri saklanan aynı yanıt üzerinde çalışır; yeni GET veya hesap üretmez. İnceleme için polling eklenmez.

Liste, veri seti, gün ve oyuncu başlıkları ile kontrol alanları etiketlidir; sonuç başlıklarına klavye odağı taşınır. Kaydırmada masaüstünde 22 px, mobil sabit menü altında 74 px pay bırakılır. Tablolar klavyeyle odaklanabilen kendi yatay kaydırma bölgesindedir; sayfanın tamamı genişlemez. Sayı tabloları, kalite mesajları ve renk dışında metinle de okunabilen durumlar kullanılır.

Backend hesapları, veritabanı şeması, üretim kuyruğu ve 16. adımın açık POST yönetimi değiştirilmez. İnceleme, sayfa yenileme ve filtreleme üretim başlatmaz. Gerçek bir haftalık eşitlik/performans pilotu 18. görevde kalır.

## 6. Doğrulama kaydı

Son kaynaklarla 1 Kasım 2026 tarihinde, kurulu Node **24.11.1** kullanılarak şu kontroller tamamlandı; yeni bağımlılık kurulmadı.

```sh
node --test tests/*.test.js
node node_modules/vite/bin/vite.js build
```

| Kontrol | Sonuç |
| --- | --- |
| Tüm UI testleri | **158/158 geçti**; 0 hata/skip. Önceki 146 teste 12 inceleme kontrolü eklendi. |
| Yeni kontroller | URL roundtrip ve bağımsız sayfalar, altı abort edilebilir GET, izinli filtreler, eski sürüm, manifest çakışması, tam frozen provenance, dataset/gün/oyuncu kimliği, 4 pencere/2 yarı ve scope eşleşmesi, geçmiş tarih sınırı, null/0, eksik annual/boş sezon, building/pending ve hata/gecikme fixture'ları. |
| Derleme | Vite 8.3.4, **76 modül**, başarılı; boyut uyarısı yok. Ana JS **479,82 kB / gzip 131,08 kB**; ayrı tarihsel ekran JS **78,40 kB / gzip 19,37 kB**, CSS **8,10 kB / gzip 1,74 kB**. |
| Doğrudan bağlantı | Dataset `#831`, 22.10.2025, oyuncu `#5001` bağlantısı kendi manifest'ine replace ile sabitlendi; doğru başlık ve dört pencere açıldı. |
| İstatistik gösterimi | Aynı kayıtta H1 maç başı sayı **23**, H2 **28**, H2 ağırlıklı **25,2** gösterildi. FT isabet **0**, faul **—** ve geçerli/eksik destekleri ayrı kaldı. İlk gösterim ve H1/H2/mod değişimleri grubunda **19 GET, 1 sayısal ayrıntı okuması, 0 POST**. |
| Üç sayfalama | 31 dataset **25+6**, 36 gün **25+11**, 31 oyuncu **25+6** gösterildi. Seçili dataset/gün/oyuncu mevcut sayfanın dışında kaldığında aynı kayıt görünür kaldı. |
| Eski sürüm | UI'dan `#801` seçilip aynı gün/oyuncu açıldığında kendi manifest'i ve H1 maç başı sayı **20** korundu; `#831` sonucuna dönüşmedi. Hazır/eski sürüm/sayfalama kontrol grubunda **41 GET, 0 POST**; fixture yazma sayaçları 0. |
| Eksik referans/geçmiş | `#5031` oyuncusunda **0/0** gözlenen/oynanan geçmiş ve “Önceki sezon kartı yok” açıklandı; kişisel kart varmış gibi gösterilmedi. Bağlantı exact seçili sabit yayını korudu. |
| Yanlış manifest | 64 karakterli farklı explicit manifest URL'de kaldı; uyarı gösterildi ve sayısal ayrıntı GET'i **0**, görünür sayısal tablo **yok**. |
| Yanlış provenance | Sayısal yanıtta profil hash'i değişen fixture reddedildi; önceki başarılı tablo yerine kapsam uyuşmazlığı hatası gösterildi. |
| Hazırlanan set/bekleyen gün | Building `#831` için 24.10.2025 frozen günü **0 kaydedilmiş / — beklenen** ve “Henüz hesaplanmadı” olarak gösterildi. Oyuncu listesi boş açıklaması görünür; bu kontrol grubunda sayısal ayrıntı okuması/POST **0**. |
| Geç yanıtlar | 1.100 ms geciken `#801` seçiminin ardından `#831`, 23.10.2025, `#5002` kaldı. Aynı gün `#5001` ayrıntısı yüklenirken `#5002` seçildi; eski yanıt süresi geçtikten sonra başlık `#5002` olarak korundu. Mock logunda 1 eski set, 1 yavaş `#5001`, 2 hızlı `#5002` ayrıntı isteği ve **0 POST** görüldü. |
| Mobil/erişilebilirlik | 1280×720 ve **390×844** görünüm kontrolü geçti. Mobil belge genişliği **390 px**, sonuç başlığı yaklaşık **74 px** üst payda; 850 px tablo kendi **334 px** alanında kayıyor. Oyuncu ID filtresi klavyeyle `5031` girilerek uygulandı; liste tek satıra indi ve önceki ayrıntı temizlendi. Geçici viewport sıfırlandı. |
| Konsol/doküman | Kontrol edilen sekmede warn/error yok. Yerel Markdown bağlantıları ve iki repo whitespace kontrolü tamamlandı. |

Testler: [historical-inspection.test.js](../../../ui/tests/historical-inspection.test.js). Sentetik kaynak: [mock-historical-inspection.mjs](../../../ui/tests/mock-historical-inspection.mjs); mevcut mock API'ye readonly yönlendirme olarak eklenir. `/__test` senaryoları `historical-inspection-ready`, `building`, `pending`, `delayed`, `error`, `mismatched-dataset`, `mismatched-detail` olur (`historical-inspection-` öneki her birinde kullanılır). Manifest uyuşmazlığı 409, bilinmeyen ID 404, servis hatası 503 olarak da sınanır. Kontrol grupları arasında log sıfırlandığından sayılar ayrı gruplardır; bir toplam olarak sunulmaz.

Tarayıcı kontrolleri `127.0.0.1:5097` sentetik API ve `127.0.0.1:5178` Vite ile yapıldı. Fixture'ın source/dataset/job/player-day yazma sayaçları sıfır kaldı; yanıtlar hazır sentetik metadata ve değerlerdir. Gerçek backend/veritabanına bağlanılmadı, üretim veya cron başlatılmadı. Backend kodu/migration değişmediği için backend paketi yeniden çalıştırılmadı; yeni gerçek DB fingerprint veya gerçek performans/pilot kanıtı iddia edilmez. Hücreler UI formatlamasıyla gösterilir; yeni hesap doğruluğu veya model başarı yüzdesi ölçümü yapılmaz.

17. görev tamamlandı. Sıradaki tek görev **18 — bir haftalık izole eşitlik ve performans pilotu**; bunun test verisi/ortamı ve ölçümleri ayrı teslimde ele alınacaktır.
