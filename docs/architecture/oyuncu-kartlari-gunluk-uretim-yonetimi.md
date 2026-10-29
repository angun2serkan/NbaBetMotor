# Günlük oyuncu verilerinin UI üzerinden üretim yönetimi

İlk teslim: 28 Ekim 2026

Son güncelleme: 29 Ekim 2026 — güvenli manuel üretim, atomik gün/yayın kaydı ve çok host kurtarma doğrulamaları tamamlandı.

İlgili plan: [Oyuncu kartları geliştirme planı](../plans/oyuncu-kartlari-gelistirme-plani.md).

## Amaç ve teslim sınırı

Kullanıcı güncel sezonun ve geçmiş sezonların günlük kayıtlarını UI üzerinden hazırlatır. Bu teslim DB yapısını, günlük hesap/yayın hizmetini, arka plan işlemcisini, API'yi ve yönetim ekranını kurar. **Gerçek veritabanında günlük kayıt veya üretim işi oluşturulmadı.** Günlük üretim ve geçmiş sezonların toplu üretimi kullanıcı ekrandan başlattığında çalışır. Otomatik cron etkinleştirilmedi.

Sabit sezon kartları ayrı referans olarak kalır. Örneğin hedef 2026–27 ve kesim 28 Ekim 2026 ise, seçilen tam 2025–26 yayını ile 2026–27 sezonunun 28 Ekim'den önce tamamlanan maçları kullanılır. 28 Ekim maçları sonraki günün durumuna girer. Bir tarih aralığı, aynı kuralla gün gün işlenir; yıl sonu özeti geçmiş günlerin üzerine taşınmaz.

Bu aşama oyuncu profili verisi hazırlar. Model eğitimi, dakika/atış tahmini veya model başarı ölçümü çalıştırmaz.

## UI'dan kullanım

Sol menüde **Oyuncu kartları** sabit sezon sekmesinde açılır; **Günlük sezon içi veriler** sekmesi `#/player-cards/daily` adresidir. Önceki sezon referansı bulunmuyorsa **Sabit kartları hazırla** bağlantısı gerekli sezonu açar. Sabit kart kendi sezonunun ham verilerinden, başka kart gerektirmeden üretilir. Bu ek akışın API, ortak worker ve kurulum ayrıntıları [ilk kurulum belgesindedir](oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md).

1. Hedef sezonu ve önceki sezonun yayımlanmış sabit kart referansını seçin. Referans yayın kimliği bütün çalışma boyunca sabit kalır.
2. Başlangıç ve bitiş günlerini seçin. Tek günlük üretimde ikisi aynıdır; tarih aralığı en fazla 366 kesim günüdür.
3. **Kapsamı kontrol et** ile saklanan kaynakların durumunu görün. Bu işlem veri üretmez. Maç/oyuncu/dışlama sayıları son seçili günün kapsamıdır; günlük evrenler ayrı kurulur.
4. Hazır kapsam için **Üretimi başlat** düğmesine basın. İstek kalıcı sıraya kaydedilir; HTTP bağlantısı kapansa da iş sürer.
5. Gün tablosunda hazırlık/hesap/yayın durumunu, başarılı ve hatalı oyuncu sayılarını, kaynak gerekçelerini izleyin.
6. **Durdur** tamamlanan kayıtları korur. **Tamamlanamayan günleri yeniden dene** yeni bir çalışma açar; başarılı günleri ve hazır frozen girdileri tekrar kullanır.
7. Bir günlük sonuçtan **Oyuncuları göster** ile aynı yayın içindeki oyuncuları açın. H1/H2; toplam/maç başı/ağırlıklı maç başı; sezon içi ve son 5/10/20; ham/dengelenmiş isabet; rol/form ve kalite açıklamaları gösterilir.

Sezon, tarih, iş, yayın ve günlük oyuncu kaydı kimlikleri hash URL'de korunur. Sayfalama aynı immutable yayını kullanır. Sayfa açılışı, ekran yenileme, listeleme ve önizleme üretim başlatmaz. Sayfa görünmez olduğunda polling durur; görünür olunca etkin işin takibi sürer. İş mutasyonları ayrı idempotency anahtarları taşır; belirsiz ağ hatasında aynı anahtarla tekrar edilir.

Önceki sezon için tam annual yayını bulunmayan hedef sezon ekranda açıklanır ve üretim başlatılamaz. Bu, tek bir oyuncunun referans kartının olmamasından farklıdır: tam referans yayını mevcutken bu yayında bulunmayan yeni oyuncu `annual_reference_missing` ile hesaplanabilir. Mevcut arşivin ilk sezonu için referans sezon verisi ayrıca hazırlanmalıdır.

