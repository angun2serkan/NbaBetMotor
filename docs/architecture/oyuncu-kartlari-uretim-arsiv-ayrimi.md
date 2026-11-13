# Oyuncu kartları — üretim ve arşiv ayrımı

Tarih: 12 Kasım 2026. R03 öncesindeki kullanıcı deneyimi ve okuma performansı ara geliştirmesi. Kart hesaplama formülleri, H1/H2 özetleri, sezon içi/son 5/10/20 pencereleri ve yayımlanmış sonuçlar korunur. Bu çalışma için migration gerekmez.

## Kullanıcı akışı

| Alan | İşlev |
| --- | --- |
| Veri yönetimi → Kart üretimi | Kapsam seçimi, önizleme, üretimi başlatma ve çalışma takibi. |
| Oyuncu kartları → Arşiv | Hesaplanmış kartları sezon ve yayın üzerinden inceleme. Üretim formu ve iş geçmişi yüklenmez. |
| Sabit sezon kartları | Tamamlanmış sezonun yayımlanmış kartları. Yayın → oyuncu listesi → kart modalı. |
| Günlük kartlar | Bağımsız günlük üretim akışının yayınları. Sezon/kesim günü → yayın → oyuncu → kart modalı. |
| Tarihsel veri setleri | Geçmiş sezonun topluca üretilmiş maç günü kartları. Veri seti → maç günü → oyuncu → kayıtlı sayısal kart. |

Üretim ve arşiv arasında açık geçiş butonları vardır. Tür değiştirirken sezon korunur; önceki türe ait oyuncu/çalışma seçimleri taşınmaz. Hesaplanmış kart değerleri salt okunurdur.

Üretimde tamamlanmış çalışmalar kendiliğinden açılmaz. Geçmiş, özet satırlar halinde gösterilir; kullanıcının **Detay** butonu seçili çalışmayı modalda açar. Sabit/günlük üretim geçmişi mevcut API sınırıyla son 25 çalışmayı gösterir ve bunu başlığında belirtir. Tarihsel çalışma ve temizleme listeleri kendi mevcut sayfalamasını korur. Yayın arşivleri ayrıca gerçek sunucu sayfalamasına sahiptir; 50 yayınla sınırlı değildir.

Arşivde seçim ilerledikçe üst liste kapanır. Önceki listeye dönüş butonları seçili sezonu ve gerekli bağlamı korur. Sabit/günlük kart modalları Escape ve açık kapatma butonuyla kapanır; klavye odağı modal içinde dolaşır ve kapatıldığında açan butona döner. Tarihsel oyuncu kartı, üst tabloların yerini alan tek detay görünümüdür.

## Mevcut kartların yeri

Salt okunur kontrolde 2022–2023, 2023–2024, 2024–2025 ve 2025–2026 için birer sabit sezon yayını; son üç sezon için birer yayımlanmış tarihsel veri seti bulundu. Bağımsız günlük yayın sayısı sıfırdır. Bu, tarihsel veri setlerinin içindeki günlük kartların kaybolduğu anlamına gelmez: bunlar **Tarihsel veri setleri** sekmesindedir. Yeni kart üretimi veya veri taşıma yapılmadı.

## Okuma ve sürüm sınırları

Yeni arşiv adresleri:

- `/player-cards/archive/annual`
- `/player-cards/archive/daily`
- `/player-cards/archive/historical`

Mevcut `/player-cards/annual`, `/player-cards/daily`, `/player-cards/historical` adresleri üretim yönetimi olarak korunur. Eski adreslerdeki yayın/kart/veri seti kimlikleri silinmez; arşive açık geçiş bağlantısı sunulur. Bu bağlantılar arka planda kart detayını indirmez.

| API | Amaç |
| --- | --- |
| `GET /api/player-cards/archive-options` | Sezonlar ve yayımlanmış sabit/günlük/tarihsel kayıt sayıları. Üretim uygunluğu veya kaynak veriler okunmaz. |
| `GET /api/player-cards/annual-publications?seasonEndYear=2026&page=1&pageSize=25` | Tam yayımlanmış sabit sezon yayınlarının sayfalı listesi. |
| `GET /api/player-cards/daily-publications?targetSeasonEndYear=2026&asOfDateExclusive=2026-01-10&page=1&pageSize=25` | Tam yayımlanmış günlük yayınların sayfalı listesi; kesim günü isteğe bağlı. |
| `GET /api/player-cards/annual-cards/{id}?publicationId={publicationId}` | Kartın seçili sabit yayının tam üyesi olduğunu doğrulayarak detay okuma. |
| `GET /api/player-cards/daily-states/{id}?publicationId={publicationId}` | Günlük kartın seçili yayının tam üyesi olduğunu doğrulayarak detay okuma. |

Eski toplu yayın endpoint'leri ve yayın kimliği olmadan detay okuma uyumluluk için korunur. Yeni arşivden detay isteği seçili yayın kimliğini taşır. Aynı oyuncunun aynı sezondaki başka bir hesaplama sürümü yanlış yayının içinde gösterilmez. Geçerli kart, oyuncu listesinin başka sayfasında olsa da doğrudan bağlantıyla açılabilir; tarihsel karttan önceki sezon referansına geçiş bu şekilde çalışır.

