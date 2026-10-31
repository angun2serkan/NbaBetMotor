# Tarihsel oyuncu veri seti: UI seçim ve önizleme ekranı

Tarih: 31 Ekim 2026

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 15. görevinin geliştirme mantığını açıklar. Önceki [salt okunur API'ler](tarihsel-oyuncu-veri-seti-salt-okunur-api.md) kullanılır. [Üretim yönetimi API'leri](tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) backend'de hazırdır; bu teslimde UI'dan başlatma, iptal veya retry bağlanmaz.

Ekranın işi, hedef sezon ve önceki sabit yayın seçimini açıkça kurmak; tarih kapsamının kaynak hazırlığını, maç günlerini ve beklenen oyuncu-gün hacmini göstermektir. Oyuncu-gün hesabı, kaynak dondurma veya model eğitimi yapılmaz. Üretim takibi 16, veri seti ve oyuncu-gün incelemesi 17. görevlerdedir.

## 1. Sayfa ve mevcut navigasyon

Yeni hash rotası `#/player-cards/historical` olur. Oyuncu kartlarının sabit sezon ve günlük durum sekmelerine tarihsel veri setleri sekmesi eklenir. Sayfa başlığı ve Sidebar'ın oyuncu kartları aktif durumu aynı rotayı tanır; mevcut annual/daily derin bağlantıları korunur.

Temel UI dosyaları:

- [HistoricalPlayerCardsPage.jsx](../../../ui/src/pages/HistoricalPlayerCardsPage.jsx): seçim formu, seçenek/önizleme istekleri ve kapsam görünümü.
- [historicalCards.js](../../../ui/src/historicalCards.js): tarih/seçim doğrulaması, seçim kimliği, önizleme eşleşmesi ve kapsam anlamları.
- [historicalCards.css](../../../ui/src/historicalCards.css): bu sayfanın düzeni ve dar ekran uyarlamaları.
- [routes.js](../../../ui/src/routes.js), [App.jsx](../../../ui/src/App.jsx), [PlayerCardTabs.jsx](../../../ui/src/components/PlayerCardTabs.jsx) ve [Sidebar.jsx](../../../ui/src/components/Sidebar.jsx): mevcut navigasyona bağlantı.

Yeni sayfa mevcut panel, form, notice, metrik, tablo ve pagination dilini kullanır. Oyuncu kartları ekranları ayrı görevlerini korur; tarihsel seçim günlük üretimin tarih filtresi olarak sunulmaz.

## 2. Kullanılan iki tarihsel GET

[API istemcisine](../../../ui/src/api.js) iki okuma metodu eklenir:

| UI metodu | HTTP yolu | Amaç |
| --- | --- | --- |
| `historicalCardOptions(filters, signal)` | `GET /api/player-cards/historical-options` | Sezonlar, kaynak/set sayımları ve seçili sezonun sayfalı önceki annual yayınları |
| `previewHistoricalCards(filters, signal)` | `GET /api/player-cards/historical-jobs/preview` | Exact sezon/referans/tarih seçiminin güncel kaynak önizlemesi |

Options yalnız `seasonEndYear`, `page`, `pageSize`; preview yalnız `seasonEndYear`, `referencePublicationId`, `fromDate`, `toDate` parametrelerini taşır. UI sayfalama veya başka sayfanın kayıt kimlikleri kaynak önizlemesine eklenmez. İstekler AbortSignal alır; body veya POST yöntemi gönderilmez.

Uygulamanın genel bağlantı ve aktif iş kontrolleri ayrıca mevcut GET yollarını kullanabilir. Yeni tarihsel ekranın bu teslimdeki iş akışı yalnız seçenek ve önizleme okumalarıdır. Sayfa açılması, seçim değiştirme, sayfa yenileme veya geri/ileri navigasyonu bir üretim isteği oluşturmaz.

## 3. Seçim, sabit referans ve URL

URL'de saklanan alanlar şunlardır:

| Alan | Anlam |
| --- | --- |
| `seasonEndYear` | Hedef tarihsel sezon |
| `referencePublicationId` | Hemen önceki sezonun açıkça seçilmiş tam annual yayını |
| `fromDate`, `toDate` | Önizleme için kapsayıcı tarih aralığı |
| `referencePage` | Önceki yayınların sayfası; varsayılan 1 |
| `page`, `pageSize` | Önizlemenin maç günü tablosunun sayfası ve boyutu; varsayılan 1/25 |

