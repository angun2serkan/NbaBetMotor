# Oyuncu kartları geliştirme planı

Tarih: 27 Ekim 2026

Son güncelleme: 1 Kasım 2026 — tarihsel veri seti checklist'inin 1–19. görevleri ve 20. görevin kullanıcı onaylı tam dışlama hazırlık düzeltmesi tamamlandı. Yeni v2 kaynak/dataset politikası DB/backend/UI'a uygulandı; migration kuruldu, testler geçti ve üç gerçek sezon önizlemesi hazır. Gerçek tam sezon üretimi başlatılmadı; 20. görevin kullanıcı başlangıcı/yayın kabulü ve 21. görev açık. Önceki haftalık/aylık v1 ölçümleri ile ayrı RSS profiling işi arşiv kaydı olarak korunur.

Revizyon: Sezonluk sabit kart, günlük cron tasarımı, kronolojik test sözleşmesi, onaylı hesaplama kuralları, kalıcı saklama/yayın, kontrollü annual üretim ve UI'dan manuel günlük/tarihsel üretim yönetimi.

**20. görev güncellemesi — 1 Kasım 2026:** Kullanıcı, inceleme bekleyen maçların sayımlarıyla birlikte kadro kimliklerini de tamamen dışlamayı onayladı. `exclude_review_games_v2` kaynak / `historical-player-day-v2` sözleşmesi DB, saf hesap, saklama, model/API okuma ve UI'da uygulandı. Eksik review kadrosu artık engel değil; dahil maçın kadro zorunluluğu korunur. Üç gerçek sezon önizlemesi hazır: 2023–24 6, 2024–25 3, 2025–26 7 maç dışlandı. 2023–24 için 160 gün / 104.743 oyuncu-gün bekleniyor; gerçek üretim başlamadı. Tam backend/API ve 161 UI testi geçti, migration mevcut 32 NBA + 22 ML tablonun satırları/14 view korunarak kuruldu. [Mantık ve doğrulama](../architecture/tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md), [JSON kanıtı](../verification/historical-full-review-exclusion.json), [pilot kabulü](../architecture/tarihsel-oyuncu-veri-seti-tam-sezon-pilot.md). Düzeltme tamamlandı; 20. görevin kullanıcı başlangıcı/yayını ve 21. görev açık. Eski frozen v1 ve annual/daily sürümleri yeniden yorumlanmaz.

Durum: Kullanıcı oyuncu kartları aşamasını ve geliştirmeye başlanmasını onayladı. Bu belge yalnız birinci aşamayı, oyuncu kartlarının hazırlanmasını kapsar. Geliştirme ilerlemesi bölüm 16’daki checklist üzerinden izlenir. Saf hesaplama, veritabanı ve sabit sezon üretimi tamamlandı; 2023/2024/2025/2026 sezonlarında 17 maç dışlanarak 2.340 season-card-v3 kartı dört tam manifestle yayınlandı. Son kullanıcı kararıyla günlük kayıtlar doğrudan ajan tarafından üretilmeyecek. 6. adımın günlük hesap/üretim altyapısı ve 7. adımın kronolojik aralık desteği, gerekli manuel worker/API/UI parçalarıyla birlikte hazırlandı. Gerçek günlük durum, job ve job-day kayıtları boş tutuldu. Gerçek pilot/backfill'i kullanıcı UI'dan başlatacak; otomatik cron etkin değil. 8. adımın manuel günlük/tarihsel güvenlik kapsamı; çok host liderlik/lease devri, atomik gün/yayın ve terminal durum koruması testleriyle tamamlandı. Tarihsel seçim/üretim/inceleme API ve UI'ı hazırdır; gerçek pilot kabulü ve cron ayrı adımlarda açık kalır.

Üst plan: [Oyuncu kartları ve devre arası modelleme planı](oyuncu-kartlari-ve-devre-arasi-modelleme-plani.md).

