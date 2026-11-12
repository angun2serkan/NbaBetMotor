# H2 süre modeli — R01 protokol, test tanımları ve Reports

Tarih: 11 Kasım 2026. Kapsam: kalıcı test tanımları, günlük kronoloji sözleşmesi, Reports liste/detay ve model açıklamaları. Dört öğrenici, kaynak snapshot üretimi ve gerçek test yürütme sonraki adımlarda uygulanacaktır.

12 Kasım güncellemesi: [R02 veri envanteri](h2-sure-modeli-r02-veri-envanteri.md) tamamlandı. Reports artık gerçek envanter raporlarını da listeler; bunlar model eğitimi veya başarı ölçümü değildir. Aşağıdaki boş Reports açıklamaları R01’in ilk kabul tarihini anlatır.

## 1. Onaylanan çalışma kuralları

Bir testin kapsamı 1 Ocak 2023’ten itibaren 2022–2023, 2023–2024, 2024–2025 ve 2025–2026 normal sezonlarıdır. İlk sezon yalnız Ocak ve sonrasında skorlanır; önceki maçları aynı sezonun ilk eğitim/kart geçmişini oluşturur. 2025–2026 ayrı kilitli test değildir.

Her kaynak maç günü D için eğitim satırı yalnız **aynı sezon** ve `GameDate < D` koşuluyla uygundur. Güncel maçın girdisi maç öncesi kartlar ile Q1+Q2’dir. Sezon değişince eğitim havuzu yeniden başlar. Önceki sezonun annual kartı bir özellik olabilir; önceki sezon maçını eğitim satırı yapmaz.

Günlük akış: önceki günlerden öğren → günün maçlarının H1 girdileriyle tahmin üret → tahmini sakla → gerçekleşen Q3+Q4 ile değerlendir → günün tamamlanmış uygun maçlarını sonraki maç gününe ekle. Aynı günün diğer maçları eğitime katılmaz. Kaynak/katalog gününü tarayıcı veya İstanbul takvim günüyle değiştirmeyiz.

Review gerektiren maçlar eğitim, kart geçmişi ve değerlendirmede aynı dışlama politikasına tabidir. Yeni sezonun ilk fit öncesi tahminleri referans kaynağı olarak ayrı işaretlenir; referans formülü R11’de, gerçek eğitim R13’te bağlanır. R01 bu yürütmeyi başlatmaz.

## 2. Test tanımı ile raporun farkı

- **Test tanımı:** Başlık, amaç, model, kart penceresi ve sunucu tarafından sabitlenen protokol. Değişmez kayıttır. Farklı ayar yeni tanım/kimlik oluşturur.
- **Rapor:** Gerçek çalıştırmanın açıklaması, kullanılan tanım ve toplam/sezon sonuçları. Tanımı kaydetmek rapor veya eğitim işi oluşturmaz.
- **Model açıklamaları:** Ridge, Random Forest, CatBoost ve EBM’nin çalışma mantığı ve matematiği; sayısal örnekleri yalnız öğretici varsayımsal hesaplardır.

R01’de yürütücü hazır olmadığı için seçenek yanıtı `executionAvailable=false` döner. Formun eylemi **Test tanımını kaydet**tir. Reports’ta gerçek sonuç yoksa boş durum gösterilir; örnek metrik veya sıfırla doldurulmuş sonuç eklenmez.

## 3. API sözleşmesi

| Yol | Davranış |
| --- | --- |
| `GET /api/models/h2-minutes/options` | Dört model, dört kart penceresi, sabit protokol ve yürütme kullanılabilirliği. |
| `POST /api/models/h2-minutes/test-definitions` | `idempotencyKey`, `title`, `purpose`, `model`, `cardWindow` ile kalıcı tanım oluşturur. |
| `GET /api/models/h2-minutes/test-definitions?page=1&pageSize=25` | Sayfalı tanım listesi. |
| `GET /api/models/h2-minutes/test-definitions/{id}` | Değişmez tanım ve protokol detayı. |
| `GET /api/reports?page=1&pageSize=25` | Yalnız kimlik/başlık ve sayfalama; bütün sonuç payload’ı listeye taşınmaz. |
| `GET /api/reports/{id}` | Gerçek kayıtlı rapor; açıklama, ayarlar, protokol ve sayısal toplam/sezon sonuçları. |