## Üretilen günlük veriler

Saf hesaplama formülleri [hesaplama belgesindeki](oyuncu-kartlari-saf-hesaplama.md) onaylı kurallardır:

- H1=Q1+Q2, H2=Q3+Q4; uzatma eklenmez.
- Yalnız hedef sezonun kesimden önceki geçmişiyle sezon toplamları ve maç başı değerler.
- Oynanan maç ve roster gözlemi bazları ayrı, son 5/10/20 pencereleri; yarı ömürler sırasıyla 5/10/20.
- Süre, atış hacmi, katılım/ilk beş ve pencere farklarıyla form/rol göstergeleri.
- FT/2P/3P için ham ve ağırlıklı oranlar; aynı yarı/türde önceki sezon ham yüzdesinden 20 denemelik destekle dengelenmiş isabet.
- Kaynak desteği, alan bazlı eksiklik, takım dönemleri ve son gözlem/katılım aralığı.

Önceki sezon sayımları güncel sezon toplamlarına eklenmez. Yaş ve 36 dakika başına gösterim eklenmedi. Sıfır ile bilinmeyen değer ayrılır.

Günlük profil `daily-state-v2` oldu. v1'in sayısal ve recency kuralları korunur; v2'de sonuç payload'ına frozen dışlama/kapsam bilgisi eklenir. Eski kayıtlar değiştirilmez. `player-cards-calculator-v1` ve annual `season-card-v3` sürümleri değişmedi.

## Kaynak ve günlük oyuncu evreni

`DailyCardManifestBuilder` yalnız yerelde saklanan kaynakları okur; ağdan veri çekmez veya canonical veriyi düzeltmez. Başarılı Basketball Reference takvim snapshot'larının dosya adı, SHA-256 hash'i ve izinli raw HTML kökü doğrulanır. Bağlı aylık takvim zinciri, cutoff öncesi final maçlar, canonical maç/tarih/takımlar ve gerekli Cup sınıflandırması eşleştirilir. Postponed/cancelled kaynak satırları açık kanıttır; sessizce tamamlanmış sayılmaz. Postseason sınırı gerektiğinde ayrıca doğrulanır.

Takvim zinciri eksik, maç sonuçları hazır değil veya kaynak/canonical kapsam uyuşmuyorsa önizleme `waiting_source` döner. UI güvenli gerekçeyi gösterir; sayı bilinmiyorsa sıfır uydurulmaz. İşleme başlamadan sonra kaynak değişebileceği için her gün yeniden doğrulanır. Capture'ın kendi tutarlı transaction'ı son hazır olma kararını verir.

Günlük oyuncu evreni iki kümenin birleşimidir:

1. İşte sabitlenen önceki sezon annual yayınındaki oyuncular.
2. Hedef sezonda yalnız cutoff öncesindeki uygun maçların canonical roster gözlemlerinde bulunan oyuncular.

Gelecekte ilk kez oynayacak oyuncu, hedef sezonun yıl sonu roster listesinden geçmiş güne eklenmez. Bugünkü depth chart tarihsel oyuncu evreni yerine kullanılmaz. Sezon başındaki doğrulanmış boş prefix geçerlidir; annual-only isabet desteği ve `empty_current_season` açık döner.

Günlük üretimde de `exclude_pending_reviews_v1` kullanılır. Current pending/draft incelemeli maçlar, `KeepsApprovedData=true` olsa da, bütün oyuncu gözlemleri ve paydalardan dışlanır. Maç ve oyuncu kimlikleri katalog/evrende kalır; review sürümü ve kaynak fingerprint'i snapshot'ta dondurulur. Yalnız dışlanmış gözlemi bulunan oyuncu `no_usable_history` olarak ayrılır. Onay veya kaynak düzeltmesi eski snapshot'ı değiştirmez; kullanıcı yeni bir üretim isteğiyle yeni sürüm oluşturabilir.

Tarihsel günlük sonuç `historical_reconstruction` olarak etiketlidir. Bugün saklanan kaynaklardan sportif geçmiş yeniden kurulur; verinin o tarihte gerçekten sisteme gelmiş olduğu iddia edilmez.

## Kalıcı iş ve sonuç yapısı

`20261028155257_AddDailyCardManagement` migration'ı mevcut `ml` saklama altyapısına iki tablo ekler; toplam 13 `ml` tablosu vardır:

| Tablo | Sakladığı bilgi |
| --- | --- |
| `ml.daily_card_jobs` | Açık kullanıcı isteği, hedef sezon/tarih aralığı, exact annual yayın, idempotency, parent retry, durum ve zamanlar |
| `ml.daily_card_job_days` | Her kesimin durumu, snapshot/run/yayın kimlikleri, beklenen önceki head, kapsam sayıları ve güvenli hata gerekçesi |

Günlerin sayısal sonuçları mevcut `ml.player_season_daily_states` tablosuna gider. Mevcut snapshot, run/item, yayın/manifest ve head yapıları kullanılır. Kimlik ilişkileri `Restrict` foreign key'lerle korunur; canonical `nba` kaynakları değişmez.

Migration, dışlama kontrolünü daily için genişletir. Daha önce uygulanmış migration/SQL yardımcıları değiştirilmez. Down, günlük dışlama snapshot'ı veya iş audit'i varsa kayıt kaybını önlemek için reddedilir. Boş altyapıda geri alma/yeniden uygulama desteklenir.

## Çalışma, iptal ve yeniden deneme

`DailyCardJobWorker`, scrape iş kuyruğundan ayrı bir hosted service'tir. Kendiliğinden yeni üretim isteği oluşturmaz. Kullanıcının önceden başlattığı queued iş, uygulama yeniden açıldığında işlenebilir. Aynı anda bir etkin günlük iş kabul edilir; DB advisory admission kilidi ve partial unique index bunu korur.

Worker dedicated PostgreSQL session advisory lock ile seçilir. Lider olmayan süreç recovery yapmaz; `POST daily-jobs` ve `POST .../retry` için 503 döner. Salt okunur GET uçları ve mevcut işi durdurma isteği bu üretim kabul kapısından ayrıdır. Lease bağlantısı probe edilir; kayıpta yeni iş kabulü kapanır ve execution token iptal edilir. Yeni lider, yarıda kalan işleri `interrupted` durumuna taşır. Sırada duran açık kullanıcı istekleri korunur; recovery yeni bir üretim isteği oluşturmaz.

Her günün akışı: kaynak manifesti → frozen capture → mevcut daily run/item hesapları → tam oyuncu kümesi için atomik yayın. Her günün sonucu bağımsızdır; başarısız bir günün yerine kısmi yayın konulmaz. Sonraki günler işlenebilir. İş sonucu `succeeded`, `partial` veya `failed`; kaynak bekleme, kalite ve günlük yayın sonucu ayrıca görünür.

29 Ekim güvenlik geliştirmesi bu bariyeri yalnız yayın anına bırakmaz. Uygulanan korumalar aşağıdadır; çalıştırılan senaryolar ve sonuçları doğrulama bölümünde ayrıca belirtilir:

| Korunan sınır | Kural ve amacı |
| --- | --- |
| İş sahipliği | Günün durum, snapshot, run ve yayın bağlantılarını değiştirmeden önce sahip iş satırı kilitlenir ve işin hâlâ `running` olduğu doğrulanır. Cancel/recovery ile durdurulmuş işin eski worker'ı gün kaydını değiştiremez. |
| Günün ilerleyişi | `succeeded` bir gün tekrar `capturing`, `running` veya hata durumuna dönmez. Terminal günler ve bunların tamamlanmış yayın kimlikleri gecikmiş hata temizliğiyle ezilmez. |
| Yayın ve run bağı | Snapshot, sezon/kesim, exact annual referansı ve yayın sahibinin run kimliği birlikte eşleşmelidir. Başka işin veya başka günün başarılı run'ı aynı oyuncu kümesini taşısa da bu işin yayını olarak kullanılamaz. |
| Tek başarı transaction'ı | Tam manifest, exact/current head ve ilgili job-day'in `succeeded` durumu ile sonuç bağlantıları aynı transaction'da kaydedilir. Yayın commit olup günün hâlâ başarısız görünmesi veya yayın rollback olurken günün başarılı görünmesi engellenir. |
| İptal ve kurtarma sırası | İşin terminal geçişi ile gün/run değişiklikleri aynı sahip iş kilidi üzerinden sıraya girer. Hangi işlem önce commit ederse sonraki işlem o durumu görür; terminal işi açan veya başarılı günü geriye alan bir temizleme yapılmaz. |