Teknik açıklamalar: [Saf hesaplama mantığı](../architecture/oyuncu-kartlari-saf-hesaplama.md), [veritabanı ve yayın altyapısı](../architecture/oyuncu-kartlari-veritabani.md), [sabit sezon kartı üretimi](../architecture/oyuncu-kartlari-sezon-uretimi.md), [UI'dan günlük üretim yönetimi](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md).

Yeni onaylı çalışma: geçmiş sezonların oyuncu-gün durumlarını ortak frozen sezon kaynağından verimli üretip saklama ve tek veri seti sürümü olarak sunma. Bu ek kapsamın küçük görevleri ayrı [tarihsel oyuncu veri seti checklist'inde](tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) takip edilir. 1–3. görevlerde [oyuncu-gün sözleşmesi](../architecture/tarihsel-oyuncu-veri-seti-sozlesmesi.md), [şema ve DB altyapısı](../architecture/tarihsel-oyuncu-veri-seti-veritabani.md) tamamlandı; sekiz tablo eklendi, mevcut veri/view'lar korundu. Sonraki kullanıcı onayıyla 4–5. görevlerin [salt okunur önizleme ve ortak kaynak hizmetleri](../architecture/tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md) eklendi. 41 yeni izole kaynak kontrolü, 55 saklama kontrolü ve mevcut backend/API paketi geçti. Gerçek 32 NBA + 22 ML tablo ve migration geçmişi aynı, yeni tarihsel tablolar boş; bu teslim yeni migration veya gerçek üretim gerektirmedi. Mevcut günlük aralık/saklama/güvenlik teslimleri korunur.

30 Ekim'de kullanıcının 6–8 onayıyla [tek gün, kronolojik hesap ve atomik saklama](../architecture/tarihsel-oyuncu-veri-seti-hesaplama-ve-saklama.md) tamamlandı. 478 yeni saf hesap ve 2.140 izole PostgreSQL kontrolüyle birlikte bütün backend/API paketi geçti; build 0 uyarı/0 hata ve EF model uyumlu. Gerçek 32 NBA + 22 ML tablo ve migration geçmişi aynı kaldı, yeni tarihsel tablolar boş. Bu teslim minimal building dataset zarfını ve günlük sayısal saklamayı içerir.

31 Ekim'de 9. görevin [kalıcı sezon hazırlama kuyruğu](../architecture/tarihsel-oyuncu-veri-seti-kalici-kuyruk.md) tamamlandı. Profil/dataset/job tek transaction'da kaydedilir; aynı anahtarın tekrarı eski işi döndürür, diğer aktif kart işleriyle çakışma iki yönlü engellenir. 78 yeni izole kontrol ve mevcut paket geçti; gerçek veri korundu.

Aynı gün 10. görevin [worker, checkpoint ve kurtarma](../architecture/tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md) yapısı tamamlandı. Mevcut tek lider queued işleri çalıştırır; yeni child ile frozen retry hazır satırları korur. Bütün günlerin hazırlanması `prepared` olur, dataset yayını sayılmaz. 48 runtime + 14 host/lease kontrolü ve tüm mevcut paket geçti; build 0/0 ve model uyumlu. `20261031180808_AddHistoricalDatasetRuntime` kuruldu; mevcut 54 tablo/14 view ve eski migration kayıtları korundu, yalnız bir migration eklendi. Gerçek historical kaynak/dataset/job/oyuncu-gün hâlâ 0; 2.892 annual kart/4 yayın aynı.

11. görevde [atomik dataset yayını](../architecture/tarihsel-oyuncu-veri-seti-atomik-yayin.md) eklendi. Tam frozen gün/oyuncu kapsamı, önceki yayın ve profil bağları doğrulanarak değişmez manifest hash'i kaydedilir. Dataset `published` ve tam sahibi job `succeeded` birlikte commit edilir; eski retry parent'ın audit'i ve bütün sayısal sonuçlar korunur. Ortak worker hazırlanan işleri ayrıca kullanıcı işlemi gerektirmeden yayımlar; hata/iptalde yayın rollback olur ve sonraki denemede hazır sonuçlar kullanılır. Test ve yerel kurulum kanıtı teknik belgededir.

12. görevde [toplu model okuma yolu](../architecture/tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) eklendi. `IHistoricalModelReader` belirli yayın/manifest üzerinden tarih/oyuncu filtresi ve seçim kapsamına bağlı cursor ile hazır oyuncu-gün, dört pencere ve sekiz H1/H2 sayısal satırını okur. İlk dolu parti dört, cursor'lı devam beş veri sorgusudur; pencere yeniden hesabı ve oyuncu başına sorgu yoktur. Null/0, eksik kişisel annual, kalite durumları, strict geçmiş ve stored decimal değerler korunur. 2.213 yeni izole kontrol ve bütün backend/API paketi geçti; build 0/0, EF model uyumlu. Migration veya gerçek üretim yapılmadı; mevcut 54 tablonun satırları ve migration geçmişi aynı.

13. görevde [salt okunur tarihsel API'ler](../architecture/tarihsel-oyuncu-veri-seti-salt-okunur-api.md) eklendi. Sezon/referans seçenekleri, kaynak önizlemesi, SQL sayfalı set/iş/gün/oyuncu metadata'sı ve yayın kapılı sayısal ayrıntı/model partileri 11 GET rotasıyla sunulur. Henüz day satırı olmayan maç günleri frozen katalogdan pending görünür; API GET/sayfa yenileme kaynak veya iş üretmez ve worker hazır olmasını gerektirmez. No-store, HTTP hata kodları, cursor, metadata sorgu bütçeleri ve gerçek veri korunumu 243 izole HTTP kontrolüyle doğrulandı; tüm backend/API paketi ve gerçek entry-point/Swagger geçti. Build 0/0, EF model uyumlu; migration/gerçek üretim yapılmadı.

14. görevde [üretim yönetimi API'leri](../architecture/tarihsel-oyuncu-veri-seti-uretim-yonetimi-api.md) eklendi. Frozen kaynakla başlatma ve önizlemedeki expected hash ile kaynak dondurma/hazırlama açık POST'la kalıcı kuyruğa alınır; iptal ve son denemeden frozen retry aynı ortak worker'ı kullanır. Kaynak/set henüz yokken de iş kalıcıdır; source commit–binding kesintisinde aynı hash yeniden kullanılır, farklı canonical veri seçilmez. Mode/hash ve SQL sahipliği korunur. İki gerçek HTTP host ve 140 izole kontrolle birlikte tüm backend/API paketi geçti; build 0/0 ve EF model uyumlu. `20261031195536_AddHistoricalDatasetCaptureRequests` mevcut veriler korunarak kuruldu: 54 tablo satırları/14 view ve eski migration kayıtları aynı, yalnız yeni migration kaydı eklendi. Gerçek tarihsel üretim kayıtları ve günlük durum 0.

15. görevde [UI seçim ve önizleme ekranı](../architecture/tarihsel-oyuncu-veri-seti-ui-secim-ve-onizleme.md) eklendi. `#/player-cards/historical` üçüncü oyuncu kartı görünümüdür: tamamlanmış hedef sezon, explicit önceki annual yayın ve tarih kapsamı seçilir; referans ve maç günleri sayfalanır. Önizleme yalnız açık GET eylemiyle alınır; eski seçim/istek yanıtları kullanılmaz. Seçili günlerdeki maç/dışlama/oyuncu-gün sayıları tüm kaynak sezonunun sayımlarından ayrı gösterilir. Backend/migration veya gerçek üretim yapılmadı; test/derleme/tarayıcı kanıtı teknik belgede tutulur.

16. görevde [UI üretim takibi](../architecture/tarihsel-oyuncu-veri-seti-ui-uretim-takibi.md) eklendi. Açık başlatma hazır frozen kaynağı veya önizlemedeki kaynak hash'ini seçer; kaynak yenileme içerik değişmişse ayrı sürüm hazırlar ve eski yayımları korur. Sezon/durum filtreli sayfalı çalışma geçmişi, exact iş seçimi, kalıcı gün/oyuncu-gün ilerlemesi, checkpoint, iptal ve frozen child retry UI'dan yönetilir. Kaynak bağlanmadan hedefler bilinmeyen kalır; `prepared` başarı/yayın sayılmaz. Sayfa görünürken GET takibi yapılır; geç yanıtlar yeni seçimi değiştirmez. Belirsiz POST'un tam isteği/anahtarı oturumda saklanır; yenileme veya yeniden bağlantı POST göndermez, aynı isteğin tekrarı açık kullanıcı eylemi gerektirir. Doğrulama sonuçları teknik belgede tutulur; backend/migration ve gerçek üretim yapılmadı.

1 Kasım'da 17. görevin [UI veri seti ve oyuncu-gün incelemesi](../architecture/tarihsel-oyuncu-veri-seti-ui-inceleme.md) eklendi. Belirli veri seti ve yayın manifest'i üzerinden sayfalı maç günü/oyuncu listesi, oyuncu kimlik filtresi ve H1/H2 × sezon/5/10/20 sayısal ayrıntıları açılır. Toplam, maç başı ve ağırlıklı maç başı değerler; geçerli/eksik/etkin destek, ham/ağırlıklı/20 denemeyle dengelenmiş atış yüzdeleri, rol/oranlar, recency, kalite ve seçili sabit referans görünür. Önceki sezon kartının sayıları bu yanıtta yoktur; exact yayın/kart bağlantısıyla ayrı açılır. Eski set başka bir latest sürümle değiştirilmez; henüz hesaplanmamış günler sıfır istatistik sayılmaz ve sayısal ayrıntı yayın kapısını korur. Ekran okuması üretim veya yeniden hesaplama yapmaz; doğrulama teknik belgede tutulur. Backend/migration, gerçek veri üretimi ve pilot ölçümü yapılmadı. Model eğitimi ve tam sezon pilotu ayrı görevlerde kalır.


1 Kasım'da 18. görevin [bir haftalık izole eşitlik ve performans pilotu](../architecture/tarihsel-oyuncu-veri-seti-haftalik-pilot.md) tamamlandı. Ortak sentetik canonical/annual tabandan klonlanan üç PostgreSQL veritabanında gerçek günlük snapshot/üretim/yayın yolu ile ortak frozen kaynak/kronolojik kuyruk/yayın/model okuma yolu karşılaştırıldı. **17.241 kontrol**, 7 kesim gününün **179 oyuncu-gün** sonucunda H1/H2, sezon/5/10/20 sayısal ve destek/kalite/referans eşitliğini doğruladı. İdempotent tekrar ve üç tamamlanmış gün ardından yeni sağlayıcıyla kurtarma/child retry hazır satırları korudu; canonical review değişimi eski frozen girdiyi değiştirmedi. Süre, EF komut sayıları, gerçek satır/JSON byte/fiziksel saklama ölçümleri [JSON kanıtında](../verification/historical-weekly-pilot.json) kayıtlıdır. Gerçek 32 NBA + 22 ML tablo, 14 view ve migration geçmişi korundu; tüm geçici veritabanları kaldırıldı. Bu sonuç tek haftalık sentetik entegrasyon ölçümüdür; gerçek NBA büyüklüğü veya tam sezon kapasite tahmini değildir. Üretim kodu/migration/UI, gerçek üretim ve model eğitimi değişmedi.

1 Kasım'da 19. görevin [bir aylık ölçek ölçümü](../architecture/tarihsel-oyuncu-veri-seti-aylik-olcek.md) tamamlandı. Ortak 72 maçlık sentetik kaynaktan 7 ve 31 kesimli legacy/shared kohortları dört taze .NET sürecinde, seri olarak çalıştırıldı. Legacy yol günleri sırayla üretip yalnız kimlikleri saklar; sonuç okuma/digest ve raw-prefix audit üretim bellek/süre ölçümünden ayrıdır. **35.410 kontrol**, her haftalık yolda **179**, her aylık yolda **803 oyuncu-gün** için tam model ve raw-prefix eşitliğini, sabit annual/profil bağımlılıklarını ve ay içindeki ilk haftanın değişmemesini doğruladı. Aylık üretim legacy/shared için 62,335/16,615 sn ve 19.588/692 EF komutu; fiziksel saklama artışı 114,281/22,523 MiB olarak ölçüldü. Shared toplam allocation daha düşük olsa da örneklenmiş RSS 271,688 MiB’dan 354,641 MiB’a çıktı; resident RAM iyileşmesi iddia edilmez ve ayrı profiling/optimizasyon işi teknik belgede tutulur. [Makine kanıtı](../verification/historical-monthly-scale.json) ölçüm sınırlarını içerir; eski haftalık rapor değiştirilmedi. Gerçek 32 NBA + 22 ML tablo, 14 view ve migration geçmişi korundu; geçici DB'ler kaldırıldı. Tam sezon kapasite garantisi veya model başarı yüzdesi çıkarılmadı; üretim kodu/migration/UI optimize edilmedi. **Güncel sıradaki görev 20**, kullanıcının UI'dan başlatacağı gerçek tam sezon pilotunu doğrulamaktır.

## 1. Amaç, çıktı ve kapsam

Bu tasarımda **oyuncu kartı, tamamlanmış tek bir sezonun sabit referans profilidir**. Devam eden sezonun form, rol ve istatistikleri **günlük sezon içi durum** olarak ayrı tutulur. Hedef maçın ilk yarısı üçüncü, maça özel gözlem katmanıdır. Tarih başına yeni bir sezon kartı üretmek yerine aynı sezon referansı, farklı günlerin sezon içi durumlarıyla kullanılır.

```text
Önceki tamamlanmış sezonun sabit oyuncu kartı
+ Hedef sezonun maç gününden önce hazırlanmış günlük durumu
+ Hedef maçın ilk yarı gözlemleri (sonraki model aşaması)
→ İkinci yarı modellerinin girdileri
```

Örneğin 2026–27 sezonunda referans 2025–26 kartıdır. Oyuncunun hedef sezondaki 40 maçından sonraki günlük durumu yalnız bu 40 maçla hesaplanır; yeni bir geçerli maç eklendiğinde sonraki günün durumu 41 maça dayanır. 2025–26 kartı değişmez. Roster gözlemi, oynanan maç ve alan bazında geçerli maç sayıları ayrı sayılır; her oyuncunun aynı sayıda maç oynadığı varsayılmaz.

Kart ve günlük durum tek bir “güç/form puanı”na indirgenmez. Dakika/rol, atış hacmi, isabet ve diğer katkılar ayrı boyutlardır. Süre ve üretim toplamları ile maç başı değerler yan yana gösterilir; bunlardan tek başına süre başına verimin veya nedensel yetenek gelişiminin değiştiği sonucu çıkarılmaz.

### Kesin kararlar

- Yaş, doğum tarihi, yaş grubu ve türevleri hiçbir feature, kart, günlük durum veya veri tamamlama gereksinimine alınmaz.
- Temel sayımların gösterimi toplam ve maç başıdır; 36 dakika başına hesap/gösterim v1 kart sözleşmesine alınmaz. İsabet ve açık tanımlı katılım/rol payları ayrı oranlardır.
- Kartın dönemleri yalnız `H1` ve `H2` olur. Çeyrekler bunları üretmek için kaynak olarak korunur; tam maç/REG/çeyrek ayrı kart görünümü değildir.
- Form pencereleri 5/10/20 maçtır; ağırlıklı profillerde yarı ömürler de 5/10/20 maçtır. Pencere uzunluğu ile yarı ömür farklı parametreler olarak adlandırılır.
- Canonical `PlayerId` korunur; sezon geçişi ve takas önceki sezon kartlarını silmez.
- Her tamamlanmış sezon için ayrı kart vardır. Çok sezonlu gelişim, geçmişte tamamlanmış sezon kartlarının karşılaştırılmasıyla ve hedef sezonun ayrı günlük eğrisiyle temsil edilir.
- Günlük sezoniçi ham toplamlar ve pencereler yalnız hedef sezonun kesimden önceki maçlarından oluşur. Önceki sezon sayımları bu toplamlara eklenmez.
- Önceki sezon kartı, yeni sezona tarihsel referanstır; geçmiş takım/ilk beş rolü doğrulanmış güncel rol olarak miras bırakılmaz.
- Devam eden sezon için günlük cron, veri hazırlığını tetikleyecek şekilde tasarlanır. Kaynak tamamlığı doğrulanmadan saat geldi diye güncelleme yayımlanmaz.
- Devrede yıllık/geçmiş hesapları yeniden çalıştırılmaz; hazır yıllık kart ve günlük durum toplu okunur, ilk yarı gözlemleri eklenir. Oyuncu sayısı 24 gibi sabit bir sayıya bağlanmaz.
- Her üretim sürümlü, değişmez ve tekrar üretilebilirdir. Geçmiş günlük durumların üzerine yazılmaz.
- Günlük ve geçmiş tarih aralığı üretimi kullanıcı tarafından UI'dan başlatılır, durumu izlenir, iptal/retry edilir. Ekran açılışı ve kaynak önizlemesi üretmez. Bu teslimde gerçek günlük kayıt üretilmez; cron daha sonraki ayrı adımdır.
- Sabit sezon üretiminde kullanıcı onayıyla `exclude_pending_reviews_v1` kullanılır: current pending/draft incelemeli maçın her iki takımına ait bütün oyuncu gözlemleri hesaplardan ve bütün paydalardan çıkarılır. `KeepsApprovedData=true` olsa da bu açık politikada maç dışlanır. Tam sezon maç/oyuncu evreni korunur; dışlanan maç/review kimliği, sürümü ve oyuncu kapsamı dondurulur. Varsayılan `block` davranışı ve canonical review kuralları değişmez. Onay sonrası dahil etme yeni capture/kart/yayın sürümü gerektirir.
- Bu aşama Model 1, Model 2 veya Model 3'ü geliştirmez. Test akışı ve model başarı ölçümleri gelecekteki değerlendirme sözleşmesidir.

### İlk sürümün planlanan teslimleri

1. Sezon/dönem/alan kalite raporu ve kullanılan değerleri donduran gözlem datasetleri.
2. Tamamlanmış sezon kartları ve hedef sezonun günlük durumları için ayrı, yaşsız hesaplama sözleşmeleri.
3. Kaynak hazır olmasına bağlı günlük cron/worker tasarımı; atomik günlük yayın ve geçmiş günleri yeniden oluşturma akışı.
4. Ayrı sezon kartı/günlük durum API'leri ve mevcut Players içinde karşılaştırmalı UI.
5. Kronolojik test örneği, tahmin/gerçek sonuç ve değerlendirme kayıtlarının tasarımı; gelecekteki modellerle nasıl kullanılacağının tanımı.
6. Tarih sınırı, sıfır/eksik, sezon geçişi, yayın ve kaynak sürümü kurallarını doğrulayacak kabul senaryoları.

Canlı devre verisi toplama, eksiksiz tarihsel aktif kadro, sakatlık tahmini, tracking/on-off etkileri, bahis oranları ve otomatik model eğitimi bu kart aşamasının dışında kalır. Günlük özellik güncellemesi modelin yeniden eğitilmesi değildir. 3. adımda saf hesaplama, 4. adımda kalıcı saklama/run/yayın, 5. adımda kontrollü annual servis/CLI, kaynak manifest hazırlığı ve dört gerçek sezonun tam yayını tamamlandı. Günlük üretimin kullanıcı kontrollü DB/backend/UI altyapısı tamamlandı; gerçek günlük üretim çalıştırılmadı. Birleşik otomasyon, Players/grafik/evidence genişlemesi ve cron sonraki kapsamdır.

## 2. Mevcut proje ve doğrulanan veri

### Kullanılacak mevcut altyapı

| Mevcut yapı | Yararlanılacak taraf | Doğrudan kullanılamayacak varsayım |
| --- | --- | --- |
| `PlayerBoxScore`, `GamePlayer`, `GameScope` | Oyuncu/maç/takım kimliği, dönem katılımı, saniye, temel sayımlar | Maç sonu katılımı hedef maçın devresinde biliniyor sayılamaz |
| `v_player_game_boxscore`, `v_player_period_boxscore` | Review kuralları uygulanan kaynak projeksiyonları | View sonucu tarih kesimi eklenmeden kart girdisi değildir |
| `PlayerQueryService` | LINQ, canonical kimlik, sayfalama, tutarlı okuma örüntüsü | Tüm sezon ve bugünkü son 10 özeti geçmiş bir tarihe bağlanamaz |
| `PlayersPage`, `PlayerDetailPage` | Arama, sezon/takım seçimi, maç/oyuncu dönüşü | Sezon filtresi çok sezonlu kart geçmişini sessizce daraltmamalı |
| EF Core/Npgsql, `NbaDbContext` | Aynı veritabanında açık şema eşlemeleri, migration ve transaction | Yeni ORM, ayrı servis veya yeni veritabanı ilk sürüm şartı değil |
| `ScrapeJobCoordinator` | Kalıcı run durumu ve küçük worker tasarımı için örnek | Kart hesabı scrape HTTP limiter'ına veya scrape iş slot'una bağlanmamalı |

### 27 Ekim 2026 salt okunur veri kontrolü

| Ölçüm | Gözlenen sonuç | Yorumu |
| --- | --- | --- |
| Tamamlanmış normal sezon maçları | 2022–23 / 2023–24 / 2024–25 / 2025–26 için 1.230'ar; 2026–27 için 52; toplam 4.972 | Son kaynak maç tarihi 26 Ekim 2026 |
| Canonical oyuncular | 976; maç katılım kaydı bulunan 975 | Hiç maç geçmişi olmayan oyuncunun da boş kart durumu tanımlanmalı |
| Oyuncu basic kayıtları | Scope 0 ve Q1–Q4'ün her birinde 106.015 satır, 4.954 maç | Periyot satırları doğrulanmış katılmamayı da içerir; satır sayısı katılım sayısı değildir |
| Oynadığı gözlenen satırlarda süre ve şut alanları | Q1–Q3'te kontrol edilen alanlar dolu; Q4'te bir satırda FGA ve 3PA eksik | Bir alanın eksikliği bütün kartı sıfırlamamalı; 2PA da bu satırdan üretilemez |
| Oyuncu advanced kayıtları | Yalnız scope 0; 4.952 maç | Çeyrek/yarı advanced özellikleri hazır kabul edilmez |
| Aktif review durumu | 17 pending, 1 draft, 2 approved | Açık inceleme ve korunan onaylı veri kuralları uygulanmalı |
| Mevcut validation görünümü | 6 maçta toplam 11 oyuncu periyot/toplam sayı uyuşmazlığı | Dışlama alan/dönem bazında gerekçeli olmalı |

Bu sayılar anlık kaynak envanteridir; 4.954 maçın tamamının her kart metriğine kabul edildiğini göstermez. Üretim öncesinde aynı kapsam raporu dondurulmuş dataset için tekrar alınır. Önceki üst plandaki 26 Ekim sayıları tarihsel ölçüm olarak korunur.

## 3. Sezon referansı, günlük kesim ve veri kimlikleri

### 3.1 Sabit sezon kartı ve kullanılabilirlik

Sezon etiketi ile bitiş yılı açık eşlenir: `2025–26 → seasonEndYear=2026`, `2026–27 → 2027`. Hedef sezon S için varsayılan referans S−1 tamamlanmış sezon kartıdır. Kart yalnız kendi sezonunun izinli normal sezon gözlemlerinden hesaplanır. Eski sezon kartları ayrı karşılaştırma/kanıt olarak tutulabilir; çok sezon sayımları tek yıl kartına karıştırılmaz.

Bir sezonun bitiş yılı veya bugünkü tarihin geçmesi tek başına kapanış kanıtı değildir. Kaynak sezon kataloğu, kapsam, beklenen maçların final/ertelenmiş/iptal durumları ve kalite politikasıyla sezon kapatma kontrolü yapılır. Geçerli kapsam ve eksikler kart metadata'sında kayıtlıdır. Devam eden sezonun sonradan hesaplanan yıl sonu kartı, o sezonun ortasındaki bir test için referans olamaz.

Sezon kartı semantic kimliği: `playerId + referenceSeasonEndYear + frozenSourceVersion + profile/calculatorVersion`. Kaynak düzeltmesi veya yöntem değişikliği yeni sürüm üretir; eski kart güncellenmez. Yeni sezonun maçları sabit referansı güncellemez.

### 3.2 Hedef sezonun günlük durumu

```text
targetSeasonEndYear: günlük durumun ait olduğu sezon
asOfDateExclusive: NBA kaynak takviminde YYYY-MM-DD
Günlük duruma giren maçlar:
  season = targetSeasonEndYear
  game_date < asOfDateExclusive
  status=final, game_type=regular_season, counts_toward_regular_season=true
```

`asOfDateExclusive=2026-10-27`, 27 Ekim kaynak tarihli maçları dışarıda bırakır. 2026–27 hedef sezonu için en geç 26 Ekim maçlarından hesaplanan sezon içi durum kullanılır. Aynı kaynak günündeki bütün maçlar aynı gün-başı geçmişini kullanır; erken biten maçın sonucu aynı günün geç maçına eklenmez. Sonuçlar bir sonraki kaynak gününün durumuna girer.

`ScheduledStartAt` bitiş zamanı değildir. Kaynak maç günü, Türkiye/UTC gün değişiminden ayrı tutulur. Aynı gün bitiş sırası güvenilir değilken `game_id` veya başlangıç saatiyle daha ince geçmiş sırası uydurulmaz.

Günlük durum kimliği: `playerId + targetSeasonEndYear + asOfDateExclusive + annualReferenceId/refManifest + frozenCurrentSeasonInputVersion + profile/calculatorVersion`. Aynı kimlik farklı testlerde reuse edilebilir; her test için yeni üretim gerekmez. Günlük yayın manifest'i bütün oyuncuların aynı kesim ve tanım ailesiyle kullanılmasını sağlar.

### 3.3 Zamanlar, başlangıç ve tarihsel yeniden kurma

- `asOfDateExclusive`: kullanılabilecek sportif geçmiş sınırı.
- `includedThroughGameDate` ve kapsanan/beklenen maç listesi: kaynak kapsamının gerçek sınırı; hesap saatiyle karıştırılmaz.
- `sourceCapturedAt`: bugün elde bulunan sayısal değerlerin dondurulduğu an.
- `calculatedAt`: dondurulmuş girdiden kart/durumun üretildiği an.
- `publishedAt`: tutarlı manifest'in okumaya açıldığı an.

Sezon başında current-season örneği 0 olabilir; günlük durum `empty_current_season` olarak geçerli bir sonuçtur ve önceki sezon referansı ayrıca döner. Bir oyuncunun önceki sezon kartı yoksa `annual_reference_missing` belirtilir. Oyuncu otomatik çaylak veya sıfır yetenek sayılmaz. Daha eski bir tamamlanmış sezon fallback'i ancak açık, sürümlü politika ve kaynak sezonu etiketiyle kullanılabilir; gelecek sezon verisiyle boşluk doldurulamaz.

Tarihsel günlük durumlar sezon kronolojik ilerletilerek önceden üretilebilir. Bunlar `historical_reconstruction` olarak etiketlenir: bugün eldeki kaynaklarla o günün geçmişini yeniden kurarız; verinin o tarihte gerçekten kaydedildiğini veya yayımlandığını iddia etmeyiz. Her eğri noktası ve referans havuzu kendi geçmiş sınırına uyar.

## 4. Dönemler, katılım ve sıfır/eksik sözleşmesi

| Kart dönemi | Kaynak | Kullanımı |
| --- | --- | --- |
| `H1` | Tam Q1+Q2 | Önceki maçların ilk yarı profili |
| `H2` | Tam Q3+Q4 | Önceki maçların ikinci yarı profili; gelecekteki süre modeline özellik |

Sezon kartı ve günlük durum iki yarıyı ayrı sunar; tek dönem isteyen API çağrısı açıkça `H1` veya `H2` seçer. Q1–Q4 yarıları türetmek için kaynak/kanıt olarak tutulur; scope 0 geçmiş katılım ve kalite bağlamında kullanılabilir. Tam maç, REG veya çeyrek kart özeti oluşturulmaz. Kaynak toplamı ile çeyrekler aynı toplama eklenmez. Eksik H1/H2 alanları scope 0'dan çıkarılarak doldurulmaz; uzatma H2'ye girmez.

Katılım/kalite durumları en az şu ayrımı taşır:

| Durum | Kart hesabında davranış |
| --- | --- |
| Gözlenen gerçek sayı, `0` dahil | İlgili metrik için geçerli gözlem |
| `participated_in_scope=false` ile açık periyot katılmama | Uygun oyuncu/scope coverage doğrulandığında türetilmiş sıfır süre/sayım; ham null değiştirilmez |
| Önceki maçta doğrulanmış full-game DNP/DND/inactive | O geçmiş maçın katılım/rol kayıtlarına girer; süre sıfırı için kaynak/kapsam kuralları aranır |
| `played` ve kayıtlı `0:00` | Gerçek katılım olabilir; katılım sayılır, gözlem sırf sıfır süre nedeniyle atılmaz |
| Satır yok, bilinmeyen katılım, eksik alan | Sıfır yapılmaz; metrikte eksik katkı olarak raporlanır |
| Review nedeniyle görünmeyen veya alan uyarısıyla null olan veri | Geçerli istatistik gibi kullanılmaz; gerekçe ve etkilenen alanlar korunur |

Her metrik kendi geçerli gözlem kümesini ve örneklemini taşır. Örneğin sayısı bilinen, FGA'sı eksik bir maç sayı özetine katkı sağlayabilir; atış hacmi ve 2PA hesabında kullanılamaz. Geçerli altkümeden hesaplanan sonuç “eksiksiz sezon ortalaması” diye sunulmaz. Mevcut dashboard'un strict null sözleşmesi değiştirilmez; bu kart sözleşmesindeki altküme ve coverage açıkça belirtilir.

İlk yarıda oynamadığı görülen ancak ikinci yarıda oynayabilecek oyuncuları belirleme, kart aşamasının görevi değildir. Kart API'si maçın devresinde kullanılabilir oyuncu listesini tahmin ettiğini iddia etmez.

## 5. İstatistik kataloğu

Her annual/günlük metrik; ait olduğu veri katmanı ve sezonla birlikte `key`, `scope`, `window`, `basis`, `rawValue`, varsa `smoothedValue`, birim, pay/payda, geçerli/dışlanan gözlem sayısı ve kalite durumunu taşır. Sunum yuvarlaması UI'dadır; hesapta erken yuvarlama yapılmaz.

### 5.1 Süre, katılım ve rol

| Metrik | Hesap / payda | Önemli ayrım |
| --- | --- | --- |
| Gözlenen roster maçı | Kaynakta oyuncu katılım kaydı bulunan geçmiş maç sayısı | Takımın bütün maçları veya gerçek uygunluk listesi değildir |
| Oynanan maç / periyot | Kaynak katılım bilgisiyle doğrulanmış katılım sayısı | Yalnız saniye > 0 filtresi kullanılmaz |
| Katılım sıklığı | Oynanan maç / durumu bilinen gözlenen roster maçı | Bilinmeyen durumlar ayrı; sakatlık veya aktiflik olasılığı diye adlandırılmaz |
| Dakika / oynanan maç | Eşleşen geçerli süre toplamı / süre kaydı geçerli oynanan maç | DNP'nin paydaya girdiği başka ortalamayla karıştırılmaz |
| Dakika / gözlenen roster maçı | Doğrulanmış sıfırların da bulunduğu geçerli süre toplamı / uygun gözlem sayısı | Rotasyon dışında kalmayı gösterebilir; eksik satırları sıfırlamaz |
| İlk beş sıklığı | İlk beş başladığı maç / ilk beş bilgisi bilinen oynanan maç | `is_starter=null` paydaya bilinmeyen olarak girmez |
| Yarı dakika profili | H1 ve H2 için ayrı toplam ve maç başı süre | Geçmiş özettir; gelecek süre tahmini değildir |
| H2 süre payı | `ΣH2 saniye / Σ(H1+H2 saniye)`, eşleşen tam gözlemlerden | İki yarının toplam süresi 0 ise null; uzatma paydada yok |
| Sahada kalma oranı | `Σoyuncu saniyesi / Σkapsam saha saati saniyesi` | H1/H2 için maç başına 1.440; N maçta payda N yarıyı içerir |
| Son gözlem / son katılım aralığı | Kaynak günleriyle son gözlem ve son katılımdan geçen gün | Ara nedeni bilinmiyorsa “sakatlık dönüşü” etiketi üretilmez |

Pencerelerde “oynanmış maç” varsayılan olarak tam maçta katıldığı kaynakla doğrulanan maçtır. H1/H2 dakika ortalaması bu maçlar içindeki geçerli yarı gözlemlerini, doğrulanmış yarı sıfırları dahil kullanır. Yalnız seçili yarıda oynadığı gözlenen maçlara koşullu özet istenirse farklı `basis=appeared_in_scope` metriği olur; varsayılan `basis=played_game` ile aynı başlıkta birleştirilmez. Roster sıklığı için üçüncü baz `observed_roster_game` olarak belirtilir.

Pencere oranlarında bütün paydalar aynı gözlem kümesinden toplanır. Ağırlıklı H2 payı `Σ(w*H2 saniye)/Σ(w*(H1+H2 saniye))`, ağırlıklı sahada kalma oranı `Σ(w*oyuncu saniye)/Σ(w*kapsam saha saati)` olur. Birden çok maçın oyuncu saniyesi tek yarının 1.440 saniyesine bölünmez; takımın beş oyuncuya ait toplam süresiyle kapsam saha saati karıştırılmaz.

### 5.2 Atış hacmi, tercih ve isabet

| Metrik | Hesap | Koşul / anlam |
| --- | --- | --- |
| FTA/FTM, 3PA/3PM | `fta/ftm`, `fg3a/fg3m` | Kaynak sayımları |
| 2PA/2PM | `fga-fg3a`, `fgm-fg3m` | Her iki kaynak alanı bilinen aynı dönem |
| Deneme / oynanan maç | İlgili türün geçerli deneme toplamı / katkıda bulunan oynanan maç | Pencere ve kapsam belirtilir |
| 2P/3P deneme payı | `Σ2PA/ΣFGA`, `Σ3PA/ΣFGA` | Geçerli FGA > 0; toplamları 1 |
| FT deneme oranı | `ΣFTA/ΣFGA` | FGA > 0; FT, FGA'nın kategorisi değildir, 1'i aşabilir |
| Gözlenen FT/2P/3P yüzdesi | Aynı geçerli çiftlerde `Σisabet/Σdeneme` | Deneme yoksa null; maç/çeyrek yüzdeleri ortalanmaz |
| Dengelenmiş isabet profili | Bölüm 6.4'teki onaylı günlük hesap; kappa=20 | Ham yüzdeden ve Model 2 maç tahmininden ayrı; gerçek sayımlar korunur |
| eFG | `(ΣFGM + 0.5*Σ3PM)/ΣFGA` | Yardımcı verimlilik ölçüsü; isabet olasılığı değildir, 1'i aşabilir |
| Takım içi atış payları | Oyuncu FGA/FTA/3PA toplamı / aynı maç/scope'ta eşleşen takım toplamı | Takım payı, USG% değildir; eksik takım paydası gizlenmez |

FTA, 2PA ve 3PA adetleri aynı şut fırsatı türüymüş gibi toplamı 1 olan bir possession dağılımına çevrilmez. Kart ham toplamları, maç başı değerleri ve tanımlı oranları ayrı tutar.

### 5.3 Diğer katkılar ve yardımcı bağlam

| Grup | İlk sürüm |
| --- | --- |
| Sayı, asist, top kaybı, faul | H1/H2 toplamları ve maç başı değerleri |
| ORB/DRB/TRB, top çalma, blok | Aynı özetler; savunma yeteneğini tek başına ölçtüğü iddia edilmez |
| AST/TOV | İsteğe bağlı yardımcı oran; TOV=0 iken null, kaynak sayımlar ayrıca görünür |
| Takım/rakip, saha, sezon | Gözlenen maç bağlamı ve filtreleme; doğrudan beceri puanı değil |
| Plus-minus, Game Score ve source advanced | Kanıt/ham veri sekmesinde isteğe bağlı bağlam; ilk kartın zorunlu özelliği değil |

Source TS%, USG%, BPM, rating gibi alanlar yalnız uygun kaynak kapsamı ve review kurallarıyla gösterilebilir. Scope 0 değerleri çeyrek/yarı değeri gibi taşınmaz. V1 gelişim/form/rol sinyalleri bu alanlara bağımlı kurulmaz. Şut konumu, savunmacı mesafesi, gerçek on-court beşli ve takım arkadaşıyla eşzamanlı dakika mevcut box-score'lardan uydurulmaz.

## 6. Sezonluk profil, güncel form ve gelişim yöntemi

İlk yöntem deterministik ve açıklanabilir hesaplamadır; eğitilmiş bir oyuncu modeli değildir. İlk tanım sürümleri `season-card-v1` ve `daily-state-v1` idi. Dışlama/kapsam sözleşmesi annual `season-card-v2`, takas günündeki aynı tarihli birden fazla roster gözleminin yıllık toplamda desteklenmesi `season-card-v3` oldu. Sayısal formüller `player-cards-calculator-v1` kaldı. Günlük yönetim tesliminde daily-state-v2, aynı sayısal kurallara frozen dışlama/kapsam metadata’sı ekledi; geçmiş kayıtlar korunur. Eski annual v1/v2 referanslarının okunması/daily referansı olarak kullanılması desteklenir. Yıllık toplamda aynı tarihli farklı maçlar dahil edilir; bunların gün içi sırası uydurulmaz. Bu oyuncuların sıralı takım dönemleri boş ve açıklamalı olur. Günlük recency pencereleri aynı gün sırası belirsiz birden fazla gözlemi hâlâ reddeder. Bölüm 6 ve 17'deki hesaplama kuralları kullanıcı tarafından onaylandı. Bunlar ölçülmüş optimumlar değil, başlangıç sözleşmesidir; yöntem veya parametre değişikliği yeni sürüm gerektirir.

### 6.1 Sabit sezon kartına giren hesaplar

Yalnız ilgili tamamlanmış sezon kullanılır: H1/H2 sezon toplamları ve maç başı değerler, oynanan/gözlenen maçlar, ham şut yüzdeleri ve o sezonun gözlenen takım/rol dönemleri. Annual kartın ham isabet oranı bölüm 6.4'teki günlük dengelemenin sabit referansıdır; ayrı bir lig önbilgisiyle annual dengeleme v1 kapsamına alınmaz. Sezon içindeki eğri ve sezon sonu yakın dönem özeti varsa ayrı etiketlenir; bütün sezon ortalaması gibi sunulmaz.

Bir sonraki sezonda bu kartın değerleri sabit kalır. İleride lig önbilgisi ayrıca onaylanırsa o da ait olduğu tamamlanmış sezonla sınırlı ve sürümlü olur; hedef sezonun sonradan oluşan lig yüzdesiyle güncellenmez. Eski maksimum performans bugünkü kapasite veya üst sınır sayılmaz.

### 6.2 Günlük sezon içi hesaplar

| Parametre | Onaylı v1 kararı | Geçerli veri kümesi |
| --- | --- | --- |
| Sezon başından günlük kesime toplamlar | Ham sayımlar ve eşleşen paydalar | Yalnız hedef sezon |
| Açık pencereler | Son 5/10/20 oynanmış maç | Yalnız hedef sezonun kesimden önceki maçları |
| Katılım/rotasyon penceresi | Aynı 5/10/20 uzunluklarıyla son roster gözlemleri; bilinmeyen durum pencereyi tüketir, oran paydasına girmez | Oynanan maç penceresinden ayrı baz ve açık gözlem sayısı; eski bilinenle boşluk doldurulmaz |
| Hızlı / orta / uzun ağırlıklı profil | Oynanmış maç yarı ömrü 5/10/20; kullanıcı tarafından onaylandı | Önceki sezon gözlemleri eklenmez |
| Rol/form entegrasyonu | Her 5/10/20 penceresinde aynı süre, katılım, ilk beş ve atış metrikleri; bölüm 6.3'teki sayısal pencere farkları onaylandı | Ayrı sabit son 5/önceki 15 kuralı yok |
| Kart kapsamı | H1 ve H2 ayrı | Çeyrekler yalnız türetme/kanıt kaynağı |

Bir metrik eksik diye daha eski maçlar pencereye doldurulmaz. Sezonun ilk üç maçında “son 5” üç gözlemden oluşur; önceki sezondan iki maçla tamamlanmaz. Önceki sezon karşılaştırması ayrı alan olarak döner. Her metriğin geçerli desteği ve pencerenin kaç güne yayıldığı gösterilir.

```text
N = 5, 10 veya 20
halfLife = N maç
w_i = 2 ^ (-hedef_sezondaki_geçmiş_maç_sırası_i / halfLife)
Ağırlıklı maç başı sayım = Σ(w_i * sayım_i) / Σ(w_i)
Ağırlıklı maç başı süre = Σ(w_i * süre_i) / Σ(w_i)
Ağırlıklı ham isabet oranı = Σ(w_i * isabet_i) / Σ(w_i * deneme_i)
```

Pencere son kaç maçın alındığıdır; yarı ömür eski gözlemin ağırlığının kaç maç sonra yarıya indiğidir. Sayılar eş olsa da anlamları farklıdır. V1'de her N penceresi aynı N yarı ömürle eşlenir; ham/ağırlıklı özetler aynı seçili maçlardan üretilir. En son oynanmış maçın sırası 0'dır; eksik metrik nedeniyle sıra yeniden numaralanmaz. Roster bazında aynı kural kendi gözlem sırasıyla ve açık baz etiketiyle uygulanır.

Aynı geçerli gözlem maskesine ait pay/payda kanalları ağırlıklandırılır; yüzdelerin ortalaması alınmaz. Sıfır denemede ham oran null kalır. Uzun ara profili sıfıra düşürmez; gözlemin eskiliği ayrıca görünür. Sezon başında güncel sezon toplamı sıfırdan başlar, eski yılın kanıtı sabit referans kartında korunur.

### 6.3 Sezonlar arası gelişim ve güncel rol/form

Gelişim ekranı iki ayrı karşılaştırmayı sunar: tamamlanmış sezon kartlarının yıl bazında değişimi ve hedef sezonun günlük ilerleyişi. Ortak metrikler H1/H2 toplamları ve maç başı süre/katkı, katılım, şut tercihi ve isabettir. Oyuncu kartına yaş eğrisi eklenmez; veri başlangıcı kariyer başlangıcı sayılmaz.

Güncel rol kendi hedef sezon gözlemlerinden oluşur. Önceki sezonun ilk beş/süre/takım bağlamı tarihsel referanstır, güncel rolün doğrulaması değildir. Form karşılaştırmalarında önceki sezon ile günlük sezon toplamı/son maçlar ayrı alanlarda gösterilir; farklı örneklem ve kapsam gizlenmez.

Onaylı rol/form entegrasyonu: her 5/10/20 maç penceresi kendi H1/H2 süre, maç başı 2P/3P/FT deneme ve katkı, isabet, ilk beş/katılım ve takım içi pay özetlerini taşır. Aynı baz ve kapsamda `son5-son10`, `son10-son20` ve `son5-son20` farkları açıklanabilir kısa/orta/uzun görünümü verir. Pencereler örtüşür; bu farklar bağımsız örneklem testi veya istatistiksel anlamlılık kanıtı sayılmaz. Roster bazlı katılım ile oynanan maç bazlı hacim aynı paydada karıştırılmaz. Temel değer 0/bilinmiyorsa göreli fark null olur. İlgili destek ve eksikler her farkta gösterilir; az gözlemle kesin rol değişimi etiketi üretilmez.

V1 rol/form değişimini sayısal pencere farklarıyla sunar. Eşik ve teyit gerektiren otomatik `up/down/stable` rol değişimi rozetleri v1 kapsamında değildir; bunlar hesaplama kurallarının tamamlanmasını bekleten açık karar sayılmaz. Yetersiz/eksik destek durumları ayrıca gösterilir. Gelecekte otomatik etiket eklenirse teyit yalnız o güne kadarki kanıtla yapılır, önceki nokta gelecekteki kanıtla yeniden etiketlenmez. Yeni takım dönemi veya az veri ayrıca belirtilir. Otomatik “şut yeteneği arttı” rozeti yerine deneme desteğiyle sayısal fark gösterilir.

Maç başı dakika, deneme ve katkı ayrı gösterilir. Örneğin artan süre ile artan maç başı sayı birlikte görülebilir; bu tek başına süre başına verimin arttığı anlamına gelmez. 36 dakika başına gizli özellik veya otomatik nedensel çıkarım eklenmez. Tek bir form puanı üretilmez.

### 6.4 İki katman arasında isabet referansı

**Karar durumu: Kullanıcı tarafından onaylandı.** Günlük isabet dengelemesinde başlangıç referans ağırlığı `kappa=20` denemedir. Ham sayımlar ve yüzdeler korunur; dengelenmiş oran ayrı yardımcı alandır. Bu onay ayrı bir lig önbilgisiyle annual kart dengelemesini veya otomatik rol değişimi rozetlerini kapsamaz.

Annual kartın ham FT/2P/3P oranı kendi sezonunun isabet/deneme toplamıdır. Her günlük H1/H2 ve atış türü için aynı yarı ve türdeki önceki sezon oranı referans alınır. Lig/diğer oyuncu önbilgisiyle annual dengeleme ve daha eski sezon/lig fallback'i v1 dışında kalır.

Günlük ham oran yalnız hedef sezon verisidir. Her 5/10/20 penceresindeki eşleşen ağırlıklı sayımlarla ayrı dengelenmiş profil şöyle hesaplanır:

```text
p_daily_profile = (M_current_weighted + kappa * p_annual_reference)
                  / (A_current_weighted + kappa)
```

Önceki sezonun bütün denemeleri günlük toplama eklenmez; etkisi `kappa=20` ile sınırlanan bir referanstır. Bu ağırlık ilgili FT/2P/3P türüne ayrı uygulanır; 20 maç veya gerçek atış kaydı değildir. Aynı eski sayımlar hem güncel gözlem hem önbilgi olarak tekrar sayılmaz. V1 için başlangıç değeri 20 olarak sabittir. Gelecekte başka kappa değerleri karşılaştırılırsa yalnız geçmiş geliştirme aralığında ve yeni tanım sürümüyle değerlendirilir. Kart alanları, günlük değerler ve iki katmanı birleştirme ayarları test başlamadan sabitlenir; bütün metrikler için tek %70/%30 karışım zorunlu değildir.

Basit, ağırlıksız örnek: önceki sezon üçlük oranı %40; güncel seçili örnekte 4 denemede 2 isabet varsa ham oran %50'dir. Referansa 20 denemelik etki verilirse ayrı dengelenmiş profil `(2 + 20*0.40)/(4+20) = %41,67` olur. Gerçek kayıt yine 2/4 ve %50'dir; 20 sanal deneme gerçek toplamda saklanmaz. Güncel deneme sayısı arttıkça aynı sabit referansın göreli etkisi azalır. Ağırlıklı uygulamada formüle ham adetler değil eşleşen ağırlıklı isabet ve denemeler girer; örnek, maç özelinde isabet tahmini değildir.

Geçerli annual referans ve sıfır güncel denemede dengelenmiş değer referanstan gelir, `annual_only=true` ve güncel destek 0 gösterilir; ham güncel yüzde null kalır. Annual referans veya ilgili yarı/türün kullanılabilir oranı yoksa ham güncel değer korunur, dengelenmiş alan null ve eksik referans gerekçesi açık olur; kart yokluğu `annual_reference_missing` ile belirtilir. Daha eski sezon/lig referansı sessizce uygulanmaz. Kappa=0 bu v1 sözleşmesi değildir; gelecekte böyle bir sürüm tanımlanırsa kişisel deneme varsa ağırlıklı ham oran, deneme yoksa null üretmelidir.

Bu profil Model 2'nin o maçın ikinci yarı isabet tahmini değildir. Model 2 daha sonra sezon kartını, günlük durumu ve devre gözlemlerini kullanacaktır.

### 6.5 Destek ve belirsizlik

Annual ve günlük metrikler ayrı maç/saniye/deneme, dışlama, son gözlem ve yöntem bilgisi taşır. Genel “güven %87” yoktur. `n_eff_games=(Σw)^2/Σ(w^2)` maç ağırlığı desteğidir; bağımsız atış sayısı değildir. Ham ağırlıksız oran için Wilson aralığı yardımcı olabilir; ağırlıklı/dengelenmiş profil veya gelecek maç için kalibre edilmiş band diye sunulmaz. V1 temel gösterimi toplam ve maç başıdır; geçmiş dağılım veya belirsizlik bandı zorunlu ek görünüm değildir. Yöntemi tanımlanmayan band çizilmez. Yöntem kaynakları bölüm 18'dedir.

## 7. Takım/rol dönemleri ve sezon geçişi

Takım dönemi oyuncunun ardışık maç/katılım kayıtlarında gözlenen franchise dönemidir. `TeamSeasonId` her sezon değişebilir; bu tek başına takas değildir. A → B → A ayrı üç dönemdir. Kaynakta işlem tarihi yoksa “Yeni takımda ilk gözlenen maç” denir; resmî takas tarihi veya sözleşme başlangıcı iddia edilmez.

Annual kart ilgili sezonun tüm gözlenen takım dönemlerini kendi bağlamıyla saklar. Hedef sezondaki günlük durum ise o sezonun dönemlerini ve güncel gözlenen rolü ayrı tutar. Önceki yılın takımını güncel üyelik olarak göstermez. Yeni takımda az örneklem varsa önceki katkı geçmişi referansta korunur, güncel rol `insufficient_evidence` olabilir.

Rol vektörü H1/H2 süre toplamı ve maç başı süre, ilk beş/katılım, maç başı atış hacmi ve takım deneme paylarından oluşur; bölüm 6.3'teki onaylı entegrasyonla aynı 5/10/20 pencerelerinde temsil edilir. Güncel depth chart veya manuel kart yerleşimi geçmiş rol/kadro kanıtı değildir. Uzun gözlem boşluğu ayrıca gösterilir; nedeni bilinmeden sakatlık/ayrılık etiketi üretilmez. Takas sonrasında sabit annual kart yeniden yazılmaz; değişim günlük durum ve dönem eğrisinde izlenir.

## 8. Hazırlanacak ve saklanacak datasetler

| Dataset | Birim / içerik | Üretim ve saklama kararı |
| --- | --- | --- |
| D0: kaynak/kalite envanteri | Sezon × kaynak günü × scope × alan; beklenen ve alınan maçlar, review ve eksikler | Her capture/yayın için saklanan rapor; teknik başarıdan ayrı kaynak tamamlığı |
| D1: dondurulmuş girdiler | Seçilmiş oyuncu/maç/periyot değerleri, paydalar, kaynak/review sürümleri | Kullanılan sayısal değerlerle immutable snapshot; yalnız ID listesi yeterli değil |
| D2: dönem projeksiyonları | H1/H2 ve eşleşen takım paydaları | D1'deki Q1–Q4'ten deterministik hesap; çeyrekler kaynak kanıtıdır, ayrı kart çıktısı değildir |
| D3: sezonluk sabit kart | Oyuncu × tamamlanmış sezon × tanım/veri sürümü | Sezon kapanışında veya geçmiş sezonlar için bir defalık batch; düzeltme yeni sürüm |
| D4: günlük sezon içi durum | Oyuncu × hedef sezon × kaynak gün kesimi × sürüm | Günlük cron/backfill; yalnız hedef sezon prefix'i ve bağlı annual referans ID'si |
| D5: günlük yayın manifest'i | Hedef sezon × gün kesimi; oyuncu evreni, item bağlantıları, readiness ve sürümler | Aynı günün tutarlı durum setini atomik yayımlar; değişmeyen çıktılar reuse edilebilir |
| D6: eğri/kanıt ve doğrulama örnekleri | Annual sezon karşılaştırmaları, günlük noktalar, kaynak kanıtı ve fixture'lar | Ham/dengeli/eksik ayrımıyla saklanan veya frozen girdiden okunan projeksiyon |
| D7: devre test örnekleri | Maç × oyuncu; annual/daily ID'leri ve Q1+Q2 gözlemleri | Gelecekteki model aşamasının ayrı sözleşmesi; bu güncellemede üretilmez |
| D8: gerçek hedefler, tahminler ve skorlar | Q3+Q4 gerçekleri; model sürümü/prediction ve değerlendirme | Özelliklerden ayrı, gelecekteki kronolojik test kayıtları; bölüm 14 |

D1 asgari olarak canonical kimlikleri, kaynak tarihini/sezonunu, saha/rakip bağlamını, scope katılımını, nullable sayımları, süreyi, coverage/alan uyarılarını, review ID/sürüm/görünürlüğünü ve kaynağı dondurur. Ham null ile türetilmiş sıfırın dayanağı korunur. Referans/payda agregaları da kullanılan kesim ve değerleriyle sürümlenir.

Annual dışlama politikasında D1 sayısal satırları yalnız dahil edilen maçları taşır. `review_policy` ve `excluded_games_json` typed snapshot alanları, tam katalog içindeki dışlamaları ve bütün o maçların roster/review kanıtını ayrıca saklar. `CardSeasonCoverage`, tam/dahil/dışlanan sezon maçı ve oyuncunun dahil/dışlanan gözlem sayılarını taşır. Sadece dışlanan maçlarda görülen oyuncu `no_usable_history`, hiç roster geçmişi olmayan oyuncu `no_history` olarak ayrılır; ikisi de hedef oyuncu evreninden silinmez. Kullanılabilir veri bulunan oyuncuların paydaları yalnız dahil edilen gözlemlerden hesaplanır.

Sezon kartının D1'i kendi sezonuyla; günlük D1 hedef sezonun `game_date < D` gözlemleriyle sınırlıdır. Annual referans bağımlılığı ayrı ID/hash olarak tutulur. Bu iki veri kümesi birbirine eklenerek günlük sezon toplamı yapılmaz.

H1/H2 alan bazında tam yarı koşuluyla üretilir; eksik Q4 scope0'dan tamamlanmaz. Eşleşen takım paydası yoksa takım payı null kalır, oyuncunun diğer geçerli metrikleri hesaplanabilir. Ham `nba` arşivinin tamamını çoğaltmak gerekmez. Yaş/profil/sakatlık kaynağı bu kart aşamasının önkoşulu değildir.

Mevcut en eski tam sezon 2022–23 olduğundan önceki sezon referansıyla tam akış 2023–24'ten başlayabilir. 2022–23'ün kendi maçlarını aynı protokolle test etmek için 2021–22 verisi veya önceden belirlenmiş açık cold-start politikası gerekir; sonraki yıllardan kart ödünç alınmaz.

## 9. Önerilen veritabanı ve yayın yapısı

Yeni türetilmiş nesneler için `ml` şeması kullanılır. Aşağıdaki on bir tablo 4. adımda EF/Npgsql ve açık `.ToTable(..., "ml")` eşlemeleriyle uygulandı. Canonical `nba` kaynak fact'leri, kimlikler ve review kayıtları korunur; yeni migration mevcut `nba.__EFMigrationsHistory` üzerinden izlenir.

| Mantıksal tablo | Anahtar / içerik | Temel kural |
| --- | --- | --- |
| `ml.card_calculation_profiles` | Annual/daily tanım türü, version, calculator/numeric-contract sürümleri, parameters/whitelist, profile hash | Değişmez; parametre veya algoritma düzeltmesi yeni sürüm |
| `ml.card_input_snapshots` + `ml.card_input_rows` | Kaynak sezon/gün sınırı, frozen seçili değerler, kalite ve provenance, input hash | Annual ve current-season girdi kapsamları ayrı; yalnız snapshot ID değil değerler de sabit |
| `ml.player_season_cards` | Oyuncu, referenceSeasonEndYear, frozen input/profile, payload/result hash | Tek tamamlanmış sezon; semantic kimlikte tekil ve immutable |
| `ml.player_season_daily_states` | Oyuncu, targetSeasonEndYear, asOfDateExclusive, current input/profile ve annual dependency hash; ham/günlük/dengeli payload | Annual referans ID'si veya açık missing durumu; yalnız hedef sezon prefix'i |
| `ml.card_generation_runs` + `ml.card_run_items` | İş türü, sezon/kesim/oyuncu kapsamı, idempotency, faz/durum, sayaçlar, item sonucu | Item'lar annual veya daily sonuç kimliğine bağlanır; farklı run'lar aynı sonucu reuse edebilir |
| `ml.card_publications` | Annual/daily manifest; `publicationScope=full/subset`, beklenen oyuncu ID kümesi/hash'i, kaynak maç kümesi, ref/input/profile sürümleri, readiness/kalite, publication durumu | Teknik run başarısından bağımsız yayın kabulü; subset yayın global günlük head olamaz |
| `ml.card_publication_items` | Manifest × oyuncu; ilgili annual/daily sonuç ID'leri, sonuç/eksik referans durumları | Gerçek ID kümesi beklenen kümeyle eşleşir; yalnız sayı eşitliği yeterli değil |
| `ml.card_publication_heads` | Yayın ailesi/sezon/kesim/tanım için seçilen manifest; güncel daily head | Doğrulanan immutable manifest'e atomik pointer; staging/partial/subset global head olamaz, current kesimi gerileyemez |
| `ml.player_profile_curve_points` | Bağlı annual/daily sürüm ve kaynak gün/maç; sayfalanabilir metrik/destek/kanıt | Annual yıl karşılaştırması ile current-season eğri farklı türler |

Canonical FK'lerde cascade delete kullanılmaz. Liste/API erişimi yalnız run kimliğine değil yayın manifest'ine bağlanır. Sonuç nesnesi run veya manifest'in tek sahibine ait değildir; reuse item bağlantılarıyla temsil edilir. Daily semantic kimliğinde annual dependency hash'i, missing referansı da kapsayan boş olmayan bir değer olarak tutulur; nullable FK tek başına tekillik için yeterli sayılmaz.

Tipli kimlik/kesim/status/sıralama kolonları ile sürümlü geniş payload JSONB birlikte kullanılabilir. Başlıca indeksler: annual `(player_id, reference_season_id, profile_id)`; daily `(player_id, target_season_id, as_of_date_exclusive, profile_id)`; girdi `(snapshot_id, player_id, game_date)`; item `(run_id,status)`; publication item `(publication_id,player_id)`; eğri sürüm/tarih. Veri/ref/profile/hesaplayıcı bileşenleri semantic unique sonuç kimliğine girer.

Hash sıralanmış kullanılan değerler, null/coverage/review anlamı ve sözleşme sürümlerinden üretilir; `calculatedAt` veya JSON alan sırası aynı sonucu değiştirmez. `calculatorVersion` ve sayısal/serileştirme sözleşmesi reuse denetimine girer. Aynı veri/tanım/hesaplayıcı/annual bağımlılık/kesim aynı sonucu vermelidir. Build/commit ayrıca provenance'dır.

Şema ve kalıcılık `20261028105310_AddPlayerCardStorage`, explicit review dışlama alanları/DB korumaları `20261028120157_AddPlayerCardReviewExclusions` ile kuruldu. `full` yayın seçili ve beklenen oyuncu kümelerinin eşitliğini, maç katalog/kapanış kanıtını ve kabul edilen kalite politikasını ister. Annual `prepare` saklanan takvim/box-score hash’leri, bütün aylık zincir ve canonical maç/takım eşleşmeleriyle bu kanıtı hazırlar; current/onaysız review maçları ayrıca dışlanır. Günlük/birleşik kaynak koordinasyonu 8. adımdadır. [Veritabanı](../architecture/oyuncu-kartlari-veritabani.md) ve [üretim](../architecture/oyuncu-kartlari-sezon-uretimi.md) belgeleri ayrıntıyı açıklar.

## 10. Backend, günlük cron ve üretim yaşam döngüsü

### 10.1 Bileşenler

| Katman | Önerilen yapı | Sorumluluk |
| --- | --- | --- |
| Domain | `PlayerSeasonCard`, `PlayerSeasonDailyState`, `CardPublication`, profile/run durumları | Sabit annual ve tarihli daily sonuçların ayrılması |
| Application | `ISeasonCardQueryService`, `IDailyStateQueryService`, `IPlayerProfileResolver`, generation hizmetleri | Hedef/referans sezon ve yayın seçim sözleşmeleri |
| Application / saf hesap | `ScopeProjector`, `SeasonCardCalculator`, `DailyStateCalculator`, pencere/rol/isabet hesapları | Yaşsız, deterministic, DB'den bağımsız özellik üretimi |
| Application / portlar | Input reader, frozen store, readiness reader, publication store | Kaynak seçimi ile hesap/yayın sınırları |
| Infrastructure | EF input/snapshot, sonuç/run/publication repository'leri | Batch sorgular, transaction, hash ve sayfalama |
| API / hosting | İnce annual/daily controller'lar, `PlayerProfileJobCoordinator`, günlük tetikleme adaptörü | Tek worker, kaynak hazır olma denetimi, cron/backfill/manual işleri |

Yeni servis, dağıtık job ürünü veya Python/MCMC runtime v1 şartı değildir. Cron, uygulama aşamasında seçilecek backend/host zamanlayıcısının üretim akışını tetiklemesidir; bu belge Codex otomasyonu veya işletim sistemi cron kaydı kurmaz. Zamanlayıcı ve worker aynı duplicate-safe generation hizmetini çağırır.

### 10.2 Günlük işin günü ve tetiklenmesi

`businessDate=D`, güncellenmesi beklenen NBA kaynak maç günüdür; hazırlanacak günlük durum kesimi `D+1` olur. Host/Türkiye gece yarısı kaynak günü olarak kullanılmaz. İleride konfigüre edilecek cron ifadesi, zaman dilimi, kontrol/tekrar aralığı ve gecikme sınırı ayrı ayarlardır; bu belgede gerçek saat veya etkin cron tanımı kaydedilmez.

Saat yalnız kontrolü tetikler. Tercih edilen bağımlılık: ilgili kaynak maç günü verisi içeri alındıktan sonra kalite/readiness kontrolü ve günlük üretim. Scrape run'ın `succeeded` olması beklenen bütün maçların ve alanların mevcut olduğunu tek başına kanıtlamaz. Final/ertelendi/iptal ayrımı ve beklenen maç ID kümesi kaynak kataloğuyla doğrulanır. Günün beklenen kümesi bilinmiyorsa kaynak tamamlığı `unknown` kalır.

Cron hedef kümesi o kesimde bilinen canonical oyuncu/kadro gözlemlerinden ve seçili annual referans evreninden kurulur; ID kümesi manifestte sabitlenir. Sabit 24/30/450 gibi oyuncu sayısı kullanılmaz. Tarihsel üretimde gelecekteki ilk katılım veya bugünkü depth chart geçmiş günün oyuncu evrenini doldurmaz. Gözlenmemiş oyuncu ile teknik olarak hesaplanamamış oyuncu farklı durumlardır.

### 10.3 Kaynaktan yayınlamaya akış

1. İş türü (`annual`, `daily`, `historical_daily_backfill`), kaynak sezon/gün, profil, ref manifest ve oyuncu hedefleri doğrulanır. Mantıksal iş anahtarı duplicate cron tetiklerini birleştirir; idempotency ayrıca korunur.
2. Beklenen kaynak maçları ve zorunlu coverage/kalite politikası ön kontrolden geçirilir. Eksik kaynak `waiting_source`, kabul edilemeyen kalite `blocked_quality`; teknik exception `failed` olarak ayrılır. Önceki yayın korunur; readiness sağlanınca yeniden deneme mümkün olur. Bu ön kontrol tek başına yayın kanıtı değildir.
3. Annual için sezon kapanışı doğrulanır; günlük için exact annual dependency manifest sabitlenir. Kullanılan değerler/paydalara ek olarak yetkili beklenen maç ve oyuncu kümeleri ile coverage/review/kalite kanıtları aynı repeatable-read capture içinden dondurulur. Günlük kaynak tamamlığı hedef sezonun bütün gün kesimini veya aynı kaynak/kalite sürümleriyle doğrulanmış önceki complete manifest ve sonraki deltayı kapsar; yalnız son günün dolu olması yeterli değildir. Ön kontrol ile capture arasında kaynak değişmişse karar frozen capture kanıtına göre yenilenir.
4. Snapshot `ready` olmadan hesap girdisi olarak açılamaz. Canonical SELECT ve `ml` INSERT aynı capture transaction'ındaysa `READ ONLY` ilan edilmez. Hesaplama uzun transaction dışında frozen girdide yapılır.
5. Annual kartlar veya tüm hedef oyuncuların daily durumları hesaplanır. Günlük işlem annual kartı yeniden hesaplamaz. Yeni hedef sezon maçı yalnız current-season değerlerini değiştirir. Önceki yıl referansı ile güncel 40→41 maç artışı ayrı kalır.
6. Sonuçlar ve item bağları kalıcı staging'de yazılır. Bilinen `no_history`, `empty_current_season`, `annual_reference_missing` açıklamalı hesap sonucudur; teknik hata değildir. Alan eksikleri profilin açık nullable/coverage politikasına göre raporlanır; gizlenmez.
7. Yayın kabulü frozen capture kanıtı üzerinden ayrı denetlenir: exact hedef ID kümesi, zorunlu kaynak kapsamı, kabul edilen kalite politikası, bütün item sonuçları ve dependency tutarlılığı. `run=succeeded`, `sourceCoverage=complete` ve `publication=published` farklı anlamlardır.
8. Şartlar sağlanırsa immutable manifest ve uygun head tek transaction ile yayımlanır. Bir oyuncunun teknik hatası veya eksik zorunlu kaynak yeni head'i ilerletmez. Başarılı staging sonuçları teknik retry'de reuse edilebilir. Head güncellemesi yayın ailesi/sezon/profil/kapsam ve kesim koşullarıyla atomik yapılır: eski günlük backfill kendi exact-kesim head'ini güncelleyebilir; global current daily head daha eski kesime gerileyemez. Aynı kesimin düzeltmesinde beklenen önceki head/sürüm denetlenir.

Maç olmayan gün, beklenen maç kümesinin gerçekten boş olduğu doğrulanmışsa geçerli bir yayın günüdür. Önceki değerler korunabilir; yeni gün için doğru kesim/recency metadata'sı oluşturulur. Değişmeyen sayısal payload reuse edilebilir, eski kesim yeni tarihmiş gibi gösterilemez. Yalnız yeni oynayanları güncellemek şart değildir: DNP/rol ve kullanılıyorsa ortak referans değişimleri başka oyuncuları da etkileyebilir. V1'de açık hedef evrenin tamamını toplu işlemek, optimizasyondan önce doğrulanır.

### 10.4 İşletim, retry ve önceki yayın

Tek sınırlı worker/sıra yeterlidir; scrape HTTP limiter'ı ve scrape slot'u paylaşılmaz. HTTP bağlantısı kapanması işi iptal etmez. V1 tek etkin worker lideri dedicated-session advisory lock ile belirlenir; lock almayan recovery yapmaz/iş kabul etmez. Bağlantı/sahiplik kaybında yazma ve kabul durur; ikinci proses canlı işi yetim kapatamaz.

Aynı iş anahtarı/aynı kaynak revision'ı duplicate üretim yaratmaz. Teknik retry aynı frozen input, annual dependency, profil ve kesimle başarısız/yarım item'ları yeniden dener; ilk yayının bütün beklenen oyuncu kümesini miras alır ve önceki başarılı staging sonuçlarını item bağlarıyla tamamlar. Retry'nin dar hesaplama hedefi yayın evrenini küçültmez. Elle seçilmiş oyuncu-altkümesi işleri `publicationScope=subset` ailesinde kalır; global full günlük head'e terfi edemez. Kaynak veya annual düzeltmesi yeni revision/capture/manifest üretir. Capture tamamlanmamışsa aynı girdiyle retry garantisi verilmez; yeni snapshot olduğu açıkça kaydedilir.

Run: `queued/capturing/running/succeeded/partial/failed/cancelled/interrupted`; readiness ve publication bunlardan ayrıdır. `waiting_source/blocked_quality` hazır olma gerekçesidir, sahte teknik başarı değildir. Restart'ta eski liderin yetim işleri interrupted kapanır; staging çıktılar korunur. Staging/kısmi run yalnız teşhis içindir, güncel yayın diye seçilmez.

Önceki yayımlanmış batch hata durumunda kaybolmaz. İstenen kaynak gününü karşılamıyorsa UI/API açık `stale_for_requested_cutoff` döndürür. Canlı fallback politika ile açıkça seçilebilir ve kaydedilir; tarihsel test bugünkü latest'e veya sessiz önceki-gün fallback'ine düşmez. Günlük iş yalnız özetleri hazırlar; devrede gerekli oyuncuların annual/daily kayıtları batch okunur ve Q1+Q2 bağlamı eklenir. O sırada kariyer/pencere hesabı yeniden yapılmaz.

## 11. API ve DTO tasarımı

GET üretim başlatmaz. Referans sezonu, hedef sezonu, annual manifest'i ve günlük batch ayrı kimliklerdir. Örneğin targetSeasonEndYear=2027 için varsayılan referenceSeasonEndYear=2026'dır. Belirsiz bir “sezon/kart” seçimi bu ikisini karıştırmaz.

| Uç grubu / önerilen uç | Amaç |
| --- | --- |
| `GET /api/player-cards/profiles` | Annual/daily tanım sürümleri |
| `POST /api/player-cards/runs` | Açık annual/daily/backfill iş isteği; 202, runId, Location |
| `GET /api/player-cards/runs/{id}` ve `/items` | İş/readiness/kalite; bütün hedefler ve hatalar |
| `POST .../{id}/cancel` ve `/retry` | Kontrollü iptal; aynı frozen girdiyle teknik retry |
| `GET /api/player-cards/annual?seasonEndYear=2026&publicationId=...` | Tamamlanmış sezonun sabit yayın/kart listesi |
| `GET /api/player-cards/daily-batches?targetSeasonEndYear=2027` | Günlük kaynak kesimleri, hazır olma ve yayın geçmişi |
| `GET /api/player-cards/daily-batches/{id}/players` | Aynı batch ve kesimde kararlı oyuncu listesi |
| `GET /api/player-cards/resolve?playerId=42&targetSeasonEndYear=2027&asOfDateExclusive=2026-10-27&dailyBatchId=...` | Uyumlu annualCardId + dailyBatchId/dailyStateId çiftini çözmek; pinned listeden aynı batch korunur |
| `GET /api/player-cards/annual/{cardId}` ve `/daily-states/{stateId}` | Ayrı immutable sonuçlar |
| `GET /api/player-cards/player-view?playerId=42&annualCardId=...&dailyBatchId=...&dailyStateId=...&scope=H1` | Sabit referans ile güncel sezon durumunu tek tutarlı okuma içinde sunmak; scope yalnız H1/H2 |
| Sürüme sabit `/series` ve `/evidence` uçları | Aynı annual/daily bağlamın eğri, kaynak ve dışlama kanıtı |

İş isteği örneği gelecekteki sözleşmedir, bu çalışmada gönderilmez:

```json
{
  "kind": "daily",
  "targetSeasonEndYear": 2027,
  "asOfDateExclusive": "2026-10-27",
  "annualPublicationId": 12,
  "dailyProfileVersion": "daily-state-v1-draft",
  "allKnownPlayersAtCutoff": true,
  "idempotencyKey": "request-specific-uuid"
}
```

Annual isteği source/referenceSeasonEndYear ve kapanış kanıtını; backfill isteği açık hedef sezon/tarih aralığını taşır. Boş playerIds dizisi bütün arşiv anlamına gelmez. Cron ve manuel istek aynı servis/kilit/semantic anahtarlardan geçer; ayrı hesap algoritmaları olmaz.

Liste yayın ID'sine sabitlenir; staging run'a göre büyüyen offset listesi yoktur. PageSize üst sınırı 100, eğri sayfası başlangıç önerisi 500'dür. Oyuncu, annual referans, günlük kesim, target sezon ve profil bağımlılıkları backend'de birlikte doğrulanır. Çelişen ID'lerle iki farklı tarih birleştirilmez.

Resolver açık batch/kesimde yalnız o kapsamı kullanır. `dailyBatchId` verilmişse aynı günün başka revision veya profilini seçmez; annual bağımlılığı bu batch'in manifest'inden çözülür. Batch kimliği verilmemiş canlı ilk seçimde çözülen kimlikler yanıta eklenip istemcide sabitlenir. Hedeflenmeyen oyuncu `not_built`, hesaplanmış boş geçmiş `no_history`, hedef sezonda henüz maç yokluğu `empty_current_season`, eski kart eksikliği `annual_reference_missing` olur. Annual var daily üretilmemişse kısmi görünüm dönebilir; daily=0 ölçümü uydurulmaz.

Güncel canlı çözümleme yalnız ilk seçimde en son uygun yayımlanmış batch'i bulur; sonra exact ID'ler URL'ye sabitlenir. Geçmiş seçimde exact targetSeason/kesim gerekir. Yayınlanmamış/eksik geçmiş gün için bugün veya sonraki günden veri seçilmez; backfill gereği açık döner.

| Yanıt grubu | İçerik |
| --- | --- |
| `selection` | PlayerId, target/reference sezon, annualCardId, annualPublicationId, dailyBatchId, dailyStateId, asOfDateExclusive, scope |
| `annualReference` | Sabit yıllık metrikler, tarihsel takım/rol, destek ve annual sürümleri |
| `currentSeason` | Sezon toplamları, son maç pencereleri, ağırlıklı profiller, güncel gözlenen rol ve farklar |
| `readiness` | Beklenen/kapsanan kaynak günü ve maçlar; missing/excluded; coverage/quality/publication ayrı durumlar |
| `provenance` | Kaynak/capture/hesap/yayın zamanları, dependency/hash/calculator sürümleri; historical_reconstruction |
| `metrics/support` | Aynı geçerli pay/payda, yöntem/birim/örneklem; ham/dengelenmiş değer ayrımı |
| `links` | Exact kimliklere sabit kanıt/eğri; sonraki model aşaması için devre bağlamı ayrı |

Yaş/doğum tarihi DTO'larda yoktur. Saniye, adet ve oran canonical birimlerde döner; eFG ve FTA/FGA'nın üst sınırı 1 varsayılmaz. Liste özetleri toplu üretilir, oyuncu başına ayrı ağ çağrısı yapılmaz. 400 geçersiz seçim, 404 tanınmayan kayıt, 409 çakışma/uyumsuz sürüm, 503 worker/depo hazır değil davranışı sürer; açıklamalı veri eksikliği 500 değildir.

## 12. UI: sabit sezon kartı ve günlük sezon durumu

### 12.1 Seçimler ve görünüm

28 Ekim 2026 ilk yönetim teslimi: ayrı **Oyuncu kartları** menüsü ve `#/player-cards/daily` ekranı eklendi. Sezon/referans/tarih aralığı, kaynak önizlemesi, açık başlatma, gün/oyuncu ilerlemesi, durdurma/retry, yayımlanmış batch oyuncu listesi ve H1/H2 sezon/5/10/20 sonuç tabloları kullanılabilir. Bu seçim günlük üretimin UI'dan yönetilmesi isteğine dayanır. Aşağıdaki Players entegrasyonu ve gelişim grafikleri sonraki geniş kapsamdır; ilk teslimde tamamlandı sayılmaz.

Mevcut Players içinde “Oyuncu kartı” ve “Maç/sezon verileri” görünümleri korunur. Yeni kart görünümü hedef sezonu seçtirir; çözülen önceki referans sezonu açıkça gösterir. Örnek: “Hedef: 2026–27; sabit referans: 2025–26; günlük kesim: 27 Ekim'den önce”. Sezonlar arası karşılaştırma için diğer tamamlanmış kartlar ayrıca seçilebilir; gerçek test referansı sessizce değiştirilmez.

```text
Oyuncu adı       [Oyuncu kartı] [Maç ve sezon verileri]
Hedef sezon: 2026–27      Günlük kesim: 27 Ekim'den önce
Sabit referans: 2025–26   Kaynak: beklenen / kapsanan gün · yayın durumu

[Sabit sezon kartı]                  [Güncel sezon durumu]
2025–26 süre/rol/atış/isabet          2026–27 toplamlar · son 5/10/20
Geçmiş gözlenen takım/rol             Güncel gözlenen takım dönemi
Annual örneklem ve kalite             Form/rol farkları · günlük örneklem

[Sezon kartlarını karşılaştır] [Hedef sezon günlük eğrisi]
H1 / H2 · toplam / maç başı · son 5 / 10 / 20 · ham noktalar · profil çizgileri · tablo alternatifi
FT/2P/3P: sayımlar · ham yüzde · ayrı dengelenmiş referans
[Kaynak ve yöntem] [Kullanılan/dışlanan maçlar] [Üretim geçmişi]
```

Annual rolün eski takımı veya ilk beşi güncel oyuncu rolü diye gösterilmez. Hedef sezon gözlemi yoksa açık durum gösterilir; annual referans okunabilir kalır. Annual yıl karşılaştırma grafiği ile current-season günlük çizgisi aynı kesintisiz seri gibi sunulmaz. Sezon ortasında hedef yılın ileride oluşacak yıl sonu kartı geçmiş günün yanına varsayılan olarak getirilemez.

### 12.2 Sürüm sabitleme ve grafikler

```text
#/players/detail?playerId=42&view=card&targetSeasonEndYear=2027&annualCardId=123&dailyBatchId=456&dailyStateId=789&scope=H1
```

Bütün ID'ler backend'de uyumlu çözülür. CardId'siz PlayerName bağlantısı resolver üzerinden aynı hedef/batch kapsamına girer. “Latest” ilk seçimde çözülüp URL'ye replace ile sabitlenir. Yeni batch yayımlanırsa “Yeni günlük veri hazır” bildirimi verilebilir; açık ekranın değerleri ve URL sessizce değişmez.

Liste aynı hedef sezon/kesim/annual referans manifest/daily batch bağlamında sayfalanır. Grafik veya kanıt sayfası değiştirmek hesaplama penceresini yeniden başlatmaz. Sezon/takım/görünür tarih filtreleri gösterim kapsamıdır; üretim girdisini değiştiren seçim ayrı sürüm ister.

Ham/dengeli profil, geçmiş dağılım ve yöntemli örneklem aralığı ayrı etiketlenir. Profil değeri Model 1 dakika veya Model 2 ikinci yarı isabet tahmini olarak adlandırılmaz. Resmî işlem kaynağı yoksa “Yeni takımda ilk gözlenen maç” kullanılır. Veri boşluğu sıfır çizgisi gibi birleştirilmez.

### 12.3 Günlük cron ve yayın durumu paneli

Players içindeki üretim paneli annual hazırlığı, günlük işler ve tarihsel backfill'i ayırır. Gösterilecek bilgiler: son/sonraki planlanan tetikleme ve saat dilimi; kaynak businessDate/kesim; beklenen/kapsanan maçlar; waiting_source/blocked_quality; teknik run sonucu; son yayımlanan batch; hedef/başarılı/eksik oyuncu sayıları; manuel retry ve geçmiş yayınlar.

“Cron tamamlandı”, “kaynak tamam”, “yayın hazır” ayrı göstergelerdir. Oyuncu birkaç gündür oynamasa da batch güncel olabilir; hesap az önce bitmiş olsa da kaynak eksik olabilir. Kısmi staging güncel diye seçilmez. Önceki batch kullanılıyorsa istediğimiz kesime göre eskiliği açık gösterilir. Beklenen maç kümesi bilinmiyorsa “Kapsam bilinmiyor” denir.

Bu panel gelecekteki backend cron tasarımıdır. Bu belge güncellemesi zamanlanmış iş kurmaz. Manuel annual yeniden üretim/backfill ayrı açık istek; günlük üretim checklist'in 12. adımında etkinleştirilecek job ile yapılacaktır. Parametreler UI'da serbestçe değiştirilip aynı sürüm adı altında saklanmaz.

### 12.4 İstemci ve erişilebilirlik

- Seçim anahtarı player/target season/annual/daily batch/state/scope/grafik grubunu kapsar; AbortController ve yanıt-seçim doğrulaması korunur.
- Üretilmemiş daily, eksik annual, empty_current_season, no_history, az/kısmi veri, waiting_source ve teknik hata farklıdır. İstek iptali hata bildirimi üretmez.
- Kart → maç/review → kart dönüşü exact kimlikleri korur. ReviewPage/DataReviews ve güvenli returnTo allowlist'i gerekli şekilde genişletilir; dış dönüşler reddedilir.
- Mobilde tek sütun grafikler, yerel yatay kaydırmalı tablolar; başlık/açıklama/tablo alternatifi, klavyeli nokta bilgisi, renk dışı ayrım, label/odak/status/aria-busy gereklidir.
- Hash/build metadata'sı açılır yöntem/kapsam bölümünde kalır. Ana akış hedef sezon, sabit referans, günlük form ve veri hazırlığına odaklanır.

Önerilen parçalar: `PlayerSeasonCard`, `PlayerDailyState`, `PlayerReferenceComparison`, `PlayerTrendChart`, `PlayerRoleTimeline`, `PlayerShootingProfile`, `PlayerCardCoverage`, `PlayerCardRuns`. Mevcut PlayerDetail/Players/API/routes/PlayerName/ReviewPage/DataReviews/styles kontrollü genişletilir. `playerCards.js` seçim/yanıt doğrular; hesaplama algoritması tarayıcıya taşınmaz. İlk grafik tercihi erişilebilir küçük SVG; yeni paket ancak ihtiyaç kanıtıyla seçilir.

Model başarı raporu Model 1 geliştirildiğinde ayrı görünüm olacaktır. Bu kart aşamasında dataset kalite/kapsam raporu vardır; gerçek model skoru, tahmin veya sahte başarı rozeti yoktur.

## 13. Kaynak değişimi, günlük güncellik ve sürümleme

Annual kart, daily durum ve yayın manifest'i immutable'dır. Yeni hedef sezon maçı yalnız sonraki günlük duruma girer; annual değişmez. Önceki sezon kaynak düzeltmesi yeni annual revision ve buna bağlanan yeni daily manifest gerektirebilir; eski sürümler ve eski test girdileri değiştirilmez. Sezon boyunca test referans sürümleri deney başında pinlenir.

Günlük tazelik yalnız calculatedAt veya MAX(snapshot_id) ile ölçülmez. Beklenen kaynak maç kümesi, kapsanan cutoff, canonical/review/coverage bağımlılıkları ve manifest kanıtı kontrol edilir. Aynı gün için yeni kaynak revision'ı yeni snapshot/yayın üretir; önceki tarihli kayıtların üstüne yazılmaz.

Kaynak kesiminden sonraki maç eski güne etki etmez. Kesimden önceki düzeltme sonraki current-season eğri noktalarını etkileyebilir. Ortak lig fallback'i açıksa başka oyuncuların ilgili günlük profilini de etkileyebilir. Invalidation kullanılan gerçek dependency manifest'ine dayanır; yalnız hedef oyuncunun son maçını karşılaştırmak yeterli değildir.

Kapanmış annual sezona düzeltme, günlük cron'un her gün annual kart hesaplaması anlamına gelmez; açık revision/onarım işidir. Referans kartların değişmesi takip edilebilir olmalı, devam eden bir backtest'in ortasında sessizce yeni annual sürüm seçilmemelidir.

## 14. Geçmiş sezon replay'i ve başarı ölçümü

### 14.1 Amaç ve model aşaması sınırı

Geçmiş sezon, her kaynak gününün devrelerine sırayla geliyormuşuz gibi yürütülür. Bu bölüm uygulanacak test sözleşmesini tasarlar; bu dokümantasyonda backtest aracı, modeller, prediction tabloları veya başarı sonucu üretilmez. Kart/daily dataset kalitesi ile gelecekteki tahmin başarısı ayrı teslimdir.

Örnek: 2025–26 testinde annual referans 2024–25'tir. Günlük durum yalnız test gününden önceki 2025–26 maçlarını, devre örneği hedef maçın Q1+Q2'sini içerir. Gerçek Q3+Q4 ve final sonuçları ayrı etiket kanalındadır. Fiziksel DB'de bütün sezonun bulunması geleceğin feature'a girmesine izin vermez.

### 14.2 Gün gün replay

1. Deney başında hedef sezon/günler, annual referans yayın sürümü, günlük profil/hesaplayıcı, frozen kaynak revision'ı, model/feature sürümü ve değerlendirme kuralları sabitlenir.
2. Kaynak günleri sırayla işlenir. Gün D için D öncesi target-season daily durumları seçilir/oluşturulur; annual ID'leriyle birlikte bağımlılıklar pinlenir. Gün başında mevcut sezon örneği 0 olabilir.
3. O günün her maçında H1 snapshot'ı ve o anda bilinen oyuncu/bağlam birleştirilir. Tahmin frozen özelliklerden üretilir ve sonuçlar okunmadan immutable kaydedilir. Final played/DNP oyuncu listesinden aday havuzu seçilmez.
4. Gerçek H2/final etiketleri coverage/kalite kontrolüyle ayrı okunur; tahminler skorlanır. Aynı maçın bütün oyuncuları ve iki takımı aynı zaman bölmesindedir.
5. O günün tamamlanan maçları ertesi kaynak gününün current-season durumuna katılır. D günündeki erken maçın sonucu aynı günün geç maçına girmez. Günlük özellik güncellemesi model yeniden eğitimi sayılmaz.
6. Sezon sonunda maç/gün/oyuncu grupları ve tüm dönem için kapsamlı rapor üretilir; başarısız/eksik vakalar sessizce silinmez.

Geçmiş daily durumlar ilk seferde kronolojik toplu backfill ile hazırlanıp farklı deneylerde reuse edilebilir. Annual/daily ve varsa lig önbilgisi gibi **geçmiş bağımlılıklarının** `maxIncludedGameDate < case.asOfDateExclusive` koşulu ve yalnız tamamlanmış önceki sezon referansı doğrulanır. Hedef sezonun yıl sonu annual kartı veya bugünkü latest günlük durum geçmiş case'e bağlanamaz.

H1 ayrı maç içi bağımlılıktır ve hedef gününe ait olabilir: `targetGameId` eşleşmesi, yalnız Q1/Q2 kapsamı ve devre anına kadar gözlenen değerler doğrulanır. Q3/Q4, final istatistikleri ve maç sonu katılım sonucuyla H1 girdisi tamamlanamaz. H1 gözlemi annual/günlük geçmişe katılmaz; maç tamamlanınca ancak sonraki günün current-season geçmişine girer.

### 14.3 Gelecekteki test veri sözleşmeleri

| Kayıt | Birim / dondurulacak bilgi |
| --- | --- |
| `test_runs` | Amaç/sezon/tarih, train-validation-test sınırları, annual/daily kaynak ve tanım sürümleri, model artifact hash'i, baseline/metric/karar politikası |
| `test_cases` | Model 1 için oyuncu × maç; nihai model için maç; annualCardId, dailyBatch/state ID'leri, H1 snapshot, aday evreni ve frozen feature payload |
| `test_predictions` | Case/model/deneme kimliği, süre/atış/skor dağılımları ve tahmin anı; henüz model yoksa not_implemented, sahte prediction yok |
| `test_truth_versions` | Q3+Q4 süre, FTA/2PA/3PA ve isabetler, normal süre/final skorları; null/coverage/uzatma anlamıyla ayrı etiket sürümü |
| `test_metric_runs/results` | Exact prediction + truth + skor yöntemi sürümü; ölçülen/dışlanan/eksik vaka sayıları, sonuçlar ve gruplar |

Bunlar sonraki model aşamasında oluşturulacak mantıksal kayıtlardır, kart aşamasının migration kapsamına otomatik eklenmez. Model adapter'ı yalnız frozen feature payload alır; truth/canonical DB kanalı tahmin arabirimine verilmez. Truth yoksa `truth_pending`, güvenilir değilse açık exclusion olur. Truth düzeltmesi yeni etiket ve skor sürümü üretir; eski rapor değişmez.

### 14.4 Eğitim ile testin ayrılması

Mevcut kapsam için başlangıç örneği: 2022–23 referans/ısınma kartları; 2023–24 eğitim; 2024–25 yöntem doğrulama; 2025–26 kullanılmamış test. Bu bölme bir öneridir, geliştirme başlangıcında kesinleştirilir. İlk kaynak yılının öncesinde veri varmış gibi davranılmaz.

Test boyunca model ağırlıkları, pencereler, kappa, normalizasyon/önbilgi öğrenme kuralları, baseline ve tolerans/karar eşikleri sabit kalır. Günlük sayısal özellikler yeni gerçek geçmişle değişir. Günlük/haftalık yeniden eğitim istenirse bu önceden tanımlanmış ayrı protokol olur; her fit yalnız geçmişi görür. Test sonucuna göre yöntem değiştirilirse o dönem artık yöntem seçimi için kullanılmıştır; bağımsız değerlendirme için yeni test dönemi gerekir.

Model 2/3 geliştirilirken alt modellerin tarih sırasına uygun örnek dışı tahminleri kullanılır; gerçek H2 süre/deneme/isabet üst modele feature yapılmaz. Koşullu üretici yaklaşım ayrıca seçilirse bilinmeyen geleceğin dağılım üzerinden bütünleştirilmesi ayrı sözleşmedir.

### 14.5 Metrikler ve “başarı yüzdesi”

| Aşama | Ana ölçüm | Tamamlayıcı ölçüm |
| --- | --- | --- |
| Kart/daily hazırlığı | Beklenen/kapsanan kaynak ve oyuncu ID'leri; alan coverage; null/zero/doğru tarih ve determinizm | Kaynak eskiliği, failed item ve üretim/yayın tamamlanma oranı; tahmin başarısı değildir |
| Model 1: H2 süre | Saniye/dakika MAE; geçmişten hesaplanan basit rotasyon/önceki sezon H2 referansına göre iyileşme | Önceden tanımlı tolerans içi oran, sıfır/katılım olasılığı, aralık kapsaması, 120 takım dakika bütçesi |
| Model 2: deneme/isabet | FTA/2PA/3PA adet hatası; deneme sayısını dikkate alan FT/2P/3P isabet olasılığı skorları | Kalibrasyon, hacim/isabet ortak belirsizliği, sıfır deneme ve az veri grupları |
| Model 3: fark/toplam | Uygun dağılım skoru (ör. CRPS/log score) ve fark/toplam nokta hataları | Kalibrasyon eğrileri, aralık kapsaması; kaydedilmiş çizgi ve önceden sabit karar kuralında handikap/alt-üst isabeti |

```text
MAE_minutes = Σ abs(predicted_minutes - actual_minutes) / N_scorable
Tolerance_hit_rate = count(abs(predicted_minutes - actual_minutes) <= tolerance) / N_scorable
```

Tolerans için ±2 dakika yalnız örnektir; test başlamadan kararlaştırılır. Nokta tahmininin mean/median seçimi de sabitlenir. Kayıtlı sıfır süre ile oynamama katılımı ayrı anlam taşır. Çok bench sıfırı genel yüzdesini şişirebileceği için ilk beş/yedek, H1'de oynamayanlar, gerçekten H2'de süre alanlar, yeni takım/az geçmiş ve skor farkı grupları ayrı raporlanır. Tahmin/etiket dağılımı için bağımsız oyuncu satırları varsayımıyla sahte hassasiyet üretilmez; belirsizlik hesabında maç/gün kümeleri dikkate alınır.

%70 olasılık verilen olayların benzer örneklerde yaklaşık %70 gerçekleşmesi kalibrasyon sorusudur. Brier/log skorları yararlıdır fakat tek başına kalibrasyonu ayırt etmez; güvenilirlik eğrileri de incelenir. Handikap/toplam çizgisi, seçilen maç sayısı, seçim/kapsama oranı ve eşitlik/iade paydası önceden tanımlanır. Oran geçmişi yoksa gerçek parasal/piyasa performansı iddia edilmez.

Rapor paydaları açıkça içerir: toplam planlanan sezon maçı/case, üretilen tahmin, skora uygun truth, kaynağı/aday kadrosu eksik örnek, teknik failure ve dışlama nedenleri. H2'de oynayan ama devre aday havuzuna alınmamış oyuncu sessizce kaybolmaz; aday kapsamı hatası raporlanır. Bilinmeyen hedef 0 sayılmaz. Sadece temiz/kolay maçları seçerek genel başarı oranı ilan edilmez.

## 15. Doğrulama ve kabul senaryoları

Aşağıdakiler oyuncu kartları aşamasının tamamına ait kabul kapsamıdır. Saf hesaplama, saklama/yayın, kontrollü annual batch/CLI, kaynak manifest hazırlığı ve dört gerçek sezonun tam yayın doğrulamaları 28 Ekim 2026’da tamamlandı. Günlük worker ve API/UI senaryoları ilgili sonraki adımlarda doğrulanacaktır. Model backtest’i bu aşamada çalıştırılmaz.

| Grup | Gerekli doğrulama |
| --- | --- |
| Annual sabitlik | Yeni target-season maçları eski annual kartı değiştirmez; aynı sezon yıl sonu kartı geçmiş günün referansı olamaz |
| Daily prefix | Current toplam yalnız hedef sezondur; ilk gün 0, 40→41 yeni geçerli gözlemle; son 5 eski sezonla tamamlanmaz |
| Tarih | Bütün aynı gün maçları aynı gün-başı geçmişini kullanır; H1 ayrı; sonraki gün sonuçları eski case'i değiştirmez |
| Soğuk başlangıç | Eksik annual, empty_current_season, no_history, not_built ayrılır; gelecek referans veya uydurma sıfır yetenek yok |
| Scope/alan | Kart scope'u yalnız H1/H2; çeyrekler türetme/kanıt kaynağıdır, OT H2'ye girmez; Q4 FGA eksiği bütün süreleri silmez |
| Gösterim/pencere | Toplam ve maç başı; per-36 hesabı yok. Pencere ve yarı ömürler 5/10/20; rol/form aynı pencerelere bağlanır, bazlar karışmaz |
| Katılım/rol | DNP, unknown, açık nonappearance, played 0:00 ayrı; final roster ile halftime aday listesi oluşturulmaz |
| Oran/prior | Pay/payda maskeleri eşleşir; 2P/3P atış payları ortak maskelidir; oyuncu sayımı takım toplamını aşarsa yalnız ilgili pay maskelenir; 0 deneme raw null, kappa=20 ve eksik prior/eksik güncel veri ayrı davranır |
| Rol/form desteği | Sayısal pencere farklarında yetersiz değer, kısa pencere ve eksik alan desteği ayrı durumdur; otomatik rol değişimi etiketi üretilmez |
| Takım/sezon | Aynı franchise sezon değişimi takas değil; A→B→A ayrı dönem; eski annual rol güncel rol diye gösterilmez |
| Kaynak hazırlığı | Scrape succeeded yeterli değil; expected maç ID kümesi/kalite doğrulanır; unknown/partial kaynak otomatik yayımlanmaz |
| Günlük yayın | Tek item hatasında head korunur; exact evren eşitliği aranır; off-day doğrulanmış boş gün; yayın atomic ve listeler sabit |
| Worker/cron | Aynı gün duplicate tetik, proses liderliği, iptal/restart, ready snapshot retry ve yeni revision farkı |
| Determinizm | Aynı kaynak/ref/profile/calculator/kesim aynı sonuç; annual veya truth düzeltmesi eski raporu değiştirmez |
| API/UI | Uyumlu annual/daily ID'leri, resolver not_built ayrımı, geciken yanıt, URL/returnTo, eski gün fallback etiketi |
| Grafik/a11y | Annual ve günlük seriler ayrı, ham/dengeli açık; keyboard/tooltip/tablo, 550/800 px, renk dışı ayrım |
| Gelecek replay | Frozen özellik/etiket ayrımı, same-day block, baseline/tolerans sabitliği ve bütün coverage paydaları |
| Kapsam | Yaş yok; bu aşamada model, gerçek tahmin veya başarı yüzdesi üretilmiş sayılmaz |

Mevcut konsol doğrulama projesindeki `PlayerCardsVerification`: 85 saf hesaplama kontrolü geçti. 4. adımda `PlayerCardPersistenceVerification` içindeki 83 izole PostgreSQL kontrolü, migration kurulum/geri alma/yeniden uygulama, EF snapshot kontrolü ve mevcut backend doğrulama paketi de geçti; çözüm derlemesi 0 uyarı/0 hata ile tamamlandı. Yerel migration öncesi/sonrası 32 canonical NBA tablosunun satır hash'leri ve 14 view tanımı değişmedi; on bir `ml` tablosu boş kuruldu. Ayrıntılar [saf hesaplama](../architecture/oyuncu-kartlari-saf-hesaplama.md) ve [veritabanı](../architecture/oyuncu-kartlari-veritabani.md) teknik belgelerindedir. Cron kaynak hazırlığı/worker ve UI testleri sonraki adımlardadır. Gerçek veri pilotu hesap/mantık/performance kontrolüdür; Model 1 başarısı değildir.

## 16. Geliştirme adımları ve bağımlılıklar

5. adımın son doğrulaması: 97 saf hesaplama, 76 üretim akışı, 136 izole PostgreSQL kontrolü ve mevcut backend paketi geçti; CLI dahil derleme 0 uyarı/0 hata. Gerçek prepare/capture/generate/publish ve tam replay tamamlandı. Dört tam manifestte 2.340 kart; 9.360 bağımsız SQL yarı/metrik toplam-payda kontrolünde 0 uyuşmazlık. Dışlanan maçlardan frozen input satırı 0; 32 NBA tablosunun tam satır fingerprint’leri ve 14 view korundu. [Üretim belgesi](../architecture/oyuncu-kartlari-sezon-uretimi.md) sezon sayıları ve snapshot/run/publication kimliklerini içerir.

Bu checklist geliştirme ilerlemesinin takip kaydıdır. Her adım, çıktısı ve ilgili kabul koşulları doğrulandıktan sonra tamamlanmış işaretlenir. 0–7. adımların altyapısı ve 8. adımın güvenli manuel günlük/tarihsel üretim kapsamı tamamlandı; 9–10. adımların teslim edilmiş yönetim parçaları aşağıda ayrı belirtilir. 5. adımın gerçek annual yayını tamamlandı. Günlük gerçek üretim kullanıcıya bırakıldı; inceleme kayıtları onaylanmadı/değiştirilmedi, cron etkinleştirilmedi.

- [x] **0. Plan onayı:** Oyuncu kartları aşamasının kapsamı ve geliştirmeye başlanması kullanıcı tarafından onaylandı.
- [x] **1. Veri kapsamını doğrulama:** Sezonların tamamlığı, beklenen/alınan maçlar, oyuncu evreni, oyuncu/periyot verileri, eksik alanlar ve kalite sorunlarını raporlama. **Doğrulama sonucu:** Kullanıcı veri kapsamını doğruladığını ve sorun bulunmadığını bildirdi; bu doğrulamaya dayanarak tamamlandı işaretlendi.
- [x] **2. Hesaplama kurallarını kesinleştirme:** Metrikler, sezon/gün sınırları, oyuncu evreni, eksik veri ve geçmişi bulunmayan oyuncuların davranışını tanımlama; pencere, ağırlık, prior ve hesaplayıcı sözleşmelerini sürümleme. **Doğrulama sonucu:** Temel istatistikler, toplam/maç başı gösterim, yalnız H1/H2, sabit/günlük katmanlar, 5/10/20 pencereler ve yarı ömürler, takım değişimi, eksik/az veri ve yayın/sürüm kararlarına ek olarak kullanıcı `kappa=20` denemelik günlük isabet dengelemesini ve rol/formun aynı 5/10/20 pencerelerine entegrasyonunu onayladı. Hesaplama sözleşmesi bölüm 6 ve 17'de kesinleştirildi; tasarım/onay adımı tamamlandı, uygulama ve hesap doğrulama testleri 3. adımdadır.
- [x] **3. Saf hesaplama altyapısı:** Süre, atış, isabet, form, rol ve gelişim hesaplarını hazırlama. Null/sıfır, DNP, uzatma ve takım değişimi senaryolarını fixture'larla doğrulama. **Doğrulama sonucu (28 Ekim 2026):** Application katmanında `ScopeProjector`, `SeasonCardCalculator`, `DailyStateCalculator`, `PlayerCardEvolution` ve sürümlü girdi/sonuç sözleşmeleri eklendi. `PlayerCardsVerification` içindeki 85 çevrimdışı kontrol ve mevcut çevrimdışı paket geçti; çözüm derlemesi 0 uyarı/0 hata. Girdi, formül, payda, veri kalitesi ve test mantığı [teknik dokümanda](../architecture/oyuncu-kartlari-saf-hesaplama.md) açıklandı. Veritabanı, gerçek veri üretimi, API/UI ve cron bu teslimin dışında kaldı.
- [x] **4. Veritabanı altyapısı:** Canonical kaynakları değiştirmeden `ml` şeması, dondurulmuş girdiler, sezon kartları, günlük durumlar, üretim işleri ve yayın kayıtları için migration hazırlama ve doğrulama. **Doğrulama sonucu (28 Ekim 2026):** 11 tablo, EF eşlemeleri, review-aware tutarlı kaynak okuyucu, frozen snapshot/hesap sonucu saklama, run/retry ve atomik manifest/head sözleşmeleri uygulandı. 83 izole PostgreSQL kontrolü, 85 saf hesaplama kontrolü ve mevcut backend paketi geçti; migration kurulum/geri alma/yeniden uygulama ve model uyumu doğrulandı. Migration yerel geliştirme DB'sine uygulandı; 32 NBA tablosunun satır hash'leri ve 14 view tanımı korundu, `ml` tabloları boş kaldı. Tam yayın, sürümlü oyuncu evreni ve kaynak/kalite/kapanış kanıtı ister; bu beyanların otomatik hazırlanması 8. adımdadır. Mantık ve sınırlar [veritabanı teknik belgesindedir](../architecture/oyuncu-kartlari-veritabani.md). Toplu gerçek üretim/API/UI/cron eklenmedi.
- [x] **5. Sabit sezon kartları:** Kapanışı doğrulanmış sezonların kartlarını frozen girdilerden üretme; yeni sezonun/eski canonical düzeltmelerin frozen kartı değiştirmediğini ve aynı girdinin aynı sonucu verdiğini doğrulama. **Tamamlandı (28 Ekim 2026):** Annual servis, prepare/inspect/capture/generate CLI, session kilidi, hata/retry/replay, atomik/CAS yayın ve kullanıcı onaylı `exclude_pending_reviews_v1` uygulandı. Tam katalog/oyuncu evreni korunarak 2022–23: 554 kart/1 dışlanan maç; 2023–24: 595/6; 2024–25: 589/3; 2025–26: 602/7 üretildi. Toplam **2.340 season-card-v3 kartı, 17 dışlanan maç, 4 tam yayın**. Her run başarılı, failed item 0; exact replay aynı kart/yayın kimliklerini kullandı. 97 saf hesaplama, 76 üretim, 136 PostgreSQL kontrolü ve mevcut paket geçti; 9.360 SQL toplam/payda kontrolünde 0 uyuşmazlık, derleme 0 uyarı/0 hata. 32 NBA tablosu ve 14 view korundu. İlk v2 partial denemesi/552 taslak sürüm audit için saklandı; yayına karışmadı. Mantık, kalite sınırları ve kimlikler [üretim belgesindedir](../architecture/oyuncu-kartlari-sezon-uretimi.md).
- [x] **6. Günlük sezon içi veriler:** Sezon toplamları, yakın maç pencereleri ve ağırlıklı performansı hesaplayan frozen günlük generation hizmeti, coverage/dışlama desteği ve saklama/yayın bağlantısı tamamlandı. Önceki sezon manifest'i ayrı ve exact tutulur; daily-state-v2 mevcut sayısal kurallara kapsam metadata'sı ekler. **Gerçek günlük veri üretilmedi; kullanıcı UI'dan başlatacak.**
- [x] **7. Geçmiş günleri kronolojik üretme altyapısı:** Kullanıcının seçtiği aynı sezona ait tarih aralığını gün gün, yalnız o kesimden önceki maçlar ve işte sabitlenen annual bağımlılığıyla üretebilme tamamlandı. Cutoff, oyuncu evreni, boş gün, future leakage, retry/recovery ve tam yayın davranışları izole testlerle doğrulandı. **Gerçek geçmiş sezon backfill'i çalıştırılmadı.** Günlük same-date belirsiz roster hatası açık raporlanır; sessizce oyuncu dışlanmaz. Ayrıntılar [günlük yönetim belgesinde](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md).
- [x] **8. Güvenli manuel üretim ve yayın akışı:** Kullanıcının UI'dan başlattığı günlük/tarihsel işlerde kaynak hazırlığı, toplu işlem, worker liderliği, duplicate tetik, tekrar deneme, iptal/yeniden başlatma ve atomik yayını doğrulama. Eksik/başarısız üretimde önceki yayını koruma; altküme işinin ve eski backfill'in güncel tam yayını bozmamasını doğrulama.
  **Tamamlandı (29 Ekim 2026), manuel günlük/tarihsel kapsam:** Ayrı kalıcı iş/gün tabloları, tek worker/advisory kilidi, atomik admission, frozen retry, CAS ve monoton current head korundu. Gün/snapshot/run değişikliklerinde sahip iş kilidi ve terminal durum koruması; exact owning-run doğrulaması; manifest/head ile job-day başarısının aynı transaction'da kaydı uygulandı. Eşzamanlı aynı istek tek job/run/yayın kullandı; iki gerçek API host'unda tek lider/yedek 503, lease bağlantısı kaybı/devralma, frozen retry ve geç callback koruması doğrulandı. Yayın sonrası exception/iptal/recovery tamamlanmış günleri geriye almadı; bütün günler başarılıysa iş başarılı kaldı. 64 yönetim ve 22 worker kontrolüyle birlikte 97 saf hesaplama, 76 annual, 103 daily, 153 PostgreSQL kontrolü ve mevcut backend/API paketi geçti; build 0 uyarı/0 hata. Yeni migration/profil/UI değişikliği yok; gerçek günlük üretim yapılmadı. **Cron zamanlaması bu adımın dışında, 12. adımdadır.** Ayrıntılı kanıt [günlük yönetim belgesindedir](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md).
- [ ] **9. Backend API'leri:** Sezon kartı, günlük durum, geçmiş eğrileri, kaynak kanıtları ve üretim durumlarını sunma; uyumlu kart/yayın sürümlerini birlikte seçme ve liste/ayrıntı geçişlerinde sabitleme.
  **Günlük ve sabit sezon yönetim/okuma bölümleri teslim edildi:** iki akışta options, preview, job start/list/detail/cancel/retry; tam yayın listeleri, oyuncu sayfaları ve exact kart ayrıntıları. Annual ilk üretim önceki kart istemez. Birleşik resolver, ayrıntılı kaynak kanıtları ve geçmiş eğrileri uçları sonraki kapsamdır.
- [ ] **10. Oyuncu kartı UI'ı:** Players içinde sabit sezon referansı ile sezon içi durumu ayrı gösterme; tarih seçimi, form/rol/gelişim grafikleri, kaynak kanıtları, veri kalitesi ve üretim panelini ekleme. URL/geri dönüş, erişilebilirlik ve mobil görünümü doğrulama.
  **İki üretim paneli ve tablo ayrıntıları teslim edildi:** Oyuncu kartları menüsünde varsayılan Sabit sezon kartları ve Günlük sezon içi veriler sekmeleri; kullanıcı kontrollü üretim, durum/hata/retry, yayın/kayıt seçimi ve H1/H2 sonuç tabloları. Günlük referans eksikliğinden gerekli sabit sezon ekranına geçiş vardır; GET/sekme açılışı üretim başlatmaz. Players entegrasyonu ve çok sezonlu grafikler sonraki kapsamdır.
- [ ] **11. Gerçek veri pilotu:** Sezon başlangıcı, sezon ortası, yeni oyuncu, takım değişimi, az/eksik veri ve kaynak düzeltmesi örneklerinde doğruluk, tekrar üretilebilirlik, kapsam ve performansı kontrol etme.
- [ ] **12. Günlük cron'u etkinleştirme:** Pilot sonrasında sunucu, saat dilimi ve veri hazırlığı akışına uygun zamanlamayı yapılandırma; kaynak bekleme, maç olmayan gün ve hata/yeniden deneme davranışlarını doğrulama.
- [ ] **13. Aşama kabulü:** UI üzerinden kullanıcıyla inceleme; tekrar üretilebilirlik, güncelleme güvenliği ve veri kapsamı sonuçlarıyla oyuncu kartları v1'i tamamlama.

Hesaplama sözleşmeleri saf hesapların; doğrulanmış hesaplar kalıcılık ve üretimin; sabit annual kartlar günlük durum/backfill'in önkoşuludur. Worker ve API aynı yayın sözleşmesini kullanır; UI bu API'lere dayanır. Gerçek cron zamanlaması, pilot doğrulaması ile deployment host'u ve veri hazır olma akışı netleştikten sonra etkinleştirilir.

Bu aşamanın teslimi oyuncu kartları ve tarihsel günlük veri altyapısıdır. Model 1'in eğitimi, kronolojik tahmin/gerçek/metrik akışı ve tahmin başarısının ölçülmesi sonraki model aşamasında, bölüm 14 sözleşmesiyle ele alınacaktır. Model 1/2/3 geliştirmesi bu checklist kapsamında değildir.

## 17. Onaylanan tercihler ve uygulama sınırları

Kesinleşen yapı: tamamlanmış tek sezon kartı sabit referans; hedef sezonda günlük cron ile hazırlanacak ayrı durum; devrede ayrı H1 gözlemi; tarihsel testte exact annual + doğru günlük prefix. Günlük cron model yeniden eğitmez. Yıl sonunda o sezonun yeni sabit kartı üretilir ve sonraki hedef sezon için referans olur.

Hesaplama kararlarının güncel durumu:

| Konu | Karar / durum |
| --- | --- |
| Temel istatistikler | Onaylandı: süre, ilk beş/katılım, 2P/3P/FT deneme ve isabetleri, ribaund, asist, top kaybı, top çalma, blok, faul ve mevcut sayı özeti |
| Gösterim | Onaylandı: toplam ve maç başı; 36 dakika başına hesap/gösterim yok |
| Kart dönemleri | Onaylandı: yalnız H1/H2; Q1–Q4 bunların kaynağı olarak kalır |
| Sabit sezon kartı ve günlük sezon içi durum | Onaylandı: sezonlar ayrı, eski sayımlar günlük gerçek toplama eklenmez |
| Form pencereleri | Onaylandı: 5/10/20 maç |
| Yakın maç ağırlığı | Onaylandı: 5/10/20 maç yarı ömürleri; her N pencere aynı N yarı ömürle eşlenir |
| İsabet dengelemesi | Onaylandı: önceki sezonun aynı H1/H2 ve FT/2P/3P oranıyla günlük dengeleme; başlangıç kappa=20 deneme, ham sayımlar/yüzdeler ayrı korunur |
| Rol/form | Onaylandı: aynı 5/10/20 pencerelerinde H1/H2 süre, katılım, ilk beş, atış/katkı ve isabet özetleri ile sayısal pencere farkları; otomatik rol değişimi rozetleri v1 dışında |
| Takım değişimi | Onaylandı: geçmiş korunur, gözlenen takım dönemleri ayrılır |
| Eksik/az veri | Onaylandı: bilinmeyen sıfırlanmaz; az veri ve referans yokluğu açık gösterilir |
| Yayın/sürüm | Onaylandı: kaynak readiness, immutable sonuç ve atomik yayın kuralları |

Hesaplama kuralları kullanıcı tarafından onaylandı: günlük isabet dengelemesinde başlangıç kappa=20, form ve rol için 5/10/20 pencereleri ve aynı yarı ömürler kullanılır. Otomatik rol değişimi rozetleri ile lig/diğer oyuncu önbilgisi v1'in dışında kalır ve tamamlanan hesaplama adımını yeniden açmaz. Yöntem/parametre değişirse yeni sürüm gerekir. Parametreler test başlamadan tanım sürümünde sabitlenir; sonraki yöntem karşılaştırmaları yalnız geçmiş geliştirme döneminde yapılabilir. Tek bir evrensel eski/yeni sezon yüzdesi zorunlu değildir.

Annual kaynak/kapanış kanıtı, nullable kalite ve soğuk başlangıç davranışları 5. adımda kod/test/gerçek üretimle somutlaştırıldı. Günlük kaynak readiness'i ve kullanıcı kontrollü worker/yayın güvenliği 6–8. adımlarda tamamlandı. Otomatik cron host/saat dilimi/tekrar ayarları, UI indeks/erişim performansı, birleşik resolver ve grafik aracı sonraki adımlardadır. Güncel/tarihsel kadro sınırları, alan bazlı eksikler, açıklamalı review dışlaması ve kaynak düzeltmesiyle yeni sürüm üretme davranışı UI/raporda görünür kalır.

Yaş veya gizli güç puanı eklenmez. Sabit annual rol, bugünkü rol diye miras bırakılmaz. Model uygulaması ve gerçek başarı raporu kart aşamasının teslimi olarak gösterilmez.

## 18. Kaynaklar ve mevcut dosyalar

### Proje dayanakları

- [Üst modelleme planı](oyuncu-kartlari-ve-devre-arasi-modelleme-plani.md)
- [Backend genel davranışı](../../README.md)
- [Oyuncu entity ve temel sayımlar](../../src/NbaBetMotor.Domain/Entities/PlayerBoxScore.cs)
- [Maçtaki oyuncu kaydı](../../src/NbaBetMotor.Domain/Entities/GamePlayer.cs)
- [Maç tarihi ve zaman alanları](../../src/NbaBetMotor.Domain/Entities/Game.cs)
- [Franchise/takım-sezon ayrımı](../../src/NbaBetMotor.Domain/Entities/TeamSeason.cs)
- [Review kurallı oyuncu/periyot SQL görünümleri](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/ResetAwareReviewViews.sql)
- [Periyot nonappearance kaynak işleme](../../src/NbaBetMotor.Infrastructure/Scraping/Parsing/BoxScoreHtmlParser.cs)
- [Mevcut oyuncu API sözleşmeleri](../../src/NbaBetMotor.Application/Players/PlayerContracts.cs)
- [Mevcut oyuncu sorgusu](../../src/NbaBetMotor.Infrastructure/Players/PlayerQueryService.cs)
- [Mevcut özet ve null/payda kuralları](../../src/NbaBetMotor.Infrastructure/Players/PlayerQueryService.Summaries.cs)
- [DbContext ve EF eşlemeleri](../../src/NbaBetMotor.Infrastructure/DataAccess/NbaDbContext.cs)
- [Mevcut arka plan işi örneği](../../src/NbaBetMotor.Api/Services/ScrapeJobCoordinator.cs)
- [Mevcut Players doğrulamaları](../../tests/NbaBetMotor.Scraping.Verification/PlayersVerification.cs)
- [Mevcut oyuncu ayrıntı UI'ı](../../../ui/src/pages/PlayerDetailPage.jsx)
- [Oyuncu URL/yanıt davranışı](../../../ui/src/players.js)
- [Rota normalizasyonu ve güvenli dönüşler](../../../ui/src/routes.js)
- [Mevcut oyuncu UI testleri](../../../ui/tests/players.test.js)

### Yöntem dayanakları

- Üstel yumuşatma, eski gözlemlerin etkisini giderek azaltan bir yöntemdir. Buradaki yarı ömürler ve basketbol pencere seçimleri projeye ait tasarım önerileridir; NIST'in proses kontrol eşikleri doğrudan oyuncu değişim eşiği olarak alınmaz. [NIST: Single Exponential Smoothing](https://itl.nist.gov/div898/handbook/pmc/section4/pmc431.htm)
- Küçük örneklemli başarı oranlarında gözlenen yüzde ile oyuncuya ait olasılık tahmini farklıdır; gruplar arası bilgi paylaşımı az verili tahminleri dengelemek için bir yaklaşımdır. Bu belge basit bir referans dengelemesi önerir; Stan veya MCMC bağımlılığı önermez ve kaynakta kullanılan rastgele çapraz doğrulamayı zamansal oyuncu verisine taşımaz. [Stan: Hierarchical Partial Pooling for Repeated Binary Trials](https://mc-stan.org/learn-stan/case-studies/pool-binary-trials.html)
- Wilson aralığı ham başarı/deneme oranının örneklem belirsizliğini göstermek için bir seçenektir. Ağırlıklı profile veya gelecekteki maç sonucuna ait kalibrasyon iddiası değildir. [NIST: Confidence intervals for a proportion](https://www.itl.nist.gov/div898/handbook/prc/section2/prc241.htm)

- Gelecekteki replay'de eğitim yalnız geçmişe, değerlendirme sonraki zaman dilimine dayanır; oyuncu satırları rastgele bölünmez. [scikit-learn: Time-series cross-validation](https://scikit-learn.org/stable/modules/cross_validation.html#time-series-split)
- Olasılık skorları ve kalibrasyon aynı şey değildir; dağılım/event skorlarına ek güvenilirlik eğrileri incelenir. [scikit-learn: Probability calibration](https://scikit-learn.org/stable/modules/calibration.html)


## 19. Günlük işlemlerin kullanıcı tarafından yönetilmesi — 28 Ekim 2026

Kullanıcı günlük kayıtların doğrudan ajan tarafından oluşturulmasını istemedi; DB/backend/UI üzerinden bütün üretim işlemlerini kendisi yönetecek. Bu nedenle 6–7. adımların altyapısıyla birlikte 8–10. adımların gerekli manuel yönetim parçaları öne alındı. Ayrı Oyuncu kartları ekranında tek gün veya tarih aralığı, exact önceki sezon yayını, salt okunur kapsam kontrolü, açık başlatma, gün/oyuncu ilerlemesi, iptal/retry ve günlük sonuç tabloları vardır.

Doğrulama: 97 saf hesaplama, 76 annual üretim, 103 daily generation, 153 izole PostgreSQL saklama ve 56 izole günlük yönetim kontrolü ile mevcut backend paketi geçti. UI’da 109 test, production build, sentetik masaüstü/mobil akış kontrolleri geçti. Solution build 0 uyarı/0 hata. Yeni migration yerel DB’ye uygulandı; mevcut 32 NBA + 11 ML tablosunun tüm satır fingerprint’leri ve 14 view aynı kaldı. Gerçek günlük durum/iş/gün kayıtları **0/0/0**.

Gerçek güncel sezon pilotu veya geçmiş sezon backfill’i kullanıcı UI’dan başlatacak. Otomatik cron etkinleştirilmedi. Aynı tarihli belirsiz çoklu roster günlük hesapta açık hata olarak kalır; ilk arşiv sezonunun önceki annual yayını yoksa ilgili hedef sezon için üretim kapalıdır. Bu koşullar ve sonraki UI/API kapsamı [günlük üretim yönetimi belgesinde](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md) açıklanır.


## 20. Güvenli manuel üretim ve kurtarma — 29 Ekim 2026

8. adımın kalan kapsamı, açık UI isteklerinin birden fazla API host'u, bağlantı kaybı, iptal ve recovery sırasında tutarlı kalmasıdır. Yeni üretim veya cron başlatılmaz. İşin hâlâ `running` olduğu sahip satır kilidiyle doğrulanır; günün durum/snapshot/run/yayın bağları gecikmiş eski worker tarafından terminal durumdan geri çevrilemez. Tam manifest/head ile job-day başarısı aynı transaction'da kaydedilir; yayın yalnız doğru owning run, frozen snapshot, kesim ve annual referansıyla yapılabilir.

Doğrulama tamamlandı: aynı anahtarla paralel iki HTTP POST aynı tek job/run/yayına bağlandı. İki gerçek HTTP host'unda tek lider ve yedek üretim/retry için 503; izole lease bağlantısı kesilince lider devri/frozen retry ve geç eski callback'in durumu geriye alamaması doğrulandı. Yayın commit'inden sonraki exception, iptal ve recovery başarılı günün bağlantılarını korudu; bütün günler tamamlandıysa iş `succeeded` kaldı. 97 saf hesaplama, 76 annual, 103 daily, 153 PostgreSQL saklama, **64 günlük yönetim ve 22 worker** kontrolü ile mevcut backend/gerçek API paketi geçti. Build 0 uyarı/0 hata; 32 NBA tablosunun tam satır karşılaştırması ve EF migration geçmişi değişmedi, gerçek günlük durum sayısı 0 kaldı ve geçici test DB'leri temizlendi.

**8. adım yalnız manuel günlük/tarihsel güvenlik kapsamında tamamlandı.** Yeni migration, sayısal profil veya UI akışı değişikliği yoktur. Gerçek veri pilotu/backfill'i ve cron etkinleştirmesi sırasıyla 11. ve 12. adımlarda kalır. Sahip run eşleşmesi kodda doğrulanır; her farklı eşleşme hatası için ayrıca yeni negatif test çalıştırıldığı ileri sürülmez.

## 21. İlk kurulum ve sabit sezon kartlarının UI yönetimi — 29 Ekim 2026

Kullanıcı, önceki sezon kartı isteyen günlük ekrandan boş sistemde ilk üretimi başlatamıyordu. Sabit annual hesaplayıcı yalnız kendi sezonunun ham verilerine dayanır; önceki annual kartı gerekmez. Bu bağımsız akış UI/API'ye taşındı. Sol menü artık **Sabit sezon kartları** sekmesini açar; **Günlük sezon içi veriler** ayrı sekmede kalır. Referans eksikliği gerekli önceki sezonun sabit üretim ekranına bağlanır. İlk sabit yayın hazır olduğunda sonraki sezonun daily seçeneklerine kendiliğinden okunur; günlük üretimi ayrıca kullanıcı başlatır.

- [x] Canonical sezonlardan seçenek üretme; geçmiş sezonu seçme, mevcut yayınları inceleme ve salt okunur kapsam/kalite/kapanış önizlemesi.
- [x] Önceki referans istemeyen açık annual başlatma; kalıcı iş geçmişi, oyuncu ilerlemesi, iptal, frozen retry ve kaynak hatalarını açıklama.
- [x] Daily ile ortak worker/admission; owner job/run/snapshot/istek anahtarı doğrulaması; manifest/head ile iş başarısını atomik kaydetme.
- [x] Yeni `annual_card_jobs` migration'ı ve tam yayın/oyuncu/kart okuma API'leri; H1/H2 toplam, maç başı, ham isabet ve kalite görünümü.
- [x] Boş ML başlangıcı ve mevcut yayınların korunmasını izole testlerle doğrulama; yerel migration sırasında önceki 45 tablonun ve 14 view'ın korunması. Gerçek kart/iş üretilmedi.
- [ ] Görsel tarayıcı incelemesi: kullanılabilir tarayıcı/Computer Use izni bulunmadığından bu teslimde tamamlanamadı. UI otomatik testleri ve üretim derlemesi ayrı doğrulanır.

Bu ek teslim 9–10. adımların annual yönetim/okuma parçalarını tamamlar; birleşik resolver, ayrıntılı kaynak kanıtları, Players entegrasyonu ve gelişim grafikleri hâlâ açık kalır. Cron ve gerçek veri pilotu başlatılmaz. Mimari, API, sürüm/kurulum koruması ve doğrulama sonuçları [ilk kurulum ve sezon yönetimi belgesindedir](../architecture/oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md).

Ayrıntılı kurallar ve doğrulama kaydı [günlük üretim yönetimi belgesindedir](../architecture/oyuncu-kartlari-gunluk-uretim-yonetimi.md).
