# Tarihsel veri temizliğini kalıcı işe dönüştürme planı

Tarih: 3 Kasım 2026

Durum: 4 Kasım 2026 — DB, backend ve UI uygulandı; izole doğruluk/hacim, regresyon ve tarayıcı testleri geçti. Yerel migration uygulandı; 55 mevcut tablonun satır sayısı/içerik hash’leri ve 14 view tanımı değişmedi. Gerçek temizlemeyi kullanıcı UI’dan başlatacak.

## Amaç ve mevcut sorun

Temizleme isteği kısa sürede kabul edilerek kalıcı bir işe dönüşmeli. Tarayıcı kapansa veya backend yeniden başlasa da iş son kaydedilen noktadan devam etmeli. Kullanıcı UI’dan silinen kayıt sayılarını, aşamayı ve hata durumunu görebilmeli.

Mevcut temizleme, tüm silmeleri tek HTTP isteği ve tek transaction içinde yapıyor. Bu transaction, üretim işlerinin de kullandığı `(186872682, 2)` advisory kilidini işlem bitene kadar tutuyor. Dolayısıyla temizleme sürerken üretim worker’ı kilit bekleyip 30 saniyelik komut zaman aşımına düşebiliyor. Temizlemenin kendi komut zaman aşımı 300 saniye; UI’da bekleyen istek ayrıca işin kalıcı durumunu temsil etmiyor.

İncelenen yarım kapsamda 102 gün, 70.402 oyuncu-gün, 281.608 pencere, 563.216 devre, dört üretim işi ve bir veri seti vardı: toplam 915.333 satır. Özellikle pencere/devre silmelerindeki satır başına üst kayıt ve temizleme yetkisi sorguları bu ölçekte pahalı. Mevcut indeksler ve küçük doğruluk testleri, bu hacimde yeterli performans sağlandığını göstermiyor.

## Korunacak kurallar ve değişen işlem davranışı

- Yayımlanmış veri setleri ve bunların manifestleri temizlenemez. Hedef kapsamdaki aktif, hazırlanmış veya yayımlanmış üretim işleri de temizlemeyi engeller.
- Veri seti kapsamı ve ona bağlı tekrar denemeler birlikte ele alınır; kapsam dışına uzanan tekrar deneme ilişkileri sessizce koparılmaz.
- Ham kaynaklar, kaynak snapshot’ları, yıllık referans yayınları, profiller, kanonik veriler ve başka veri setlerinin kayıtları korunur.
- Silme yetkisi yalnızca onaylanmış işin kesin kapsamına uygulanır. Normal değişmezlik korumaları ve doğrudan silme yasağı devam eder; trigger’lar topluca kapatılmaz.
- **Partiler ayrı ayrı commit edileceği için ilk silme commit’inden sonra bütün temizliği geri almak mümkün olmayacak.** Bu noktadan sonra seçenekler duraklatma ve aynı işi devam ettirmedir.
- İptal yalnızca hiç silme commit edilmemişse mümkündür. İptal ile ilk silmenin yarışı DB’de atomik olarak çözülür.
- Kısmen silinmiş veri seti; hata, duraklatma, lease kaybı veya yeniden başlatma sonrasında da üretime ve yayına kapalı kalır.
- Başka veri setleri için üretim devam edebilir. Paylaşılan disk ve WAL yükü ölçülüp sınırlanır; sıfır kaynak rekabeti vaat edilmez.

## 1. DB: kalıcı iş, kapsam koruması ve hızlı silme

### İş modeli ve kapsam

