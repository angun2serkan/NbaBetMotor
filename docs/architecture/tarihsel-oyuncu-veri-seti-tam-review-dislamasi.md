# Tarihsel veride inceleme maçlarının tamamen dışlanması

Tarih: 1 Kasım 2026

Kullanıcı kararı: İnceleme bekleyen maçlar, oyuncu kartlarının tarihsel sezon içi hesabından hem istatistik hem kadro kimliği olarak çıkarılır. Kadro eksikliği nedeniyle bu maçların onaylanması veya yapay oyuncu listeleriyle doldurulması gerekmez. [Tam sezon pilotu](tarihsel-oyuncu-veri-seti-tam-sezon-pilot.md) ve [checklist](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) bu karara göre izlenir.

## Politikanın anlamı

`IsCurrent=true` ve `Status != approved` olan review'un maçı tamamen dışlanır; bu koşul `pending` ve `draft` durumlarını kapsar. `KeepsApprovedData=true` olsa da seçilen dışlama politikası uygulanır. Dışlanan maçın:

- Oyuncu/çeyrek sayımları, katılımı, süreleri, ilk beş bilgisi ve takım dönemleri geçmişe girmez.
- Kadrosu bilinse bile oyuncu kimlikleri tarihsel oyuncu evrenini genişletmez. Kadro bilinmiyorsa doldurulmaz.
- Maç kimliği, kaynak tarihi ve review dışlama kanıtı denetim kataloğunda kalır.
- Hedef maç olarak model eğitimine/backtest'e alınmaması gerekir. Henüz bir model örneği/etiket üretim hattı geliştirilmedi; sonraki hat aynı frozen dışlama seçimini kullanmalıdır.

Oyuncu evreni seçilen önceki sabit yayının oyuncuları ile **yalnız dahil edilmiş hedef sezon maçlarında `<D` tarihinde görülen oyuncuların** birleşimidir. Sadece dışlanan maçta görülen bir oyuncu, sabit referansta da yoksa evrene eklenmez; ilk dahil maçından sonraki kesimde görünür. Sabit yayında varsa ilk günden bulunabilir, ancak dışlanan maç onun oynadığı veya oynamadığı bilgisi olarak kullanılmaz.

5/10/20 roster ve oynanan maç pencereleri yalnız kullanılabilir maçları kullanır; eksik maç sıfır/DNP değildir. Metrik eksikliği bulunan dahil maçın yerine pencere dışından başka maç eklenmesi gibi yeni bir istatistik kuralı getirilmez. H1/H2, toplam/maç başı, aynı yarı ömürler ve 20 denemelik isabet dengelemesi değişmez.

## Kaynak ve sürüm ayrımı

| Alan | Eski kaynak | Yeni kaynak |
| --- | --- | --- |
| `historical_card_sources.exclusion_policy` | `retain_review_rosters_v1` | `exclude_review_games_v2` |
| Dataset `contract_version` | `historical-player-day-v1` | `historical-player-day-v2` |
| Dışlanan maçın katalog kadrosu | Frozen kimlikler korunur; boş olamaz | Zorunlu boş dizi; bilinen kimlik de taşınmaz |
| Dahil maçın katalog kadrosu | Doğrulanmış ve dolu | Doğrulanmış ve dolu |
| Oyuncu evrenine review kimliği katkısı | Var | Yok |
| Oyuncuya ait dışlanan maç sayısı | Kimlik kanıtıyla kesin sayım | Dışlama bulunan prefix'te bilinmiyor |

Yeni kaynak isteğinin caller attestation'ına `historicalExclusionPolicy=exclude_review_games_v2` yazılır; kaynak katalog sürümüne aynı politika eki eklenir. Böylece raw snapshot `input_hash`, buna eşit tarihsel `source_hash`, dataset ve oyuncu input hash'leri yeni politikayı ayırır. Salt okunur önizleme ile worker capture aynı dönüştürülmüş isteği kullanır.