Yayın, iş durdurulmadan önce commit etmişse o gün tamamlanmış olarak korunur. İptal/recovery önce commit etmişse gecikmiş worker yeni günlük yayın yapamaz. Probe gecikmesinde önceden başlamış immutable hesap veya capture kayıtları kalabilir; kullanıcı okuma uçları bunları yayımlanmış sonuç olarak sunmaz. Bu teslim bütün staging yazılarını lider değişiminde geri alan genel amaçlı bir dağıtık iş sistemi kurmaz.

Teknik retry, capture varsa aynı snapshot/profil/exact annual bağımlılığını kullanır. Önceki başarılı item'lar yeni run'a bağlanır. Capture oluşmamış kaynak bekleyen gün yeni capture alabilir. Kaynak düzeltmesini mevcut frozen retry'ye karıştırmak için kullanılmaz; yeni açık üretim gerekir. Yayın başarısız ama hesap run'ı başarılıysa sayısal sonuçlar storage dedup ile korunur.

Head düzeltmesi için kullanıcı isteği kabul edilirken o günün mevcut head kimliği sabitlenir. Arada değişen head CAS ile korunur; otomatik üzerine yazılmaz. Eski günün backfill'i güncel daily head'i geriletemez. İptal/başarısızlık önceki yayınları silmez.

## API

| Uç | İşlev |
| --- | --- |
| `GET /api/player-cards/daily-options` | Hedef sezonlar, tarih sınırları ve önceki sezon yayın seçenekleri |
| `GET /api/player-cards/daily-jobs/preview` | `targetSeasonEndYear/fromDate/toDate/annualPublicationId` ile salt okunur kaynak önizlemesi |
| `POST /api/player-cards/daily-jobs` | Seçimler ve `idempotencyKey` ile açık istek; 202 ve iş adresi |
| `GET /api/player-cards/daily-jobs` | Son işler; üst sınır 100 |
| `GET /api/player-cards/daily-jobs/{jobId}` | Gün ve oyuncu ilerleme sayılarıyla iş ayrıntısı |
| `POST /api/player-cards/daily-jobs/{jobId}/cancel` | İptal isteği |
| `POST /api/player-cards/daily-jobs/{jobId}/retry` | Yeni `idempotencyKey` ile aynı kapsamın kontrollü retry'si |
| `GET /api/player-cards/daily-batches` | Hedef sezon ve isteğe bağlı exact kesim için yayımlanmış sürümler |
| `GET /api/player-cards/daily-batches/{publicationId}/players` | Yayına sabit, sayfalı oyuncu listesi; pageSize üst sınır 100 |
| `GET /api/player-cards/daily-states/{stateId}` | Yayımlanmış immutable daily sonuç ve exact annual kartı |

GET uçları profile, snapshot, iş, günlük durum veya yayın üretmez. Yayınlanmamış staging oyuncu kaydı bu okuma uçlarından sunulmaz. Geçersiz seçim 400; tanınmayan kayıt 404; etkin iş/idempotency çakışması 409; hazır olmayan worker/depo 503'tür. Bağlantı bilgileri, SQL ve ham exception metinleri API/UI'ya taşınmaz.

## Doğrulama ve mevcut durum

### 28 Ekim tesliminin tamamlanmış doğrulaması

- Solution build: 0 hata, 0 uyarı.
- 97 saf hesaplama ve 76 annual üretim kontrolü korundu.
- 103 yeni günlük generation akışı kontrolü: exact annual, kronolojik cutoff, cold start, tam yayın, reuse/retry ve hata ayrımı.
- 153 izole PostgreSQL kart saklama kontrolü: önceki davranışlara ek daily dışlama, frozen revizyon, güncel head korunması ve hash doğrulanmış kaynak prefix'i.
- 56 izole yönetim kontrolü: salt okunur ekranlar, yalnız kullanıcı isteğiyle sıra oluşturma, idempotency/çakışma, iptal/recovery/retry ve yayımlanmış sonuç okuma.
- Mevcut backend doğrulama paketi ve gerçek API entry point/Swagger/GET yönetim uçları geçti.
- UI: 109 Node testi ve production build geçti; sentetik masaüstü ve mobil tarayıcı senaryolarıyla önizleme, açık başlatma, durum takibi, partial retry, iptal, kaynak/referans eksikliği ve kayıt ayrıntısı kontrol edildi.
- Test üretimleri yalnız geçici veritabanlarındaydı. Gerçek günlük durum satır sayısı doğrulama öncesi/sonrası **0**; kaynak 32 NBA tablosu ve migration geçmişi testler boyunca değişmedi.