Model anahtarları `ridge`, `random_forest`, `catboost`, `ebm`; kart pencereleri `5`, `10`, `20`, `0` (sezon içi). Tarih, eğitim geçmişi ve yeniden eğitim sınırları formdan keyfi olarak değiştirilemez; sabit protokol sunucuda bağlanır.

Başlık/amaç zorunlu ve sınırlıdır. Aynı anahtar ve aynı içerik aynı tanımı döndürür; aynı anahtar ve farklı içerik 409’dur. Geçersiz seçim 400, olmayan kimlik 404’tür. Yanıtlar cache’lenmez. Genel kullanıma açık rapor yazma veya sonuç uydurma endpoint’i yoktur.

## 4. Kalıcılık ve veri sınırları

Yeni additive migration yalnız test tanımı ve gerçek rapor depolarını ekler. Silinen eski süre modülünün tablo/kodları geri getirilmez. Ham maçlar, kaynak snapshot’ları, kartlar, yayınlar ve tarihsel veri setleri değişmez.

Tanımda normalize başlık/amaç, model, pencere, protokol JSON’u, istek hash’i, idempotency anahtarı ve oluşturulma zamanı bulunur. Rapor, tanıma FK ile bağlanır; payload hash’i ile kimlik/başlık/tanım/protokol uyumu okunurken denetlenir. Eksik ölçüm `null`dur; sıfır değildir. Tamamlanmış/eksik/başarısız gerçek sonuç statüleri ayrıdır.

Günlük ilerleme/checkpoint, dondurulmuş oyuncu-maç tahminleri ve hedef revizyonları gerçek yürütücünün R03/R13 aşamalarında eklenecektir. R01 için kullanılmayan bir kuyruk veya çalışan eğitim işi oluşturulmaz.

## 5. UI akışı

- **Modeller → H2 süre modeli:** R00 ve R01 başlıkları yalnız kendi Aç/Kapat butonlarıyla açılır. R01 günlük protokolü ve kapsamı sade biçimde gösterir.
- **Yeni test tanımı:** Başlık, açıklama, model ve kart penceresi; sabit kapsam/kurallar görünür. Kaydetme sonrası tanım kalıcı listeden ve kendi detayından açılır. Yenileme kaydı kaybettirmez; başarısız istek yeniden denenebilir.
- **Reports:** Satırda yalnız başlık ve detay butonu. Seçilen rapor modalda açılır; amaç, ayarlar, toplam ve sezon metrikleri görünür. Modal Esc/Kapat ile kapanır, klavye odağı içeride kalır ve kapanınca açan kontrole döner.
- **Model açıklamaları:** Dört model butonla seçilir; ilgili modelin denklemleri, sembolleri, mantığı, temsili hesabı, avantajları ve sınırları gösterilir. Ortak semboller ayrı butonla açılır.
- **Checklist:** R01/R17 metinleri yeni kararlara göre güncellenir. UI tikleri kullanıcının tarayıcıdaki elle yönetilen ilerlemesidir; bu sürüm mevcut tikleri otomatik değiştirmez. Repo checklist’inde kabul kanıtıyla R01 tamamlanır.

## 6. Matematik sayfasının kapsamı

- Hedef `y = Q3Seconds + Q4Seconds` ve özellik vektörü `x`: geçmiş kartlar + güncel H1.
- Ridge: `ŷ = β0 + Σ βj zj`; eğitim geçmişiyle standartlaştırma; ortalama kare hata + `λΣβj²`, serbest başlangıç terimi.
- Random Forest: `ŷ = (1/T) Σ ht(x)`; örnek/özellik rastgeleliği ve yaprak tahmini.
- CatBoost: `Fm(x) = Fm-1(x) + ηhm(x)`; kayıp/karmaşıklık, kategorik bilgi ve geleceğe kapalı dönüşüm. Ordered boosting, dış kronolojik değerlendirme yerine geçmez.
- EBM: `ŷ = β0 + Σfj(xj) + Σfjk(xj,xk)`; seçilmiş ikili etkileşimler. Katkı grafiği nedensellik kanıtı değildir.

