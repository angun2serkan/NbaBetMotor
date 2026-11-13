# Depth chart çalışma alanı ve okuma performansı

Tarih: 12 Kasım 2026. Kapsam: R03 öncesinde kullanıcı tarafından onaylanan veri çekme / takım düzeni ayrımı, insan kontrolü ve yavaş okuma akışlarının iyileştirilmesi. R03 uygulanmadı; kaynak maçlar, oyuncu kartları ve mevcut depth chart düzenleri değiştirilmedi.

## Kullanım

1. Sol menüde **Veri yönetimi → Depth chart çekimi** kaynak ve sezon seçerek veri çekmek içindir. Aktif çalışma burada izlenir. Geçmiş çalışmalar sayfalı bir tabloda listelenir; tamamlanmış çalışma kendiliğinden açılmaz.
2. Geçmişteki **Detay** butonu bir modal açar. Takım sonuçları, kimlik eşleştirmeleri ve kaynak yanıtları yalnız kendi açma butonlarıyla yüklenir. Eşleştirme taslağı bölümü kapatıp açarken korunur.
3. Ayrı **Depth Charts** menüsü sezon bazında takım kontrol listesini açar. İlk mevcut 2023+ sezon varsayılandır. Takım adı/kodu, kontrol durumu ve veri durumu ile filtrelenir. Bu küçük liste sezonun takım özetlerini taşır; oyuncu yerleşimlerini taşımaz.
4. **İncele** seçili takımın düzenini önce görüntüleme modunda açar. **Düzenle** ile pozisyon ve tercih sırası değiştirilebilir. Kaynak geçmişi başlangıçta kapalıdır.
5. **Değişiklikleri kaydet**, yalnız düzeni kaydeder. **Kontrol edildi**, **Düzenleme gerekiyor** ve gerektiğinde **Kontrolü geri al** ayrı insan kontrol işlemleridir. İsteğe bağlı kontrol notu kayıtla birlikte saklanır.
6. Önceki/sonraki takım ve **Sonraki kontrol edilmemiş takım** butonları sezon içinde dolaşır. Eksik chart'a otomatik kontrol atlaması yapılmaz; kontrol listesinde eksik veri görünür. Kullanıcı henüz hiçbir takımı onaylamış sayılmaz.

2022–2023, 2023–2024, 2024–2025 ve 2025–2026 için kullanıcı 120 takım-sezonu bu ekrandan inceleyebilir. Mevcut 2026–2027 kayıtları da seçilebilir; bu, H2 test kapsamını genişletmez.

## İnsan kontrolünün sürümü ve güvenilirliği

`nba.team_depth_chart_reviews` eklemeli kontrol geçmişidir. Her kayıt takım-sezon, mevcut kaynak sürümü, nullable manuel düzen revizyonu, durum, not ve kayıt zamanını taşır. Eski kayıt güncellenmez veya silinmez.

- Güncel durum `pending`, `needs_changes` veya `reviewed` olur. UI karşılıkları **Kontrol edilmedi**, **Düzenleme gerekiyor**, **Kontrol edildi**.
- Kaynak sürümü veya manuel düzen revizyonu değişirse eski kontrol arşivde kalır; etkin durum `pending`, `isStale: true` olur.
- PUT isteği `expectedSourceVersionId`, `expectedRevisionId` ve `expectedReviewId` taşır. Chart satırı üzerinde yayın/düzenleme ile ortak kilit altında doğrulanır. Eski veya çakışan istek `409` alır.
- Kirli taslak, geçmiş kaynak görünümü, bekleyen düzen kaydı veya sürümleri uyuşmayan detay üzerinden UI kontrol kaydı göndermez.
- Takım değişiminde bekleyen eski isteğin sonucu yeni takımın durumunu değiştirmez. Aynı oturumdaki yerleşim taslakları korunur.
- Başka sekmedeki değişiklik nedeniyle detay ve önbellek farklı sürümler gösterirse taze kontrol yanıtı ilgili sezon özetini geçersiz kılar ve ilerlemeyi yeniler.
- İnsan kontrolü, sezonluk değerlendirmenin tarihsel maçtan önce bilindiğini **kanıtlamaz**. Model girdisi uygunluğu, kronolojik kesim ve depth chart kaynak uyarlaması R03 kapsamında ayrıca çözülecektir.

Migration: `20261112135742_AddDepthChartReviews`. Yalnız yeni kontrol tablosu, aynı takıma bağlı kaynak/düzen FK'ları, durum/not kısıtları ve en son kontrol indeksi eklendi. Yerel DB'ye uygulandı; kaynak düzenlerine veya geçmiş kartlara veri yazılmadı.

## API sınırları

| Endpoint | Amaç |
| --- | --- |
| `GET /api/depth-charts/reviews?seasonEndYear=2024` | Sezon seçenekleri, 30 takımın hafif özeti, kontrol durumları ve ilerleme. Sezon verilmezse uygun varsayılan sezon. |
| `GET /api/depth-charts/teams/{id}/review` | Seçili takımın güncel kontrolü ve sürüm kimlikleri. |
| `PUT /api/depth-charts/teams/{id}/review` | Sürümleri doğrulayarak yeni kontrol kaydı eklemek. |
| `GET /api/depth-charts/runs/summaries?page=1&pageSize=10` | Kaynak ayrıntıları içermeyen sayfalı veri çekme geçmişi. |
| `GET /api/depth-charts/runs/{id}/status` | Aktif iş için hafif ilerleme yanıtı. |
| `GET /api/teams/{franchiseId}/seasons/{year}/summary` | Takım/sezon başlığı ve mevcut sezon seçenekleri. |
| `GET /api/teams/{franchiseId}/seasons/{year}/games?page=2&pageSize=5` | Depth chart okumadan bağımsız maç sayfalaması. |

