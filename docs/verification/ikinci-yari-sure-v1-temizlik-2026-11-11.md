# Eski ikinci yarı süre modelinin kaldırılması

Tarih: 11 Kasım 2026. Durum: kod, UI ve yerel geliştirme veritabanı temizliği tamamlandı. Yeni model geliştirilmedi.

## Talep ve uygulama sırası

Kullanıcı önce kurulacak yeni yapının ayrıntılı planını, ardından mevcut model kodu ve üretilmiş verilerinin temizlenmesini istedi. Önce [19 adımlı v2 geliştirme planı](../plans/ikinci-yari-sure-arastirmasi-v2-gelistirme-plani.md) kaydedildi; kaynak/veri geri dönüş kopyaları alındıktan sonra temizlik uygulandı. [Checklist](../plans/ikinci-yari-oyuncu-sure-tahmini-checklist.md) yeni plana geçirildi; yeni geliştirmede ilk görev R00, bütün R00–R18 uygulama adımları henüz açık.

## Kaldırılan aktif yapı

- Backend'de eski `SecondHalfMinutes` API/controller, worker, uygulama sözleşmeleri, okuyucular, tahmin/dağıtım/deney hizmetleri, CLI ve modele özgü testler kaldırıldı. DI, solution/proje kaynakları ve ortak test çağrıları temizlendi.
- İki entity ve iki configuration dosyası, beş DbSet kaldırıldı; EF model snapshot'ı güncellendi.
- UI'da 21 kaynak/stil/yardımcı dosya ve 8 modül test dosyası kaldırıldı. Uygulama sayfası, menü, route/query ve API bağlantıları temizlendi. Eski model URL'si uygulamanın normal bilinmeyen rota davranışıyla box-score toplama sayfasına gider; eski UUID koşu kimliği aktarılmaz.
- Dokuz üretilmiş CSV/JSON/Markdown doğrulama çıktısı, üç eski deney raporu/index'i ve eski model mimari belgesi aktif repodan kaldırıldı. Eski plan bağlantısı v2'ye yönlendiren belgeye dönüştürüldü.
- Ortak tarihsel okuyucu testlerindeki yalnız eski süre modeline bağlı kontroller çıkarıldı. Oyuncu kartlarının sayısal doğruluğu, tarih kesimi, değişmezlik ve salt okunur okuma kontrolleri korundu.

## Veritabanı işlemi

`20261111124640_RemoveLegacySecondHalfMinutes` migration'ı 11 Kasım 2026, 12:50 UTC'de yerel geliştirme DB'sine uygulandı. Önceki uygulanmış migration'lar değiştirilmedi; `AddSecondHalfMinutesExperiments` dosyaları da migration zincirinin bir parçası olarak korunur. Bunlar aktif model uygulaması değildir.

| Kaldırılan tablo | Yedeklenen/silinen satır |
| --- | ---: |
| `ml.second_half_minutes_experiments` | 3 |
| `ml.second_half_minutes_experiment_artifacts` | 4 |
| `ml.second_half_minutes_runs` | 16 |
| `ml.second_half_minutes_run_games` | 2.461 |
| `ml.second_half_minutes_run_scores` | 2.452 |
| **Toplam** | **4.936** |

İşlem öncesinde bekleyen/çalışan model işi yoktu. Hedef tablolara dışarıdan gelen FK, bağlı view veya ilgili saklı fonksiyon bulunmadı. Beş tablo erişim kilidi altında, yedekteki satır sayıları ve migration durumu tekrar doğrulanarak tek transaction'da kaldırıldı. `CASCADE` veya şema silme kullanılmadı. İşlem sonunda eski model tablosu sayısı sıfır.

Korunan 66 tablonun öncesi/sonrası satır sayıları karşılaştırıldı: **65 uygulama tablosunun sayısı değişmedi**; yalnız `nba.__EFMigrationsHistory` yeni kayıt nedeniyle 26'dan 27'ye çıktı. `ml` içindeki 24 kart/tarihsel veri tablosu ve `nba` kaynakları kaldı. Satır sayısı denetimi tam içerik checksum'u olarak sunulmaz; uygulanan SQL de yalnız beş DROP ve migration geçmişi INSERT'i içerir.

Ham maçlar, oyuncu/takım kimlikleri, Q1–Q4 box-score, kaynak snapshot'ları, review kayıtları, oyuncu kartları/yayınları, tarihsel veri setleri/manifestleri/işleri, depth chart ve devre oran toplama verisi temizleme kapsamı dışındadır. Kartlardaki H1/H2 geçmişleri gerçek kaynak hesaplarıdır; eski model tahmini olarak silinmedi.

