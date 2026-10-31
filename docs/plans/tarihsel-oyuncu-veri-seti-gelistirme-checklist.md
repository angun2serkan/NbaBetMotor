# Tarihsel oyuncu veri seti geliştirme checklist'i

Tarih: 29 Ekim 2026

Son güncelleme: 31 Ekim 2026

Durum: **1–9. görevler tamamlandı.** Kaynak, hesap ve atomik günlük saklamaya kalıcı sezon isteği kuyruğu eklendi. İş; frozen kaynak, önceki annual yayın, profil, dataset ve beklenen maç günlerine sabitlenir. 78 yeni kuyruk kontrolü ve bütün backend/API paketi geçti. Gerçek kaynak, dataset, iş veya oyuncu-gün üretimi yapılmadı. Sıradaki görev 10'dur; tarihsel işi çalıştırma/kurtarma, set yayını ve tarihsel API/UI sonraki görevlerdir.

İlgili plan: [Oyuncu kartları geliştirme planı](oyuncu-kartlari-gelistirme-plani.md). Mevcut altyapı: [günlük üretim yönetimi](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md), [saf hesaplama](../architecture/oyuncu-kartlari-saf-hesaplama.md), [veritabanı](../architecture/oyuncu-kartlari-veritabani.md), [sabit sezonların UI yönetimi](../architecture/oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md).

## Amaç ve çalışma biçimi

Model geliştirilmeden önce, hedef sezonun her maç gününde o tarihte bilinen oyuncuların sezon içi durumlarını hazırlayıp kalıcı saklamak. Örnek: 2023–2024 sezonu veri seti, 2022–2023'ün belirli sabit sezon yayınına bağlanır. Model denemeleri hazır oyuncu-gün durumlarını okur; her backtestte 5/10/20 pencereleri yeniden hesaplanmaz.

Varsayılan çalışma turunun kapsamı bir checklist görevidir; kullanıcı açıkça birden fazla görev isterse belirtilen görevler bağımlılık sırasıyla birlikte tamamlanır. Kullanıcı önce 1–3, ardından 4–5 ve 6–8. görevleri birlikte, sonrasında 9. görevi ayrı istedi. Görevin gerekli doğrulaması ve doküman kaydı aynı göreve dahildir. Sonraki göreve eksik kalan bağımlılıklar taşınmaz; bitişte tamamlanan madde, kanıtı ve sıradaki tek madde bildirilir. Bütün DB/backend/UI akışı tek geliştirmeye toplanmaz.

Kutular yalnız kabul ölçütü doğrulandıktan sonra işaretlenir. Mevcut günlük altyapıda benzer bir özellik bulunması, yeni tarihsel veri seti görevini kendiliğinden tamamlamaz. Bir görev beklenenden büyük çıkarsa kod yazmadan önce küçük alt görevlere bölünür; yeni bir kapsam eklenmez.

Bu checklist model eğitimi, tahmin üretimi, başarı yüzdesi hesabı veya cron etkinleştirmesi içermez. Gerçek tarihsel üretimi kullanıcı UI'dan başlatır. Geliştirme doğrulamaları sentetik girdiler ve izole test veritabanları kullanır.

## Korunacak kararlar