- [x] `ml.historical_cleanup_jobs` tablosunu ekle. Temizlenen üretim işlerine veya veri setine, onların silinmesini engelleyecek FK kurma; kimlikleri kalıcı denetim bilgisi olarak sakla.
- [x] İşte şu bilgileri tut: temizleme kimliği, idempotency anahtarı, hedef iş/veri seti/sezon, kesin üretim işi kimlikleri, onaylanan fingerprint ve sayılar, gerekli onay metni, eski üretim isteği anahtarlarının hash’leri, önceki veri seti durumu.
- [x] Durum, aşama, her tablo için commit edilmiş silme sayısı, checkpoint, oluşturulma/başlama/bitiş zamanları, ilk silme commit zamanı, heartbeat, lease sahibi/bitişi, fencing epoch, son hata ve deneme bilgisini sakla.
- [x] Aynı veri seti veya veri seti olmayan tekil iş için ikinci bir açık temizleme işini DB düzeyinde engelle. Duraklamış ve kısmen başarısız işler de bu korumaya dahil olsun.
- [x] Mevcut `historical_cleanup_receipts` kayıtlarını ve tamamlanmış işlemlerin tekrar yanıtlarını koru. Yeni iş için nihai receipt yalnızca başarılı tamamlanmada oluşsun.

### Veri setini silmeye ayırma

- [x] Veri setine `deleting` durumu ve temizleme işi bağlantısı ekle; durum constraint’lerini ve ilgili korumaları güncelle.
- [x] İşi kabul eden kısa transaction’da hedefleri kilitle, kapsamı ve durumları doğrula, veri setini silmeye ayır ve temizleme işini kalıcı olarak kaydet.
- [x] Ortak üretim admission kilidini yalnızca bu kısa kabul işlemi için kullan. Büyük satır sayımlarını ve silmeleri bu kilidin dışında tut.
- [x] Kabul sırasında kapsam kimlikleri ve korunan durumlar yeniden doğrulansın. Pahalı sayımın güncelliği kesin olarak doğrulanamıyorsa worker ilk silmeden önce, artık değişmesi engellenmiş kapsamda fingerprint/sayıları tekrar doğrulasın. Uyuşmazlıkta hiç silmeden görünür doğrulama hatası versin; onaylanan kapsamı kendiliğinden genişletmesin.
- [x] Başlatma, capture, retry, günlük yazma, hazır günün yeniden kullanılması ve yayınlama yollarının tamamı silmeye ayrılmış hedefi reddetsin. Kontrolü yalnızca UI’ya bırakma.
- [x] Başka veri setlerindeki aktif üretimin temizlemeyi tümden engelleyen mevcut koşulunu kaldır; hedef kapsamın korumalarını sürdür.
- [x] Eski üretim/capture/retry istek anahtarları, temizleme kabul edildiği andan itibaren tekrar üretim başlatamasın. Bu engel duraklama ve kısmi hata boyunca sürsün; tamamlanınca receipt üzerinden korunsun.
- [x] Hiç silme yapılmadan iptal, iş durumunu ve veri setinin önceki durumunu tek transaction’da geri yüklesin. Kısmi silme sonrası koruma kaldırılamasın.

### Partili silme ve koruma maliyeti

- [x] Silme sırasını devreler → pencereler → oyuncu-günler → günler → tekrar deneme yaprakları/üretim işleri → veri seti olarak uygula.
- [x] Büyük tablolarda deterministik anahtar sırasıyla sınırlı partiler seç; `OFFSET` kullanma. Her aşama için tekrar başlanabilir checkpoint tanımla.
- [x] Başlangıç ayarı olarak tek temizleme işçisi ve yaklaşık 5.000 satırlık partiler kullan; bunu konfigüre edilebilir yap. Parti süresi için 1–2 saniyeyi ölçüm hedefi olarak kullan, gerçek satır genişliği ve DB yüküyle ayarla.
- [x] Her partide silme, gerçek etkilenen satır sayıları, checkpoint, lease/epoch doğrulaması ve heartbeat aynı transaction’da commit edilsin. Rollback olan parti ilerleme olarak görünmesin.
- [x] Mevcut receipt’in `transaction_id` tabanlı yetkisini çok transaction’lı işler için yeniden tasarla. Yetki, kilitlenmiş kalıcı iş + geçerli lease/epoch + mevcut transaction + kesin kapsam/aşama ile doğrulansın; tek başına değiştirilebilir bir session/GUC değeri yeterli olmasın.
- [x] Satır başına tekrar eden receipt/üst kayıt sorgularını kaldır. DELETE için statement/transition-table tabanlı toplu kapsam doğrulaması ve uygun join/index planını kullan; yetkisiz tek satır varsa bütün parti rollback olsun.
- [x] Mevcut INSERT/UPDATE ve yayımlanmış veri değişmezliği korumalarını sürdür. Temizleme yetkisinin kapsam dışı kaydı silemediğini ayrıca doğrula.
- [x] Enqueue, üretim yazma/yayınlama ve temizleme yollarının kilit sırasını birlikte tanımla; ters kilit sırası oluşturan yolları yarış testleriyle kontrol et.
- [x] Son küçük transaction’da kalan kayıtların sıfır olduğunu ve sayaçların onaylanan kapsamla uyuştuğunu doğrula; üretim işlerini/veri setini kaldır, nihai receipt’i yaz ve temizleme işini `succeeded` yap.

