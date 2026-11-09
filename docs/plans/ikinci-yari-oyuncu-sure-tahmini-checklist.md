# İkinci yarı oyuncu süre tahmini geliştirme checklist’i

**Sıradaki görev → 05. Q3+Q4 gerçekleşen süreyi ayrı okuyucudan üret.** Her turda bir görev al. Kutuyu işaretlemeden önce altındaki kabul ölçütünü doğrula. İlerleme tablosuna kanıtı ve sonraki görevi yaz. Tasarım kararları ve veri kaynakları [Model 1 geliştirme planında](ikinci-yari-oyuncu-sure-tahmini-plani.md).

## A. Veri ve tek maç replay’i

- [x] **01 — Pilot kapsamını sabitle.** Pilot, **2023–24 normal sezonunun tamamını** kapsar (24 Ekim 2023 – 14 Nisan 2024). Yayımlanmış tarihsel kart seti `#1`, 2022–23 referans yayını `#1` ve set manifesti `89ffa6eb083fa2fed7b31edc5d9fdd76777aa0f2e7653e7ebdc96807c58fbd26` kullanılır. İlk pilot modu tarihsel rekonstrüksiyon.
  - **İlk kontrol maçı.** 24 Ekim 2023, Los Angeles Lakers – Denver Nuggets (ev sahibi Denver, `GameId=1231`, `202310240DEN`). Açık inceleme kaydı yok. İki takımın Q1–Q4 oyuncu box-score kayıtları mevcut ve her takım-çeyrek toplamı 3.600 saniye. Sezonun ilk günü olduğu için sezon içi maç geçmişinin boş olduğu durum da kontrol edilebilir.
  - **İlk kontrol haftası.** 24–30 Ekim 2023, iki gün de dahil. 51 tamamlanmış normal sezon maçının tamamı ilk Q1–Q4 kapsam ve süre kontrollerinden geçti. Bu ilk kontrol, devredeki aday kadronun kapsamını ayrıca doğrulamayı gerektirir.
  - **Sezonların rolleri.** 2022–23 ısınma, 2023–24 pilot ve geliştirme, 2024–25 doğrulama. Kullanıcı **2025–26’yı bağımsız son test** olarak ayırdı. Son test sonuçları ayar ve model seçimi tamamlandıktan sonra açılır.
- [x] **02 — Veri ön kontrolünü hazırla.** 2023–24’ün 1.230 maçının tamamı UI’da ve [maç bazında CSV’de](../verification/second-half-minutes-preflight-2023-24.csv) listeleniyor. Her maç için Q1–Q4 oyuncu kapsamı, inceleme durumu, Q3/Q4 süre farkları ve kart, kadro, depth chart zaman kanıtı görünür. Basketball Reference için geçici eşik takım-çeyrek başına ±10 saniye.
  - **Kabul.** 1.221 maç arşiv ön kontrolüne uygun. Altı açık inceleme ile üç süre sapması ayrı nedenlerle gösteriliyor. Zamanı doğrulanmış replay’e uygun maç sayısı 0. Açılış haftasında 51/51 maç arşiv ön kontrolüne uygun. [Uygulama ve denetim](../architecture/ikinci-yari-sure-veri-on-kontrolu.md).