- Kayıt birimi **veri seti sürümü + canonical oyuncu + NBA kaynak takvimindeki maç günü** olur. Sezonun maç günleri, lig genelindeki doğrulanmış normal sezon takviminden seçilir; yalnız oyuncunun oynadığı günler değildir. Maç olmayan takvim günleri çoğaltılmaz. İnceleme dışlaması maç/tarih/oyuncu kataloğunu silmez.
- Bir `D` gününün durumu yalnız `GameDate < D` gözlemlerinden hesaplanır. Aynı günün bütün maçları gün başındaki ortak geçmişi kullanır. Günün maçları sonraki günün geçmişine eklenir. Gün içi sıra veya maç saati bu geliştirmede tahmin edilmez.
- Oyuncu evreni önceki sabit yayının oyuncuları ile `D` gününden önce gözlenen hedef sezon oyuncularından kurulur. Sezon sonu oyuncu/kadro listesi erken günlere taşınmaz. Hedef maçın ilk yarısında ilk kez görülecek oyuncu için eksik geçmiş açıkça temsil edilir; sonraki maçlarından geriye veri taşınmaz.
- Önceki sezon sayımları hedef sezon toplamlarına eklenmez. Sabit annual yayın kimliği veri seti sürümünde sabitlenir; kartın kendisi her güne kopyalanmaz. Referansta olmayan oyuncu geçerli bir eksik referans durumudur.
- H1/H2, toplam/maç başı, 5/10/20 pencereleri, aynı yarı ömürler ve 20 denemelik isabet dengelemesi korunur. Oynanan maç penceresi ile kadro/katılım gözlemi penceresi ayrı tutulur. Eksik, DNP, gerçek sıfır ve review dışlaması karıştırılmaz. Yaş ve per-36 eklenmez.
- Aynı oyuncunun aynı kaynak tarihinde birden fazla maç/kadro gözleminin sırası belirsizse mevcut günlük belirsizlik kuralı korunur; `GameId` üzerinden sıra uydurulmaz.
- Sezonun ham girdisi kaynak sürümünde bir kez dondurulur. Oyuncu-gün kayıtları ortak kaynağı ve tarih sınırını referanslar; her güne bütün ham geçmiş yeniden yazılmaz. Tam sezon kaynak havuzunda gelecekteki maçın bulunması, günlük hesaplayıcının onu kullanmasına izin vermez. Mevcut günlük snapshot/yayın korumaları gevşetilmez.
- Aynı kaynak, sabit yayın, profil ve hesaplayıcıyla tekrar üretim kopya sonuç yaratmaz. Teknik yeniden deneme aynı frozen kaynağı kullanır. Kaynak/review/hesap kuralı değişikliği yeni veri seti sürümü oluşturur; yayımlanmış set değiştirilmez.
- Hedef maçın ilk yarısı gelecekteki model örneğinde ayrı girdi, ikinci yarısı ayrı hedef veridir. İkisi geçmiş oyuncu-gün durumuna karışmaz. Maç sonu katılımı, devrede bilinen kadro veya oynama olasılığı gibi sunulmaz.

## Küçük görevler

Bağımlılık sırası aşağıdaki numaralardır. Her satır ayrı teslimdir; görev 0 onay kaydıdır. Yeni tablolara/portlara kesin isim vermek ve mevcut yapılarla eşlemek görev 2'nin çıktısıdır.