Her formül native MathML ve okunabilir açıklamayla gösterilir. Ham tahmin ile R11’de uygulanacak ortak takım süre tahsisi ayrıdır. Öğretici örnekler gerçek eğitim veya test sonucu gibi sunulmaz.

## 7. Kabul ve doğrulama kaydı

R01’in kabulü; gerçek API/DB üzerinden tanım oluşturma, tekrar/idempotency, geçersiz istek, kronoloji kuralları, Reports detay okuma ve UI akışlarının doğrulanmasına dayanır. Rapor modalının sayısal testi yalnız görev için oluşturulan izole DB’deki fixture ile yapılır; ana DB’ye örnek rapor bırakılmaz.

R01 tamamlandı. Migration `20261111192233_AddH2MinutesStudyDefinitions` yerel geliştirme DB’sine **11 Kasım 2026 19:29 UTC**’de uygulandı. Yalnız `ml.h2_minutes_test_definitions` ve `ml.h2_minutes_reports` eklendi. İşlem öncesi/sonrası 66 mevcut tablo karşılaştırıldı: 65 uygulama tablosunun sayısı değişmedi, yalnız migration geçmişi 27’den 28’e çıktı. Yeni iki tabloda başlangıçta sıfır kayıt var; eski `second_half_minutes_*` tabloları geri gelmedi.

| Kontrol | Sonuç |
| --- | --- |
| Tam backend solution build | 0 hata, 0 uyarı |
| İzole gerçek HTTP/PostgreSQL paketi | 110 kontrol; 17 saf kronoloji/kapsam kontrolü dahil |
| Kalan çevrimdışı backend paketi | 3.935 sayılı kontrol ve ek depth-chart/turnover kontrolleri geçti |
| EF pending model changes | Yok |
| UI testleri | 203/203 geçti |
| Production UI build | Başarılı; 95 modül |
| Gerçek API/DB ile Chromium akışı | 23 yeni API çağrısı, sayısal rapor ve dört sezon detayı, konsol hatası yok |
| Masaüstü / 390px mobil | Form, modal ve MathML görüntülemesi doğrulandı; yatay sayfa taşması yok |
| Diff ve doküman bağlantıları | Kontrol edildi |

Tarayıcı senaryosu, backend’in kaydı tamamlayıp yanıtın istemciye ulaşmadığı durumu da sınadı: aynı istek anahtarıyla tekrar tek tanım oluşturdu. Yenileme ve doğrudan modal bağlantısı kayıtları korudu. Tanım kaydı Reports sayısını artırmadı. Rapor listesi yalnız başlık + buton gösterdi; modal, izole DB’deki kayıtlı amaç, fixture metrikleri ve dört sezonu okudu.

Bu sayısal rapor yalnız geçici doğrulama DB’sindeydi ve arayüzde açıkça fixture olarak işaretlendi; bir öğrenici çalışmasının sonucu değildir. Ana DB’ye örnek tanım/rapor eklenmedi. Tarayıcı kontrolünde ortak health ve aktif scrape durumu test hostundan ayrıldı; yeni H2/Reports isteklerinin tamamı gerçek controller/servis/PostgreSQL hattını kullandı. Göreve ait API host’u durduruldu, geçici DB’ler kaldırıldı.

Yerel doğrulama çıktıları: `/private/tmp/h2-r01-main-migration-verification.json`, `/private/tmp/h2-r01-real-browser-result.json`. Ekran görüntüleri `/private/tmp/h2-r01-real-*` ve `/private/tmp/h2-r01-methods-*` altındadır; bunlar repo model sonucu arşivi değildir.

Çalışan eski backend süreci yeni controller’ları kendiliğinden yüklemez; uygulamayı kullanmak için backend yeniden başlatılmalıdır. Gerçek test başlatma/eğitim bu sürümün kapsamı değildir; Reports ilk gerçek sonuçlar üretilene kadar boş kalır. Sıradaki geliştirme R02’dir.