`20261028155257_AddDailyCardManagement` yerel geliştirme DB'sine uygulandı. Önce/sonra 32 `nba` ve mevcut 11 `ml` tablosunun tamamı, **43 tablonun tam satır fingerprint'iyle** karşılaştırıldı; hepsi aynı kaldı. 14 NBA view tanımı korundu. Son durumda 32 canonical NBA ve 13 ML tablosu var; günlük durum, daily job ve job-day satır sayıları **0/0/0**. Önceki annual kartlar/yayınlar korunur. Gerçek sezon/gün aralığı pilotu kullanıcı UI'dan başlattıktan sonra ayrıca kaydedilecektir.

### 29 Ekim güvenli manuel üretim doğrulaması — tamamlandı

Tam backend doğrulama paketi yeniden çalıştırıldı:

| Kontrol grubu | Sonuç |
| --- | --- |
| Saf hesaplama | 97 kontrol geçti |
| Annual üretim akışı | 76 kontrol geçti |
| Daily generation | 103 kontrol geçti |
| İzole PostgreSQL kart saklama | 153 kontrol geçti |
| Günlük yönetim/iptal/kurtarma | 64 kontrol geçti |
| Worker liderliği ve çok host | 22 kontrol geçti |
| Mevcut backend ve gerçek API entry point | Geçti |
| Solution build | 0 hata, 0 uyarı |

Bu koşudaki somut eşzamanlılık ve kurtarma kanıtları:

- Aynı idempotency anahtarıyla eşzamanlı iki HTTP POST da 202 döndü; ikisi aynı tek iş kimliğine bağlandı. Tek run ve yayın oluştu; ikinci bir üretim kopyası yaratılmadı.
- Aynı izole veritabanına bağlanan iki gerçek HTTP host'unda tek worker lideri doğrulandı; yedek host'un yeni üretim/retry kabulü 503 ile kapalı kaldı.
- İzole testte liderin lease bağlantısı `pg_terminate_backend` ile kesildi. Lider devri, frozen girdilerle yeniden deneme ve gecikmiş eski callback'in yeni durumu geriye alamaması doğrulandı.
- Yayın commit'inden sonra exception, iptal veya recovery devreye girdiğinde başarılı günün snapshot/run/yayın bağlantıları korundu. Bütün günler yayımlanmışsa iş `succeeded` kaldı; tamamlanmış günler yeniden hata/yarım duruma çevrilmedi.
- Kaynak gerçek DB'sinde günlük durum satır sayısı doğrulama öncesi/sonrası **0** kaldı. 32 NBA tablosunun tam satır karşılaştırması ve EF migration geçmişi değişmedi; geçici test veritabanları temizlendi.

Sahip run, snapshot/kesim/referans ve item eşleşmesi yayın kodunda ayrıca doğrulanır. Yukarıdaki test kaydı çalıştırılan somut senaryoları belirtir; bu eşleşmelerin her biri için ayrı yeni negatif test çalıştırıldığı iddiası taşımaz.

**Checklist sonucu:** 8. adım, kullanıcının açıkça başlattığı manuel günlük/tarihsel üretimin güvenliği kapsamında tamamlandı. Gerçek günlük veri üretimi veya geçmiş sezon backfill'i başlatılmadı. Cron oluşturulmadı/etkinleştirilmedi; zamanlama 12. adımda, gerçek veri pilotu 11. adımda kalır. Bu güvenlik revizyonu yeni migration gerektirmez; sayısal hesaplama profili ve UI akışı değişmedi. Önceki UI doğrulaması 28 Ekim teslim kaydında ayrı tutulur.

## Bilinen veri sınırı ve sonraki işler

Aynı oyuncunun aynı kaynak tarihinde birden fazla roster gözlemi bulunursa güvenilir gün içi sırası bilinmez. Mevcut onaylı daily recency kuralı korunur; `daily_same_date_roster_ambiguous` item hatası oluşur ve o günün tam yayını yapılmaz. Hata UI'da açıklanır; GameId ile sıra uydurulmaz, oyuncu sessizce atılmaz. Kaynak düzeltmesi veya ayrı onaylı/sürümlü yöntem gerekir. Annual v3 toplamları bu durumdan ayrı destekler.

Bu teslim günlük üretim yönetimini ve sonuç tablolarını sağlar. Players içindeki birleşik resolver, çok sezonlu gelişim grafikleri ve ayrıntılı evidence/series API'leri planın sonraki kapsamındadır. Gerçek veri pilotu, daha geniş performans ölçümü, otomatik cron'un saat/deployment yapılandırması ve model testleri tamamlanmış sayılmaz.