Tarihsel arşiv yalnız yayımlanmış setleri listeler. Detay bağlantısında sezon, kesim günü ve yayın manifesti doğrulanır. Yanlış sezon/manifest veya yayımlanmamış/silinmekte olan set, sayısal kart okumaya geçemez. Üretim iptal/yeniden deneme ve kalıcı temizleme önizlemesi/yazılı onay kuralları korunur.

## Performans

- Üretim ve arşiv farklı bileşenler olarak açılır; birbirlerinin veri istekleri çalışmaz. Kart sayfalarının kodu ihtiyaç olduğunda yüklenir.
- Sezon seçenekleri 30 saniyelik sınırlı önbellektedir. Açık yenileme ve üretimin tamamlanmasının gözlenmesi bu önbelleği geçersiz kılar. İptal edilen veya eski seçime ait yanıt yeni ekranın verisini değiştirmez.
- Sabit/günlük iş geçmişinde her iş için ayrı sorgu döngüsü kaldırıldı. Günlük iş sayaçları için bütün gün kayıtları indirilmez; SQL'de gruplanır.
- Günlük sezon seçenekleri ilk maç tarihlerini tek toplu sorguyla alır.
- Oyuncu sayfası açılırken tüm yayın manifesti indirilmez; küçük yayın bilgisi, toplam ve seçili oyuncu sayfası okunur.
- Yayın ve oyuncu listeleri varsayılan 25 kayıtla sayfalanır. Kapalı kart/çalışma ayrıntıları istek üretmez. H1/H2 ve istatistik gösterimi değişimleri mevcut detay verisini kullanır.

İzole PostgreSQL regresyonları: arşiv seçenekleri 3, sabit/günlük iş geçmişi 2, günlük üretim seçenekleri 3, yayın sayfası 3, oyuncu sayfası 3 sorgu. Bu sınırlar çoklu iş ve 55 yayın içeren geçici veriler üzerinde doğrulandı.

Gerçek yerel DB'ye geçici salt okunur host üzerinden üçer ardışık GET'in ortancası:

| Okuma | Süre | Yanıt |
| --- | --- | --- |
| Arşiv sezon seçenekleri | 19,66 ms | 618 bayt |
| Sabit sezon yayın listesi | 3,30 ms | 227 bayt |
| 602 oyunculu yayının ilk 25 oyuncusu | 119,64 ms | 3.323 bayt |
| Boş bağımsız günlük yayın listesi | 4,06 ms | 45 bayt |
| Tarihsel yayımlanmış set listesi | 8,79 ms | 1.047 bayt |

Bunlar kısa localhost ölçümleridir; yük testi veya yüzde hızlanma iddiası değildir. İlk çağrı JIT/EF hazırlığı içerebilir; DB/OS önbelleği sıfırlanmadı. [Ham ölçümler ve kapsam](../verification/player-card-workspace-performance-2026-11-12.json).

## Doğrulama ve çalıştırma

- Backend derlemesi: 0 uyarı, 0 hata. İzole PostgreSQL/HTTP üzerinde 158 kontrol geçti (49 sabit yönetim, 64 günlük yönetim, 17 sabit arşiv, 19 günlük arşiv, 9 HTTP).
- UI: 228 Node testi ve production build geçti. Yeni bağımlılık eklenmedi.
- Sentetik API'li tarayıcı: 33 sabit/günlük ve 29 tarihsel kontrol geçti. Üretim iptal/yeniden deneme, yayın üyeliği, gecikmiş yanıtlar, eski bağlantılar, H1/H2 ile sıfır/eksik değer ayrımı, modal klavyesi ve silme onayı dahil.
- Gerçek veriyle tarayıcı: yalnız GET kullanarak 16 kontrol geçti; 602 oyunculu yayında 25 kayıtlık sayfalama, yayına bağlı detay, H1/H2, tarihsel set/gün/oyuncu akışı ve mobil taşma kontrolü dahil.
- Her iki repoda `git diff --check` temiz. Sayısal sonuçlar [doğrulama kaydında](../verification/player-card-workspace-verification-2026-11-12.json) saklanır.

Tekrar çalıştırılabilir UI testleri: `tests/cards-annual-daily-browser.mjs`, `tests/player-card-historical-workspace-browser.mjs`. Backend doğrulama komutu: `NbaBetMotor.Scraping.Verification --player-card-archive-only`.

Normal uygulamanın 5080 backend'i son kontrolde yeni `archive-options` endpoint'ine 404 dönüyordu. Yeni UI'nın çalışması için Rider'daki backend yeniden başlatılmalıdır. Kullanıcının debugger oturumu durdurulmadı; doğrulama geçici 5295 hostunda, arka plan işçisi olmadan ve HTTP/DB yazmaları kapalı olarak yapıldı.

R03 ortak oyuncu-maç snapshot'ı bu çalışmanın kapsamında değildir ve checklist'te açık kalır.