| Durum | No | Görev | Tamamlanma ölçütü |
| --- | --- | --- | --- |
| [x] | 0 | Tasarım ve çalışma biçimi onayı | Kullanıcının kalıcı oyuncu-gün veri seti ve küçük görevlerle ilerleme onayı kaydedildi. |
| [x] | 1 | Oyuncu-gün veri sözleşmesini netleştir | Alanlar, anahtar, zaman sınırı, oyuncu evreni ve kalite durumları yazılıdır. Sezonun ilk günü, yeni oyuncu, DNP ve az veri örnekleriyle [sözleşme](../architecture/tarihsel-oyuncu-veri-seti-sozlesmesi.md) hazır; hesap kuralları değişmedi. |
| [x] | 2 | Mevcut yapılarla şema eşlemesini hazırla | Ortak raw snapshot kullanımı, sekiz tablo, kaynak/ref ayrımı, tipli kolonlar, JSON sınırı ve PK/FK/indexler [şema belgesinde](../architecture/tarihsel-oyuncu-veri-seti-veritabani.md) tamamlandı. Mevcut 14 ML tablosunun sözleşmeleri korundu. |
| [x] | 3 | Veritabanı altyapısını ekle | Domain/EF, migration ve soy bağı/seal korumaları eklendi. 55 yeni izole PostgreSQL kontrolü ve mevcut paket geçti; build 0 uyarı/0 hata, model uyumlu. Migration yerel DB'ye uygulandı; önceki 46 tablo/14 view korundu, sekiz yeni tablo boş. Üretim servisi veya UI eklenmedi. |
| [x] | 4 | Sezon kapsamı önizleme hizmetini hazırla | Takvim, maç günleri, önceki yayın ve sıkı `<D` oyuncu evreni aynı salt okunur transaction'da doğrulanır. Kaynak sorunları kodlu durumlarla bildirilir; profil, kaynak, iş veya sonuç yazılmaz. [Hizmet belgesi](../architecture/tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md); 41 yeni izole kaynak kontrolü ve mevcut paket geçti. |
| [x] | 5 | Sezon kaynağını tek sefer dondur | Ham snapshot ve frozen maç/roster kataloğu tek transaction'da seal edilir. Aynı hash'li kaynak tekrar kullanılır; değişen kanıt yeni sürüm olur. Referanssız ilk capture, eşzamanlı tekrar, hata/iptalde tam rollback ve eski kaynağın korunması izole testte doğrulandı. Gerçek kaynak/oyuncu-gün üretilmedi; migration gerekmedi. |
| [x] | 6 | Ortak kaynaktan tek gün hesapla | Frozen snapshot ve seçili annual kartlar toplu/salt okunur yüklenir. Bağımsız tek gün hesabı mevcut hesaplayıcıyı kullanır; evren, kapsam ve istatistikler katı `<D` sınırındadır. İlk gün, yeni oyuncu, DNP, unknown, null/0, review ve sonradan canonical düzeltmesi doğrulandı. [Hesaplama ve saklama belgesi](../architecture/tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md). |
| [x] | 7 | Kronolojik hesaplamayı ilerlemeli yap | Sezon yeterli toplamları, bağımsız en fazla 20 roster/Played tamponu, sorunlar ve takım dönemleri taşınır. 128 günlük karma ve 75 günlük kesirli dakika dizilerinde birebir sonuç eşitliği; 478 kontrol geçti. Ham gözlemler tekrar okunmaz/projekte edilmez; dakika için yalnız kompakt decimal katkıları mevcut sırayla toplanır. |
| [x] | 8 | Oyuncu-gün ve pencere sonuçlarını sakla | Minimal building dataset zarfı ve tek transaction'da tam gün/oyuncular/4 pencere/8 yarı yazımı eklendi. Tipli değerlerde tam decimal/null eşitliği, concurrent/idempotent tekrar, çelişkili replay reddi ve hata/iptalde rollback doğrulandı: 2.140 izole kontrol. Yeni migration, job, set yayını veya gerçek üretim yok. |
| [x] | 9 | Kalıcı sezon hazırlama işini kuyruğa al | `IHistoricalDatasetQueue`: kaynak/ref/profil/dataset/aralık ve beklenen günler tek transaction'da sabitlenir. Aynı anahtar özdeş istekte aynı işi döndürür; çelişkili anahtar/seçim ve ikinci asıl iş reddedilir. Annual/daily Start–Retry ile ortak admission ve eşzamanlı yarış güvenliği doğrulandı: 78 yeni izole kontrol. [Kuyruk belgesi](../architecture/tarihsel-oyuncu-veri-seti-kalici-kuyruk.md). Consumer, API/UI ve gerçek üretim eklenmedi. |
| [ ] | 10 | Checkpoint, iptal ve kurtarmayı tamamla | Kalıcı tarihsel işi mevcut worker/lease sahipliğiyle çalıştır. Tamamlanan günler korunur. Kesilip devam eden üretim kesintisiz üretimle aynıdır. Frozen retry ve yeni kaynak sürümünden üretim ayrıdır; iptal edilen/eski worker başarılı günü geriye çeviremez. |
| [ ] | 11 | Sezon veri setini atomik yayımla | Bütün beklenen gün/oyuncu kapsamı ve referanslar doğrulanınca tek değişmez set manifest'i yayımlanır. Eksik iş tam hazır gösterilmez; hata eski yayını korur. Model okuması değişken son head yerine set kimliğine bağlanabilir. |
| [ ] | 12 | Toplu model okuma yolunu hazırla | Yayımlanmış setten tarih/oyuncu aralığı sayısal kolonlarla toplu okunur. Aynı oyuncu-gün maçlara ID ile bağlanabilir; tek tek oyuncu sorguları veya pencere yeniden hesabı gerekmez. H1/H2 hedef/girdi sınırı korunur; eğitim/tahmin yapılmaz. |
| [ ] | 13 | Salt okunur API'leri ekle | Sezon seçenekleri, kapsam önizlemesi, set/iş listesi ve gün/oyuncu ayrıntıları sınırlı/sayfalı sunulur. Sürüm kimlikleri sabittir; GET ve ekran yenilemesi veri üretmez. |
| [ ] | 14 | Üretim yönetimi API'lerini ekle | Açık başlatma, iptal, frozen yeniden deneme ve yeni kaynak sürümü oluşturma istekleri kalıcı kuyruğa bağlanır. Aynı anahtar tekrarı tek iş döndürür; geçersiz/çakışan seçim açıklanır. |
| [ ] | 15 | UI seçim ve önizleme ekranını ekle | Tarihsel veri setleri görünümünde hedef sezon, önceki sabit yayın ve kapsam seçilir. Önizleme maç/gün/oyuncu-gün ve kaynak/kalite durumunu gösterir. Sayfa açılışı üretim yapmaz. |
| [ ] | 16 | UI üretim takibini ekle | Açık başlatma, gün/oyuncu ilerlemesi, hata, iptal ve yeniden deneme gösterilir. Kaynak yenileme yeni set sürümüdür. Görünür sayfada takip, geciken yanıtlar ve belirsiz POST tekrarları güvenli çalışır. |
| [ ] | 17 | UI set ve oyuncu-gün incelemesini ekle | Veri seti → maç günü → oyuncu seçimi; H1/H2, sezon/5/10/20, kalite ve referans ayrıntıları görünür. Filtre/sayfalama ve URL aynı sürüme bağlıdır; eski setler incelenebilir. Görsel/erişilebilirlik kontrolü kaydedilir. |
| [ ] | 18 | Bir haftalık izole pilotu tamamla | Mevcut günlük yöntemle yeni yol aynı frozen girdilerde karşılaştırılır. Değer eşitliği, tekrar üretim ve kesinti sonrası devam doğrulanır; süre, sorgu, satır ve byte ölçümleri kaydedilir. |
| [ ] | 19 | Bir aylık ölçek ölçümünü tamamla | Aynı ortam/kurallarla süre, DB okuma-yazma, bellek ve saklama artışı ölçülür. Sonuçlar haftalık pilotla karşılaştırılır; tam sezon beklentisi ölçüme dayanır. Gerekli optimizasyon ayrı küçük göreve ayrılır. |
| [ ] | 20 | Kullanıcının UI'dan tam sezon pilotunu doğrula | Kullanıcı seçili sezonu UI'dan başlatır. Üretim kapsamı, sonuç sayıları, kalite/dışlamalar, kaynak/ref bağları ve yayımlanan set kimliği raporlanır. Geliştirme ajanı kendiliğinden gerçek tam sezon üretimi başlatmaz. |
| [ ] | 21 | Teslim ve plan durumunu kapat | Kullanılan şema/API/UI, doğruluk ve ölçüm sonuçları belgelenir; mevcut ana checklist ile yeni kayıt uzlaştırılır. Model ve cron'un ayrı aşamalar olduğu görünür kalır. |