## 2. Backend: bağımsız worker ve yönetim API’si

### Kabul ve durum API’si

- [x] Mevcut önizleme ve yazılı onay akışını koru. Onay, kesin kapsam/fingerprint ve idempotency anahtarına bağlı kalsın.
- [x] Yeni temizleme isteği, kalıcı iş kaydını oluşturduktan sonra `202 Accepted` ile temizleme kimliğini ve durum adresini dönsün; HTTP isteği silme tamamlanmasını beklemesin.
- [x] Aynı idempotency anahtarıyla tekrar istek aynı işe bağlansın. Hedef kayıtlar artık silinmiş olsa da iş/receipt tekrar bulunabilsin; farklı kapsamla aynı anahtar kullanımı reddedilsin.
- [x] Temizleme listesi, iş detayı ve idempotency anahtarıyla uzlaştırma API’lerini ekle. Filtreler sezonu, veri setini ve iş durumunu kapsasın.
- [x] Detay yanıtı: durum, aşama, onaylanan ve silinen tablo sayıları, son güncelleme, hata ve sunucunun izin verdiği eylemler. Polling için milyonlarca satırı tekrar sayma; kalıcı sayaçları oku.
- [x] Duraklat, devam et/yeniden dene ve silme başlamadan iptal uçlarını ekle. Hata sonrası yeni bir temizleme işi açmak yerine aynı işi sürdür.
- [x] Eski tamamlanmış receipt tekrarları için `200` yanıtını koru; UI hem eski receipt hem yeni `202` iş yanıtını anlayabilsin.
- [x] Kısmen silinmekte olan veri setinin sayısal/detay okuma yollarını anlamlı bir durum yanıtıyla engelle. Liste ve metadata’da temizleme sahibi/durumu görülebilsin.

### Worker ve kurtarma

- [x] Temizlemeyi `DailyCardJobWorker` döngüsünden ayrı bir `BackgroundService` olarak çalıştır. Üretim leader/admission anahtarlarından farklı lease kullan; temizleme sağlığı üretim worker’ının readiness durumunu düşürmesin.
- [x] Kabul edilmiş işi HTTP `RequestAborted` token’ına bağlama. Backend kapanırken yalnızca mevcut partiyi durdur/rollback et; kalıcı checkpoint korunmuş olsun.
- [x] Lease, heartbeat ve artan epoch ile işi sahiplen. Süresi dolmuş işi başka instance devralabilsin; eski sahibi tekrar silme/commit yapamasın.
- [x] Durum geçişleri: `queued → running → succeeded`; `running → pause_requested → paused`; hata halinde `failed`; devam etme/yeniden deneme aynı işte `queued`; silme öncesinde `cancelled`.
- [x] Duraklatmayı parti sınırında uygula. Lease kaybında ve hata halinde `deleting` korumasını sürdür. Geçici hata tekrarlarını sınırlı ve gecikmeli yap; kalıcı hatayı görünür bırak.
- [x] Parti başına sınırlı komut/lock timeout kullan. Partiler arasında yük sınırlama uygula; tek uzun transaction veya global kilit bekleyişiyle ilerleme sağlamaya çalışma.
- [x] İş kimliği, aşama, parti süresi, silinen satır, checkpoint, lease devralma ve hata kodunu yapılandırılmış loglara ekle. Satır/saniye, WAL yükü ve üretim gecikmesini ölç.