Route normalizasyonu pozitif/safe kimlikleri ve gerçek ISO takvim tarihlerini kullanır. Tarihsel yıl aralığı 1947–9998 olur. Geçersiz değerler bozuk veya sınırsız API okumalarına dönüşmez. Sayfanın URL alanları diğer oyuncu kartı rotalarının job/card/state alanlarını taşımaya başlamaz.

Seçim tamamen boşsa uygun tamamlanmış sezon başlangıç tercihi olarak kullanılabilir. Önceki annual yayın otomatik seçilmez; seçimin kimliği kullanıcıda kalır. Sezon değişimi bağlı referans ve tarih kapsamını yeniler. Varsayılan tam kapsam önceki yılın 1 Ekim günü ile hedef yılın 30 Eylül günü arasındadır. Backend'in açık üst sınırı hedef yılın 1 Ekim günüdür; form doğrulaması backend sezon sınırını korur.

Mevcut sezon seçeneklerde görülebilir fakat `IsPastSeason=false` olduğu için tarihsel önizleme seçiminde kullanılamaz. Backend bağlantısı, geçerli geçmiş sezon, pozitif referans kimliği ve sıralı/sezon içi tarihler doğrulanmadan preview isteği gönderilmez.

Referanslar 25 kayıtlık backend sayfalarıyla okunur. Bir yayının geçerli kimliği başka sayfada bulunabilir. Kullanıcının seçtiği veya URL ile getirdiği kimlik yalnız mevcut sayfada görünmüyor diye silinmez ve latest yayınla değiştirilmez. Bütün referans sayfaları otomatik taranmaz. Exact referansın doğru sezon/tam yayın/uyumluluk kontrolü backend önizlemesinde de yapılır.

Hiç uygun önceki yayın yoksa kaynak hazırlığına geçilemez. Ekran, desteklenen yıl aralığındaysa ilgili önceki sezonun sabit kart ekranına bağlantı verir; o sayfaya gitmek üretim başlatmaz. En eski 1947 hedefi için 1946'ya yanlış bağlantı üretilmez. Kaynak veya referans eksikliği sıfır istatistik gibi gösterilmez.

## 4. Geç gelen yanıtlar ve önizleme kimliği

Önizleme, yalnız ekranda seçili şu anahtara ait olduğunda geçerli görünür:

```text
seasonEndYear + referencePublicationId + fromDate + toDate
```

Backend yanıtındaki `scope` aynı alanlarla eşleştirilir. Seçimle uyuşmayan yanıt yeni seçim için başarılı kapsam gibi sunulmaz.

Options/referans sayfası ve preview istekleri ayrı yaşam döngüleridir. Sezon veya referans sayfası değişince ilgili seçenek isteği; sezon/referans/tarih seçimi değişince preview isteği iptal edilir. Yanıt uygulanmadan iptal ve istek/seçim kimliği kontrol edilir; böylece önceki sezonun veya önceki sayfanın geç yanıtı ekrandaki yeni durumu ezmez. Referans sayfasında gezinmek seçili yayın kimliğini değiştirmez; gün tablosunda gezinmek de kaynak kapsamı seçimini değiştirmez.

Form değişirken önceki önizleme güncel seçimden ayrılır ve gizlenir. Kullanıcı aynı seçimi yeniden kontrol ederse önceki preview isteği de geçersizleşir. Ekranı yenileme veya bağlantı kopması eski kaynak doğrulamasını kendiliğinden güncel kabul etmez. Yeniden bağlantıda seçenekler tekrar okunabilir; kaynak kontrolü açık form eylemiyle yapılır.

Önizleme çağrısı yalnız kullanıcının “Kapsamı kontrol et” eylemiyle yapılır. Yavaş okuma sırasında formun yeni seçim yapabilmesi, eski isteğin iptal edilmesini sağlar. Yüklenme, seçenek hatası ve önizleme hatası birbirinden ayrı gösterilir; hata eski başarılı önizlemenin yeni seçim için kullanılmasına yol açmaz.

## 5. Seçili kapsam ile tüm sezon kaynağının ayrılması

Backend önizlemesi iki ayrı kapsam taşır. Bunlar UI'da aynı “maç sayısı” gibi etiketlenmez:

| Alan | Kapsam |
| --- | --- |
| `coverage.days` | Yalnız seçilmiş tarih aralığındaki gerçek maç günleri |
| `coverage.matchDayCount` | Seçili aralıktaki maç günü adedi |
| `coverage.expectedPlayerDayCount` | Seçili günlerde hazırlanacak oyuncu-gün toplamı |
| Günlerdeki `gameCount` toplamı | Seçili aralıktaki maç sayısı |
| Günlerdeki `excludedGameCount` toplamı | Seçili aralıkta inceleme nedeniyle dışlanan maç sayısı |
| `seasonGameCount`, `includedSeasonGameCount`, `excludedSeasonGameCount` | Ortak kaynak sezonunun tamamındaki maç kapsamı |
| `observationCount`, `seasonRosterPlayerCount` | Ortak kaynak sezonunun tamamındaki gözlem/oyuncu kimliği kapsamı |

Seçili aralığın özetleri ayrı, sezon kaynağının tamamına ait sayımlar ayrı gösterilir. Bir haftalık seçimde tüm sezonun 1.000'den fazla maçı seçilmiş gibi sunulmaz. Gün tablosu önizlemenin hazır metadata dizisinden istemcide 25/50/100 satırlık sayfalarla gösterilir; bütün oyuncu-gün sayısal sonuçları yüklenmez. URL veya geri/ileri navigasyonu mevcut önizlemenin son sayfasını aşarsa sayfa replace ile geçerli son sayfaya alınır; bu düzeltme yeni preview isteği oluşturmaz.

Her günün `playerCount` değeri o günün maçlarında oynayan oyuncu sayısı değildir. Önceki annual yayındaki oyuncular ile `D` gününden önce gözlenen oyunculardan oluşan tarihsel evrendir. Aynı gün ve gelecekteki roster gözlemleri bu evrene taşınmaz. Bu ekran model özelliklerini göstermese de sayıların zaman anlamı korunur.

`CanCapture=true`, seçili kaynak kapsamının dondurulabileceğini belirtir. Veri setinin veya oyuncu kartlarının hesaplanıp yayımlandığı iddiası değildir. Mevcut source/snapshot kimliği varsa salt okunur bilgi olarak gösterilebilir; UI GET sırasında yeni source üretmez. Önizleme kaynağının teknik hash ve kimlikleri gerektiğinde açıklama ayrıntısında yer alır; kaynak seçimi oyuncu performans özelliği değildir.

Null değer `—`, gerçek sıfır `0` olarak korunur. Kaynak kalite veya hazırlık engeli varsa backend'in mesajı, uyarıları ve varsa hata kodu gösterilir. `waiting_source` ile veri kalitesi nedeniyle engellenen durum aynı başarılı hazır duruma çevrilmez.

## 6. Erişilebilirlik ve dar ekran

Form alanları görünür etiketlere sahiptir. Yeni sekmede `aria-current`, yüklenme/sonuç bildirimlerinde status ve hatalarda alert anlamı kullanılır. Renk tek başına durumun açıklaması değildir. Kapsam bilgisi metin ve sayılarla okunabilir; klavye ile referans seçimi ve sayfalama yapılabilir.

Önizleme geldiğinde başlığa klavye odağı taşınır ve sonuç görünür alana kaydırılır. Masaüstünde 22 px, mobil menünün sabit düğmesi bulunan 800 px ve altındaki ekranlarda 74 px üst pay bırakılır. Böylece uzun referans listesinin ardından sonuç ekran dışında veya menü düğmesinin altında kalmaz.

Sekmeler ve seçim alanları dar ekranda tek kolona geçebilir. Özet kutuları ve aksiyonlar sarılır; uzun kimlik/hash metinleri sayfa taşmasına yol açmaz. Gün tablosu gerektiğinde kendi kaydırma alanında kalır. Mobil düzen tüm uygulamayı yatay kaydırmaya zorlamamalıdır.

Bu teslim yalnız seçim ve önizlemeyi kapsar. Çalışma geçmişi/polling, üretim başlatma, iptal/retry ve belirsiz POST tekrarları 16. görev; set → gün → oyuncu istatistik incelemesi 17. görevde bağlanacaktır. Gerçek üretim pilotu kullanıcı tarafından sonraki aşamada başlatılacaktır.

## 7. Doğrulama kaydı

Son kod ve mobil CSS düzeltmeleriyle 31 Ekim 2026 tarihinde aşağıdaki kontroller tamamlandı. Vite 8 için ortamda kurulu Node **24.11.1** kullanıldı; bağımlılık kurulmadı veya sürümü değiştirilmedi.