- [x] **03 — Maç öncesi kartı bağla.** Maç detayında oyuncu kimliğiyle hazır kartlar okunuyor. `IHistoricalModelReader`, pilotun sabit setinde kaynak maç günü `D` için yalnız `GameDate < D` geçmişini getiriyor. İlk gün mevcut 2022–23 referansı ve o gün kartı bulunmayan oyuncu ayrı durumlarda gösteriliyor.
  - **Kabul.** `1231` ve `1232` aynı kaynak gününde aynı kartları döndürdü. Ertesi günün kartında önceki maç günü göründü. Yanlış manifest ve katalogdan sapmış maç tarihi reddedildi. `daily-state-v2` ve `v3` ortak süre ve pencere alanları doğrulandı. [Uygulama ve denetim](../architecture/ikinci-yari-sure-veri-on-kontrolu.md#maç-öncesi-oyuncu-kartını-bağlama).
- [x] **04 — Devre girdisini ve aday kadroyu oluştur.** Maç detayındaki panel Q1+Q2 süre, skor, sayı, faul ve doğrulanmış ilk beşi gösteriyor. Arşiv kadrosundan veya arşiv eşleşmesi kurulamadığında önceki kadro ve gerçek H1 katılımından adaylar belirleniyor. Hazır maç öncesi kartları adaylara bağlanıyor. Pilot zaman damgalı aktif liste bulunmadığından arşiv kaynağıyla çalışıyor.
  - **Kabul.** Kontrol maçı `1231` için devre 54–63, aday sayısı 27, arşivde müsait olmadığı belirtilen oyuncu sayısı 8. H1’de oynamayan sekiz aday listede kaldı. İzole testte Q3/Q4, final skoru, final `played`/DNP, yapay H1 yokluk satırları ve sonradan eklenen depth chart değişiklikleri devre girdisini değiştirmedi. Eksik Q2 ve doğrulanamayan ilk beş bilinmiyor olarak kaldı. [Uygulama ve denetim](../architecture/ikinci-yari-sure-veri-on-kontrolu.md#devre-girdisi-ve-aday-kadro).
- [ ] **05 — Q3+Q4 gerçekleşen süreyi ayrı okuyucudan üret.** Oyuncu başına süreyi saniye olarak sakla. Uzatmalı maçta da Q3+Q4’ü kullan. Doğrulanmış sıfır, yuvarlanmış `0:00` katılımı, eksik hedef ve inceleme dışlamasını ayır. Aday dışındaki gerçek H2 dakikalarını ayrıca say.
  - **Kabul.** Q4 eksikse hedef `null`. Uzatmalı maçta hedef, yalnız Q3+Q4 toplamına eşit. [Mevcut inceleme politikası](../architecture/tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md).
- [ ] **06 — Tek maç replay’ini doğrula.** Maç günü, maç başlangıcı ve Q2 sonu sınırlarını ayrı sakla. Testte sabit bir tahminci kullan. Özellikleri, adayları ve tahmini etiketle eşleştirmeden önce kaydet. Aynı sabit girdilerle tekrar çalıştır.
  - **Kabul.** H1 sabitken hedef maçın Q3/Q4’ü, final katılımı veya gelecek maçlar değiştiğinde girdi hash’i ve tahmin aynı kalıyor. H2 değişikliği yalnız gerçekleşen süreye ve skora yansıyor.

## B. Referans tahmini ve UI

- [ ] **07 — Takım dakika dağıtımını ve referansları ekle.** B0 için H1 süreleri ve uygun yedek önbilgisi, B1 için geçmiş H2 rotasyonu, B2 için doğrulamada ayarlanan karışımı kullan. Üçüne aynı takım dakika kuralını uygula. Yetersiz geçmişte B0’a dön veya nedeni kaydet.
  - **Kabul.** Geçerli her tahminde oyuncu süresi 0–1.440 saniye ve takım toplamı 7.200 saniye. Uygun oyuncu kümesi bütçeyi karşılayamıyorsa gerekçe satırı oluşuyor.
- [ ] **08 — Model koşusu ve iş takibini ekle.** Kaynak, kart, özellik, etiket ve ayar sürümlerini koşu kimliğine bağla. Ayrı worker, maç başına ilerleme kaydı, iptal ve aynı ayarlarla tekrar deneme ekle.
  - **Kabul.** Kesinti sonrası iş kaldığı maçtan devam ediyor. Aynı isteğin tekrarı sonuç çoğaltmıyor. Ayar değişikliği yeni koşu, etiket düzeltmesi ise aynı tahminler için yeni skor sürümü oluşturuyor. [Mevcut üretim API’si örneği](../../src/NbaBetMotor.Api/Controllers/HistoricalProductionController.cs).
- [ ] **09 — İlk UI akışını tamamla.** **Modeller → İkinci yarı süreleri** ekranında sezon, aralık, yayımlanmış kart seti ve replay modunu seç. Ön kontrolü aç, tek maç veya haftalık referans koşusu başlat. İlerleme, maç sonucu, oyuncu tahmini, gerçekleşen süre, mutlak hata ve neden kodlarını göster.
  - **Kabul.** Kullanıcı ön kontrolden maç detayına UI üzerinden ulaşabiliyor. Tahmin durumu ile etiket durumu ayrı. Seçilen aralıktaki her maç listede ve sayfa yenilenince koşu yeniden bulunabiliyor. Zamanı doğrulanmış modun girdileri eksikse UI nedeni gösteriyor ve rekonstrüksiyon ayrı seçim olarak sunuluyor.
- [ ] **10 — Referans raporunu çıkar ve kabul eşiklerini kaydet.** B0/B1/B2’yi aynı geliştirme maçları, adaylar ve etiket sürümünde karşılaştır. Oyuncu MAE, maç başına hata, ±2 dakika oranı, skora giren maç sayısı ve kaçırılan aday dakikalarını göster. En güçlü referansı ve model kabul eşiklerini kaydet.
  - **Kabul.** Ana MAE iyileşmesi, kapsam alt sınırı, kritik oyuncu grupları ve kalibrasyon hedefleri test dönemi açılmadan sabit. Test sezonu eşik seçiminde kullanılmıyor.

## C. Model, ayar ve bağımsız test

- [ ] **11 — İlk modeli kronolojik eğit.** Düzenlileştirilmiş regresyonla başla. Geliştirme bloklarında H1 → kartlar → kadro ve rol sırasıyla özellik ekle. Zamanı doğrulanmış depth chart varsa katkısını ayrı dene. Önişlem ve eğitim parametrelerini her bloğun geçmiş kısmında öğren.
  - **Kabul.** Aynı maçın iki takımı ve oyuncuları aynı bölmede. Her eğitim yalnız kendi kesiminden önce tamamlanmış ve kullanılabilir etiketleri alıyor. Özellik gruplarının referansa göre katkısı aynı maçlarda ölçülebiliyor.
- [ ] **12 — UI’dan ayar ve karşılaştırma döngüsünü aç.** Deney kopyalama, aday kadro ve geri dönüş politikası, özellik grupları, 5/10/20/sezon pencereleri, asgari geçmiş, eğitim penceresi ve yeniden eğitim sıklığı seçimini ekle. Model parametreleri, arama bütçesi ve tohum kaydedilsin. H1’de görünmeyen yedeklerde yüksek hata varsa aday kapsamı ve yakın maç penceresini ayrı dene.
  - **Kabul.** Aynı geliştirme maçlarında iki koşu yan yana karşılaştırılıyor. Takım, ilk beş/yedek ve az geçmiş filtreleri kullanılabiliyor. Arama ve karşılaştırma kilitli test etiketlerine erişemiyor.
- [ ] **13 — Süre belirsizliğini üret.** Ortak takım senaryoları, sıfır süre olasılığı ve P10/P50/P90 aralıklarını ekle. Sıfır dakika önemli hata kaynağıysa pozitif süre olasılığı ile pozitif süre tahminini ayrı dene. Kalibrasyonu daha erken doğrulama tahminlerinden öğren ve kalibrasyon ayarını UI’dan seçilebilir kıl.
  - **Kabul.** Her senaryo takım bütçesine ve oyuncu sınırına uyuyor. UI’da sıfır süre kalibrasyonu, aralık kapsaması ve aralık genişliği görülebiliyor.
- [ ] **14 — Bir haftadan bir sezona ölçekle.** Tek maçın ardından bir hafta, bir ay ve bir tam geliştirme sezonu çalıştır. Süreyi, bellek kullanımını ve maç sayısını kaydet. Backend’de izole PostgreSQL ile devam/iptal/tekrar akışını doğrula. UI’da `npm test` ve `npm run build` çalıştır.
  - **Kabul.** Toplu ve tekil maç replay’i aynı girdiyi ve tahmini üretiyor. Maç tablosu sayfalanıyor. CSV sonuç ve JSON koşu manifesti dışa aktarılabiliyor.
- [ ] **15 — Kilitli sezonu maç maç test et.** 2025–26’yı açmadan önce seçilen model, özellikler, kalibrasyon, referans, metrikler ve yeniden eğitim protokolünü sabitle. İlk protokolde model ve kalibrasyon sezon boyunca sabit kalır, kartlar gün gün ilerler. Kapsamı ve MAE farkını maç günü bloklarına göre değerlendir.
  - **Kabul.** Her maç için tahmin veya neden kaydı var. Referansa göre iyileşme, kapsam ve kritik grup eşikleri değerlendirildi. Başarısızsa referans etkin kalıyor. Bu sezonun sonuçlarından yeni ayar çıkarılırsa sonraki bağımsız değerlendirme için yeni bir dönem ayrılıyor.
- [ ] **16 — Geçmiş sezon raporunu kapat.** Seçili geçmiş sezonların tamamını, ısınma ve yetersiz geçmiş maçları dahil, UI’dan erişilebilir hale getir. Rekonstrüksiyon ve zamanı doğrulanmış sonuçları ayrı göster. Doğrulanmış mod için kaynak eksiği varsa kapsamı ve nedeni kaydet.
  - **Kabul.** Sezon, takım ve maç filtresiyle tahminler, hatalar, aday dışında kalan süre ve kapsam gerekçeleri incelenebiliyor. Hangi koşunun referans veya model olarak kabul edildiği kayıtlı. Canlı kullanım kararı için zaman kanıtı olan devre gözlemleriyle ayrı pilot gerekir.

## İlerleme kaydı

| Tarih | Görev | Durum | Kanıt veya açık engel | Sonraki görev |
| --- | --- | --- | --- | --- |
| 9 Kasım 2026 | 01 | Tamamlandı | Tam pilot 2023–24. Kontrol maçı `1231` ve 24–30 Ekim haftası yerel veride salt okunur doğrulandı. Kullanıcı 2025–26’yı son test için ayırdı. | 02 |
| 9 Kasım 2026 | 02 | Tamamlandı | Yerel salt okunur API, 1.230 maç ve 9.840 takım-çeyrek için CSV ile karşılaştırıldı. UI kapsam, sayfalama ve ayrıntı kontrolleri geçti. | 03 |
| 9 Kasım 2026 | 03 | Tamamlandı | Yerel salt okunur API’de ilk gün, aynı gün, sonraki gün ve yanlış manifest doğrulandı. İzole PostgreSQL ve UI kontrolleri geçti. | 04 |
| 9 Kasım 2026 | 04 | Tamamlandı | İlk kontrol maçının devre girdisi salt okunur API’de doğrulandı. Sızıntı, bilinmeyen veri ve kadro çıkarımı kontrolleri ile UI testleri geçti. | 05 |