## 3. UI: isteği beklemek yerine kalıcı işi izleme

- [x] Mevcut kapsam önizlemesi, kayıt sayıları ve tam onay metnini koru. Partili silme başladıktan sonra geri alma olmadığını onay akışında açıkça anlat.
- [x] `202` gelince onay penceresini kalıcı iş görünümüne geçir. Kullanıcıya temizleme kimliği, durum, aşama, tablo bazında silinen/toplam sayıları ve son güncellemeyi göster.
- [x] Yüzdeyi yalnızca commit edilmiş sayılardan üret; tamamlanma durumuna gelmeden `%100` gösterme. Satır sayısı yüzdesini kalan süre tahmini gibi sunma.
- [x] İşi polling ile takip et; sayfa kapandığında iş devam etsin. Sayfa açıldığında sunucudaki işler yeniden bulunabilsin; tarayıcı depolaması tek doğruluk kaynağı olmasın.
- [x] Ağ zaman aşımı/bağlantı kaybında “isteğin kabulü doğrulanamadı” durumunu gerçek işin hata durumundan ayır. Aynı idempotency anahtarıyla sunucudan sonucu uzlaştır; yeni anahtarla ikinci silme başlatma.
- [x] Silme öncesi iptal, çalışırken duraklatma, duraklamış/başarısız işte devam etme eylemlerini sunucunun izin verdiği şekilde göster. İş başladıktan sonra “iptal/geri al” izlenimi verme.
- [x] Üretim işleri ve temizleme işleri için bekleyen komut/durum takibini ayır. Başka veri setlerinde üretim, tek bir temizleme nedeniyle bütün panelde kilitlenmesin.
- [x] Silinmekte olan veri setine ve ilişkili üretim işlerine temizleme durumu/bağlantısı ekle. Yeni üretim, retry ve yayın eylemlerini hedef kapsam için kapat.
- [x] URL, seçili üretim işi ve veri seti referanslarını yalnızca başarılı nihai receipt sonrasında temizle; `202` alınmasını silme tamamlandı sayma.
- [x] Başarıda üretim listesi, veri seti kataloğu ve detayları yenile. Temizlenen eski üretim kayıtları gitse de kalıcı temizleme geçmişi erişilebilir kalsın.

## 4. Test ve ölçülebilir kabul koşulları

### Veri güvenliği ve yarışlar

- [x] Yayımlanmış/hedefi aktif veri seti, kapsam dışı retry ilişkisi, yanlış onay/fingerprint, aynı anahtar-farklı kapsam ve eşzamanlı çift temizleme reddedilsin.
- [x] Sahte session/GUC, eski lease epoch’u, doğrudan DELETE ve yanlış kapsam içeren parti silme yetkisi sağlayamasın.
- [x] Temizleme ile üretim başlatma, retry, günlük yazma/hazır günün yeniden kullanılması ve yayınlama yarışlarını test et. Kabul sonrası hedef kapsam değişemesin; başka kapsamlar çalışabilsin.
- [x] Önceden onaylanmış üretim istekleri temizleme kabulünden sonra kapsamı yeniden oluşturamasın. Başarıdan sonra yeni ve açık bir üretim isteği normal kurallarla çalışabilsin.
- [x] İptal/ilk parti yarışı, silme öncesi iptal ve kısmi silme sonrası iptal yasağı DB düzeyinde doğrulansın.
- [x] Ham kaynakların, yayımlanmış ve kardeş veri setlerinin hash/sayıları işlem öncesi ve sonrası aynı kalsın. Mevcut receipt’ler okunabilsin.

### Kesinti ve UI