```sh
node --test tests/*.test.js
node node_modules/vite/bin/vite.js build
```

| Kontrol | Sonuç |
| --- | --- |
| Tüm UI testleri | **128/128 geçti**, hata/skip yok. |
| Yeni tarihsel testler | 12 test: URL ve bağımsız sayfalama, takvim/sezon sınırı, explicit/off-page referans, exact scope, seçili aralık–tüm sezon ayrımı, null/0, GET parametreleri/AbortSignal ve sentetik hazır/eksik/engelli/gecikmeli yanıtlar. |
| Üretim derlemesi | Vite 8.3.4 ile başarılı; 68 modül. JS 492,57 kB / gzip 133,63 kB; CSS 30,23 kB / gzip 6,88 kB. |
| Masaüstü tarayıcı | 1280×720 görünümde yeni sekme, aktif navigasyon, otomatik referans seçilmemesi, klavyeyle tarih değişimi, kapsam kontrolü ve odak/kaydırma doğrulandı. |
| Referans ve gün sayfaları | 31 yayının 25+6 sayfalanması; ikinci sayfadaki `#2601` seçiminin ilk sayfaya dönünce korunması ve önizlenmesi; 36 günün 25+11 gösterimi doğrulandı. Aynı kapsamda URL `page=999`, yeni preview GET'i olmadan `page=2` olarak düzeltildi. |
| Seçim ve geç yanıt | Seçim değişimi ve geri/ileri gezinmede eski önizleme gizlendi. 1.100 ms geciken `#2601` yanıtı daha hızlı `#2631` sonucunu değiştirmedi. Yanlış scope dönen yanıt hata olarak gösterildi, önizleme yayımlanmadı. |
| Kapsam anlamı | 22–24 Ekim sentetik seçimi: **3 gün, 6 maç, 1 dışlanan, 5 dahil edilen, 1.743 oyuncu-gün**. Ayrı sezon ayrıntısı: **1.230 maç, 29.800 gözlem, 690 oyuncu**. Oluşturulmamış source ile mevcut `#601` snapshot ayrı gösterildi. |
| Eksik veri ve hata | Eksik önceki yayında uyarı ve sabit kart ekranına yönlendirme; kalite engelinde bilinmeyen kapsam açıklaması; HTTP 503'te okunabilir hata ve devre dışı kontrol düğmesi doğrulandı. Seçenekleri yenile ile hata sonrası okuma tekrar çalıştı. |
| Mobil tarayıcı | 390×844 görünümde belge genişliği **390 px**; dış yatay taşma yok. Tarihler ve sekmeler tek kolonda, özetler iki kolonda. 540 px gün tablosu kendi 334 px alanında kaydırılabiliyor. Sonuç başlığı 74 px üst payla menü düğmesinin altında kalmıyor. Geçici viewport ayarı kontrol sonunda sıfırlandı. |
| Tarayıcı konsolu | Kontrol edilen sekmede warn/error kaydı yok. |
| Yazma yapılmaması | İlk açılışta preview çağrısı 0; ilk seçim/sayfalama kontrol grubunda 80 isteğin tamamı GET, yalnız 3 açık preview. Son mobil/masaüstü kontrol grubunda 16 istek, 3 açık preview, **0 POST**. Kontrol grupları arasında sentetik istek kaydı sıfırlandı; sayılar ayrı gruplara aittir. |

Test dosyaları: [historical-player-cards.test.js](../../../ui/tests/historical-player-cards.test.js), [mock-historical-cards.mjs](../../../ui/tests/mock-historical-cards.mjs). Sentetik mock yalnız okuma cevapları üretir; testlerde üretim isteği reddedilir ve source/dataset/job/player-day sayaçlarının sıfır kaldığı doğrulanır.

Tarayıcı kontrolü gerçek backend yerine `127.0.0.1:5097` sentetik API ve `127.0.0.1:5178` Vite üzerinden yapıldı. Gerçek veritabanına bağlanılmadı; backend kodu, migration veya gerçek kaynak/veri seti/oyuncu-gün kaydı değiştirilmedi. Bu adım için yeni veritabanı sayımı veya fingerprint kanıtı iddia edilmez. Backend testleri yeniden çalıştırılmadı; değişiklik UI ve dokümantasyonla sınırlıdır.

15. görev tamamlandı. Sıradaki 16. görev, mevcut üretim API'lerinin açık başlatma ve iş takibi akışını UI'a bağlamaktır.