Kaynak kolonu ile snapshot attestation'ı SQL'de eşleşmek zorundadır. Full marker'lı snapshot legacy kaynak gibi açılmaz; legacy snapshot da v2 kaynak diye etiketlenmez. Dataset sürümü kaynak politikasına bağlanır. Eski yayımlanmış setler veya sabit kartlar yeni anlamla yeniden okunmaz. Frozen source'u olan retry aynı kaynağı korur; yalnız eski önizleme hash'i olan istek sessizce yeni politikaya geçirilmez, yeni kapsam kontrolü gerekir.

Ortak raw snapshot altyapısı annual/daily denetim kanıtını korur: exclusion JSON'unda eski kaynakta bilinen roster kimlikleri bulunabilir. Bu **raw audit** bilgisi v2 tarihsel katalog, oyuncu evreni, hesap girdisi veya model özelliği olarak kullanılmaz. Sayısal raw satırlar zaten dışlanan maçları içermez. Annual/daily akışlarının sürümleri ve eski verileri bu değişiklikte yeniden üretilmez.

## Veritabanı ve backend

`20261101174725_AddHistoricalFullReviewExclusion` bir kaynak politika kolonu ve değer kısıtı ekler; roster CHECK'ini koşullu hale getirir. Kaynak, katalog ve dataset guard fonksiyonları yeni politikayı doğrular. Legacy boş kadro reddi ve v2 dahil maçta dolu kadro zorunluluğu sürer. V2 dışlanan maçta boş kadro kabul edilir; dolu kadro reddedilir. Source seal, v2 katalogdaki oyuncu birleşimini yalnız dahil raw satırlarla karşılaştırır.

Kaynak/tarih kataloğu denetim için tüm normal sezon maçlarını korur. Sadece dışlanan maç olan bir tarih de bu katalogda kalabilir; o tarihe ait geçmiş durumunun bulunması, dışlanan maçı model örneğine dönüştürmez. Sezon/gün dışlama sayıları tam audit sayılarıdır ve oyuncunun kaç maç kaçırdığını anlatmaz.

Saf bağımsız hesaplayıcı ve ilerlemeli timeline aynı kaynak politikasını kullanır. Yalnız `<D` dışlamaları günün kalite durumunu etkiler. Yeni kaynakta review roster'ı boş olduğundan oyuncu bazına hiçbir dışlanmış maç atfedilmez. Typed storage'daki `excluded_player_games=0`, **atfedilen roster sayısının** sıfırıdır; oyuncunun bu maçlarda bulunmadığının kanıtı değildir.

Model ve liste API'leri v2 prefix'te dışlanan maç varsa `excludedPlayerGames=null` döndürür. Hiç geçmiş dışlama yoksa gerçek `0` döner. V1 kesin sayımları değişmez. `coverageStatus=review_games_excluded` ve `full_review_games_excluded` kalite kodu açıklamayı taşır. Bu maskeleme metadata ve toplu model okumasında aynıdır; tam sezonun gelecekteki dışlaması erken günün değerini bilinmeyene çeviremez.

Atomik gün yazımı, checkpoint, iptal/retry, tek worker lideri ve manifest yayını korunur. Migration geri alınırken v2 kaynak veya dataset audit'i varsa downgrade reddedilir; kayıtlar silinmez veya legacy gibi yeniden etiketlenmez.

## UI

Kapsam önizlemesi, sayısal istatistiklerin ve kadro kimliklerinin birlikte dışlandığını açıklar. Toplam/dahil/dışlanan maç sayıları gösterilir. Oyuncu-gün listesi ve ayrıntıda v2 `null` sayım **Bilinmiyor** olarak görünür; nedeninin kadro üyeliğinin kullanılmaması olduğu belirtilir. V2 review prefix'inde uydurulmuş `0`, eksik alan veya yanlış sürümde `null` yanıt doğrulamasından geçmez.

UI açılışı, GET, önizleme veya sayfa yenileme üretim başlatmaz. Kullanıcı kapsamı kontrol ettikten sonra **Üretimi başlat** ile açık istek verir. Kaynağı olmayan eski önizleme yeni politika ile kullanılmamalıdır.

## Doğrulama kaydı

İzole doğrulamada tam backend/API regresyon paketi geçti. İlgili sonuçlar:

| Kontrol | Sonuç |
| --- | --- |
| Saf timeline / bağımsız hesap | 2.401 kontrol; 128 tarihli v2 karşılaştırması dahil |
| Kaynak önizleme / capture / SQL politika korumaları | 57 kontrol; boş pending/draft, dahil boş roster reddi, legacy ve hash ayrımı |
| Oyuncu-gün / typed saklama | 1.841 kontrol |
| Kuyruk / runtime / iki host worker | 78 / 48 / 16 kontrol |
| Atomik yayın | 60 kontrol |
| Toplu model okuma | 1.929 kontrol; v2 null dışlama maskesi dahil |
| Salt okunur / üretim API | 241 / 140 kontrol |
| UI | 161/161 test ve Vite üretim derlemesi |
| Migration kurulum → geri alma → yeniden kurulum | Ayrı izole şema kopyasında 6 kontrol; v2 audit varsa downgrade reddi ayrıca kaynak testinde |
| Build / EF model | Çözüm derlemesi 0 hata; model uyumlu. Kısıtlı NuGet vulnerability feed erişiminden iki `NU1900` uyarısı |

Migration'ın gerçek yerel kurulumu ve gerçek sezon GET önizlemeleri aşağıdaki son doğrulama kaydında tutulur. Gerçek tam sezon üretimi ajan tarafından başlatılmaz; 20. görevin kullanıcı başlangıcı/yayın kabulü ayrı kalır.

Yerel migration uygulandı. **32 NBA + 22 ML tablonun mevcut satırları ve 14 view tanımı aynı kaldı**; yalnız `20261101174725_AddHistoricalFullReviewExclusion` migration kaydı eklendi. Öncesi/sonrası satır fingerprint digest'i `b97e760185f60efebb58fedc45cc92a7de5188bbb8c942a0d2b750632140a6ce` olarak eşleşti.

Gerçek API GET önizlemeleri ve UI kontrolü:

| Hedef sezon / önceki yayın | Toplam / dahil / dışlanan maç | Maç günü | Beklenen oyuncu-gün | Durum |
| --- | --- | ---: | ---: | --- |
| 2023–24 / #1 | 1.230 / 1.224 / 6 | 160 | 104.743 | `ready`, `canCapture=true` |
| 2024–25 / #2 | 1.230 / 1.227 / 3 | 163 | 113.751 | `ready`, `canCapture=true` |
| 2025–26 / #3 | 1.230 / 1.223 / 7 | 164 | 111.672 | `ready`, `canCapture=true` |

Bu sayılar frozen yayın veya üretilmiş satır sayısı değil, doğrulanmış önizleme hedefidir. Her önizlemede günlerin toplamı, maç/dışlama sayıları ve oyuncu-gün toplamı eşleşti. Gerçek UI'da 2023–24 / yayın #1 / tam sezon önizlemesi yenilendi; **Kapsam doğrulandı**, 160 gün ve 104.743 beklenen oyuncu-gün görüldü. **Üretimi başlat** düğmesi etkin; ajan düğmeye basmadı. [UI ekranı](../verification/historical-full-review-exclusion-ready.jpg).

Önizleme sonunda sekiz tarihsel tablonun tamamı ve gerçek günlük durum tablosu boş. Tam sezon üretim süresi/sonuç eşitliği, yayımlanmış dataset ID/manifest ve model başarısı ölçülmedi. Kullanıcı UI'dan işi başlatınca 20. görevin yayın kabulüne devam edilir; kutu bu hazırlık düzeltmesiyle kapanmaz. Makinece okunabilir [doğrulama kanıtı](../verification/historical-full-review-exclusion.json), önceki engelli ön kontrolü ayrı dosyada korur. Bütün izole veritabanları kaldırıldı.

18–19. görevlerin arşiv ölçümleri eski v1 sözleşmesinin günlük/shared eşitliğini ölçer. Tekrar çalıştırılabilir v1 benchmark fixture'ı legacy politikayı açık seçer. Yeni v2, eski günlük evreniyle eşitmiş gibi karşılaştırılmaz; arşiv JSON'ları değiştirilmez.