- [x] Parti içindeki silmeden sonra, checkpoint yazılmadan önce kesinti tüm partiyi rollback etsin.
- [x] Parti commit’inden sonra kesinti, yeniden başlatmada kayıt atlama veya çift sayaç artışı oluşturmasın. Son aşamadaki kesinti tek bir nihai receipt ile sonuçlansın.
- [x] Worker kapanması, lease devri, geçici DB hatası, duraklatma/devam etme ve kısmi hatadan devam senaryolarını test et.
- [x] Tarayıcı kapatma/yenileme, `202` yanıtının kaybolması, API erişilemezliği ve eski bekleyen UI temizleme niyetinden uzlaştırma testlerini ekle.
- [x] İlerleme yalnızca commit sonrasında artsın ve onaylanan sayıları aşmasın; hata/duraklama sonrasında korunmuş sayıdan sürsün.

### Gerçekçi hacim ve worker kullanılabilirliği

- [x] Yaklaşık 915 bin satırlık temsili kapsamla performans testi kur. Satır sayısına ek olarak gerçekçi satır genişliği, veri dağılımı, indeksler ve trigger/FK maliyeti kullan.
- [ ] Önce mevcut yolun, ardından yeni yolun süre/plan/I/O/WAL ölçümünü al. Parti boyutu ve bekleme ayarını bu ölçümlerle seç; toplam süreyi ölçmeden vaat etme.
- [x] Temizleme kabul isteği silme tamamlanmasını beklemeden dönsün; ortak admission kilidi altında büyük sayım veya silme bulunmasın.
- [x] Temizleme sürerken başka kapsamda gerçek üretim ilerlesin; temizleme nedeniyle ortak admission kilidinde 30 saniyelik worker timeout’u oluşmasın ve üretim worker’ı hazır kalsın.
- [ ] Üretimin normal gecikmesini/p95 değerini baz alıp kabul edilebilir yavaşlama sınırını belirle; parti boyutu ve I/O sınırlamasını bu sınırı sağlayana kadar ayarla.
- [x] Tamamlanma sonunda hedef kayıtların sıfır, sayaçların doğru, temizleme işinin `succeeded` ve nihai receipt’in tek olduğunu doğrula.

## 5. Uygulama ve geçiş sırası

1. **DB sözleşmesi ve korumalar:** Yeni iş tablosu, `deleting` koruması, idempotency/tombstone kuralları ve batch yetkisini migration ile ekle. Migration mevcut veriyi temizlemesin veya eski yarım çalışmaları kendiliğinden kuyruğa almasın.
2. **DB silme yolu ve backend worker:** Partili silmeyi, lease/checkpoint kurtarmasını ve yönetim API’lerini uygula. Önce güvenlik, yarış ve kesinti testlerini geçir.
3. **UI:** Yeni kabul yanıtını, kalıcı iş listesini, polling/uzlaştırmayı ve izin verilen eylemleri ekle. Eski bekleyen niyetleri aynı anahtarla yeni işe veya eski receipt’e bağla.
4. **Hacim doğrulaması:** Temsili büyük veriyle üretim paralelliğini ve kaynak kullanımını ölç; sonuçları doğrulama raporuna kaydet.
5. **Kontrollü kullanım:** Yeni akışı dağıt; gerçek veri silme yalnızca kullanıcının UI’da kapsamı yeniden görüp onaylamasıyla başlasın. İlk gerçek temizlemede aşama sürelerini ve üretim sağlığını izle.

Geçişte eski senkron silme fonksiyonunun yeni silme başlatma yolu kapatılmalı; tamamlanmış receipt tekrarları korunmalı. Eski backend sürümü veya eski istemci uzun transaction yolunu yeniden açamamalı. Aktif/kısmi temizleme varken koruma kolonlarını veya iş kayıtlarını kaldıran bir downgrade uygulanmamalı.

Teslim kapsamı DB migration’ları ve guard’lar, backend sözleşme/API/worker değişiklikleri, UI iş yönetimi, güvenlik/kesinti/hacim testleri ve ölçüm raporudur. İzole doğrulama sonuçları docs/verification/historical-cleanup-jobs.md belgesinde tutulur. Eski senkron yolun kontrollü tam hacim benchmark’ı ve gerçek üretimin p95/SLO baz ölçümü tamamlanmış olarak işaretlenmedi; bunlar için sonuç veya hızlanma oranı uydurulmaz. Gerçek kullanıcı verisi temizleme işi otomatik oluşturulmaz.