## Sıradaki görev ve kapsam sınırı

**Sıradaki tek görev: 10 — Checkpoint, iptal ve kurtarma.** Kuyruktaki tarihsel işi mevcut worker/lease düzenine bağlayıp frozen kaynaktan çalıştırma, tamamlanan günleri koruma, kesintiden devam, iptal ve açık teknik retry davranışları eklenecek. Yeni kaynak sürümünden üretim teknik retry'dan ayrılacak. Set yayını, tarihsel API/UI ve gerçek sezon pilotu bu göreve dahil değildir. 9. görev yalnız kalıcı kabul/kuyruk katmanını tamamladı; mevcut worker tarihsel işleri henüz tüketmez.

Mevcut ana plandaki tamamlanmış günlük aralık/güvenlik adımları tarihsel teslim kaydı olarak korunur. Buradaki yeni iş, sezon kaynağını paylaşan verimli toplu üretim ve sezon düzeyinde sürümlü veri seti teslimidir. Önceki tamamlandı kutuları bu checklist'e topluca taşınmaz.

## Doğrulama kaydı

| Görev | Çıktı / kanıt | Sonuç |
| --- | --- | --- |
| 0 | Kullanıcı tasarımı ve küçük task'larla ilerlemeyi onayladı; bu checklist oluşturuldu. | Tamamlandı. Kod, migration veya gerçek veri üretimi yapılmadı. |
| 1 | [Oyuncu-gün sözleşmesi](../architecture/tarihsel-oyuncu-veri-seti-sozlesmesi.md): 20 metrik, oranlar, H1/H2, pencere/evren/zaman kuralları ve kabul örnekleri. | Tamamlandı; mevcut hesap sözleşmesiyle eşlendi. |
| 2 | [Veritabanı tasarımı](../architecture/tarihsel-oyuncu-veri-seti-veritabani.md): sekiz tablo/ER, eski yapıların yeniden kullanımı, sayısal kolonlar ve indeksler. | Tamamlandı; mevcut annual/daily şeması değişmedi. |
| 3 | `20261029201735_AddHistoricalPlayerDatasetStorage`; 55 yeni kontrol, tam backend/API paketi, model uyumu ve build. Yerel kurulumda 46 tablo fingerprint'i ve 14 view aynı. | Tamamlandı; 32 NBA + 22 ML tablo, yeni sekiz tablo boş. 2.892 annual kart satırı/4 yayın korundu, gerçek üretim yapılmadı. |
| 4 | `IHistoricalCardSourceService.PreviewAsync`: önceki tam yayın ve sezon/aralık doğrulaması; ilk üç günde 2/2/3 oyuncu, toplam 7 oyuncu-gün; sezon ortası aralıkta önceki geçmiş korunur. Önizleme öncesi/sonrası DB fingerprint'i aynı. | Tamamlandı; 41 yeni izole kaynak kontrolü ve bütün backend/API paketi geçti. Build 0 uyarı/0 hata. |
| 5 | `CaptureAsync/GetAsync`: boş ML'den referans/profilsiz capture, aynı anda iki çağrıda tek kaynak, mevcut snapshot kullanımı, katalog hatası/iptalde tam rollback ve canonical düzeltmesinden sonra eski frozen kaynağın korunması. | Tamamlandı; model değişikliği/migration yok. Gerçek 32 NBA + 22 ML tablo ve migration geçmişi aynı; günlük durum sayısı 0, gerçek kaynak/veri seti üretilmedi. Ayrıntılar [kaynak hizmetleri belgesinde](../architecture/tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md). |
| 6 | `HistoricalCalculationInputReader` + `HistoricalPlayerDayCalculator`: tam önceki yayın/kişisel kart bağı, yalnız frozen girdiler, ilk gün/strict prefix, dışlanmış yeni oyuncu, DNP/unknown/null/0 ve canonical değişiklikten bağımsız okuma. | Tamamlandı; salt okunur okuma/hesap öncesi-sonrası fingerprint aynı, mevcut `DailyStateCalculator` ile sonuç eşitliği geçti. |
| 7 | `HistoricalPlayerDayTimeline`: 128 gün ve 75 kesirli dakika günü; atlanan tarihler/orta sezondan başlama, ayrı roster/Played pencereleri, değişmez eski gün ve gözlemin tek tüketimi. | Tamamlandı; 478 yeni saf kontrol geçti. Aynı-gün belirsizliğinde sıra uydurulmaz; hesap profili/matematiği değişmedi. |
| 8 | `HistoricalPlayerDatasetStore`: tam oyuncu evreni, 4 pencere/8 yarı, tüm tipli sayısal alanlarda decimal/null eşitliği; eşzamanlı prepare/write, replay, eksik oyuncu ve çelişkili bağımlılık reddi, yarı yazım hatası ve devam eden yazım iptali. | Tamamlandı; 2.140 izole kontrol ve tüm backend/API paketi geçti. Build 0 uyarı/0 hata, EF model uyumlu. Gerçek 32 NBA + 22 ML tablo ve migration geçmişi aynı; yeni tarihsel tablolar boş. [Detaylı kanıt](../architecture/tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md). |
| 9 | `HistoricalDatasetQueue`: atomik profil/dataset/job, 1/2/2 oyunculu üç günün sabit kapsamı, eşzamanlı replay, yeni provider ile kalıcılık, frozen takvim, terminal replay, annual/daily Start–Retry engelleri ve iki tür admission yarışı. Insert hatası ve devam eden enqueue iptali yeni profil/dataset/job'u geri aldı. | Tamamlandı; 78 yeni izole kontrol ve tüm backend/API paketi geçti. Build 0 uyarı/0 hata, EF model aynı; migration gerekmedi. Gerçek 32 NBA + 22 ML tablo ve migration geçmişi korundu, günlük durum 0. Gerçek kuyruk/üretim başlatılmadı; consumer 10. görevde. |

Her görev kapanışında yalnız o görevin çıktıları, çalıştırılan gerekli kontroller, varsa sınırlar ve sıradaki tek görev buraya eklenir. Sayısal performans sonucu ölçüm yapılmadan yazılmaz.