Mevcut liste, detay, tam çalışma ve tam takım-sezon endpoint'leri uyum için korundu. Takım sayfası yeni özet, mevcut layout ve yeni maç endpoint'lerini bağımsız yükler. Maç sayfası değişimi yalnız maçları okur; chart kaydı maçları yeniden yüklemez.

## Performans değişiklikleri

- Geçmiş listesi artık her çalışma için tam detay üreten döngüyü kullanmaz. Kaynak snapshot metadata'sı özet ve ilerleme yanıtına dahil edilmez.
- Coverage ve çalışma takım sonuçları toplu sorgulanır. Takım/çalışma sayısı kadar ek sorgu açılmaz.
- İlerleme sayaçları SQL'de gruplanır; polling sırasında bütün hedef satırları çekilmez.
- Aktif iş tamamlandığında ilerleme polling'i durur; kapsam ve geçmiş bir kez yenilenir. Tamamlanmış geçmiş çalışma açılışta otomatik seçilmez.
- UI'da kapsam 60 saniye, küçük sezon kontrol özetleri 30 saniye tutulur. Önbellek sınırlıdır; düzen/kontrol kaydı ilgili sezonu, veri çekimi tamamlanması kapsamı ve sezon özetlerini geçersiz kılar. Geçersiz kılınmadan önce başlamış istek eski yanıtı önbelleğe geri koyamaz.
- Import ekranının kodu yalnız o sayfa açılırken yüklenir. Yeni altyapı bağımlılığı eklenmedi.

İzole PostgreSQL regresyonlarında sorgu sınırları: çalışma özeti ≤4, tek çalışma durumu ≤3, uyumlu tam geçmiş ≤4, coverage ≤7, çalışma takım sayfası ≤5. Takım özeti 2, bağımsız maç sayfası 3 sorgu.

Gerçek mevcut DB'ye salt okunur güncel host üzerinden üçer ardışık GET:

| İstek | Süreler (ms) | Yanıt |
| --- | --- | --- |
| 5 sezon kapsamı | 1042 / 31 / 17 | 2,8 KB |
| 7 çalışmanın özeti | 35 / 3 / 3 | 6,6 KB |
| Uyumlu tam geçmiş | 37 / 7 / 6 | 54,8 KB |
| 30 takımın kontrol listesi | 160 / 51 / 41 | 23 KB |
| Lakers sezon özeti | 20 / 4 / 2 | 0,8 KB |
| Lakers maçlarının ilk sayfası | 138 / 62 / 53 | 1,8 KB |

Önceki hostta geçmiş 6279–6829 ms, kapsam 2519–3889 ms ölçülmüştü. Süreç, debugger/arka plan yükü ve önbellek durumu aynı olmadığı için bu örneklerden yüzde hızlanma veya SLA çıkarılmadı. İlk çağrılar JIT/EF hazırlığı içerebilir. Ayrıntılar: [ham performans ölçümleri](../verification/depth-chart-workspace-performance-2026-11-12.json).

## Doğrulama ve işletim

- Backend derlemesi: 0 uyarı, 0 hata. EF model/snapshot uyumlu.
- `--depth-reviews-only`: gerçek HTTP + izole PostgreSQL üzerinde 41 kontrol. Kaynak/düzen değişimi, aynı anda iki kontrol, eksik chart, not/durum doğrulama, ilerleme ve geçmişin korunması dahil.
- `--depth-reads-only`: liste/son katalog/son deneme davranışları, sınırlı SQL sayısı, bağımsız takım okuma endpoint'leri ve HTTP 400/404 davranışları geçti.
- Offline doğrulama: 3.935 sayılı kontrol ve parser/iş akışı doğrulamaları geçti.
- UI: 219 Node testi; production build geçti, büyük chunk uyarısı yok.
- Sentetik API ile gerçek tarayıcı: çekim ekranında 18, kontrol/düzenleme ekranında 20 kontrol. Kaydetme/onay ayrımı, sürüm çakışmaları, gecikmiş yanıt, önbellek, taslak, maç sayfalaması ve 390 px mobil dahil.
- Gerçek kaynak DB ile salt okunur tarayıcı: 10 kontrol; 30 takım, ilk durum 0/30, kapalı geçmişin yüklenmemesi, düzenleme açılışı ve mobil taşma kontrolü. Kullanıcı adına onay/yerleşim kaydı yazılmadı.

Tarayıcı testleri UI reposunda `tests/depth-import-browser.mjs` ve `tests/depth-workspace-browser.mjs` olarak tekrar çalıştırılabilir. [Derlenmiş doğrulama kaydı](../verification/depth-chart-workspace-verification-2026-11-12.json).

Mevcut 5080 backend'i Rider debugger altında eski derlemeyle çalışıyordu. Yeni endpoint'lerin normal 5173 UI üzerinden kullanılabilmesi için Rider'daki backend yeniden başlatılmalıdır. Doğrulama için ayrı, geçici, arka plan işçisi olmayan ve HTTP/DB yazmaları kapalı 5294 hostu kullanıldı; kullanıcının debugger oturumu sonlandırılmadı.