## Geri dönüş kopyası

Yerel paket, aktif `server` ve `ui` repoları dışında şu dizindedir:

`/Users/ethemserkanangun/Documents/Projects/nba-bet-motor/.local-backups/second-half-v1-20261111T124502Z`

- `server-source-before.tar.gz`: 718 kaynak/doküman dosyası; git HEAD `a5c874d34ff5ccad4ce9741d25e3c45b16b8daf6`.
- `ui-source-before.tar.gz`: 141 kaynak/doküman dosyası; git HEAD `a61e4f373818539fb9e030074648fff567824239`.
- Her repo için işlem öncesi git durumu ve commit edilmemiş diff ayrıca kayıtlıdır. Kaynak arşivleri commit edilmemiş dosyaları da kapsar; `appsettings` ve `.env` içerikleri arşivlere alınmadı.
- `second-half-model-tables-before.dump`: yalnız beş model tablosunun custom-format PostgreSQL yedeği; 16.508.081 byte.
- `manifest.json`: kaynak/veri SHA-256 değerleri, tablo sayıları, geri yükleme ve temizlik sonucu.
- `db-counts-before.json`, `db-counts-after.json`, `applied-removal.sql`: işlem kanıtları.

Kaynak arşivlerinin bütün üyeleri okunarak doğrulandı. DB yedeği `pg_restore` katalog/dekompresyon kontrolünden sonra ayrı geçici DB'ye pre-data ve data bölümleriyle geri yüklendi; beş tablonun bütün satır sayıları eşleşti. Bu veri okunabilirlik kontrolünde kaynak DB'deki dış FK'lerin bulunduğu post-data bölümü uygulanmadı. Geçici DB kaldırıldı.

Migration'ın `Down` yönü yalnız şemayı yeniden kurar; silinen kayıtları geri getirmez. Geri dönüş gerektiğinde uyumlu eski kod/şema ve bu veri yedeği birlikte ele alınmalı; güncel kullanıcı çalışmasının üzerine koşulsuz arşiv açılmamalıdır. Yerel paket Git'e dahil değildir; başka makineye otomatik taşınmaz.

## Doğrulama

| Kontrol | Sonuç |
| --- | --- |
| Tam backend solution derlemesi | 0 hata, 0 uyarı |
| Kalan çevrimdışı backend doğrulamaları | 3.918 sayılı kontrol geçti; ayrıca depth-chart ve turnover kontrolleri geçti |
| Korunan tarihsel okuyucu PostgreSQL regresyonu | 1.929 izole kontrol geçti |
| Boş DB'de migration zinciri | Yeni kaldırma migration'ı dahil başarılı |
| EF pending model changes | Yok |
| UI testleri, Node 24 | 196/196 geçti |
| UI production build | Başarılı, 86 modül |
| Git whitespace/diff kontrolü | Her iki repoda temiz |
| Aktif kod/bundle referansları | Eski süre modülü yok; migration geçmişi ve kaldırılmış URL regresyon testi açıklanan istisnalar |
| Yedekten izole geri yükleme | Beş tablo/satır sayısı eşleşti |
| Yerel DB son kontrolü | Eski model tablosu 0; korunan uygulama tablolarında sayısal değişim yok |

İzole tarihsel okuyucu testi kendi geçici veritabanında sayısal eşleşme, sınırlı salt okunur sorgular, kronolojik cursor, sabit veri sürümleri, eksik geçmiş ve değişmez çıktıları doğruladı. Göreve ait geçici test veritabanları kaldırıldı.

## Çalışan uygulama ve sonraki iş

Kontrol sırasında 5080 portunda kullanıcıya ait eski backend süreci çalışıyordu; bu süreç sonlandırılmadı. Yeni kodun yüklenmesi ve eski worker'ların bellekten çıkması için backend yeniden başlatılmalı, UI yenilenmelidir. Kaynak kod, güncel derleme ve DB temizliği tamamlanmıştır; eski süreç yeni build'i kendiliğinden yüklemez.

Yeni sistem uygulanmadı ve bağımsız 2025–2026 sezonu model seçimi/testi için açılmadı. Sonraki geliştirme görevi v2 planındaki **R00 — Hedef, kapsam ve karar sözleşmesi**dir. Commit yapılmadı.
