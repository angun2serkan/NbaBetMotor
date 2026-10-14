# NBA Bet Motor backend

.NET 8 backend; PostgreSQL `nba_bet_motor` veritabanındaki mevcut `nba` şemasını kullanır.

## Çalıştırma

`src/NbaBetMotor.Api/appsettings.json` içinde `ConnectionStrings:NbaBetMotor` yapılandırılmalıdır. Bu dosya Git tarafından yok sayılır. Şema ve sürüm takibi EF Core migrations ile yönetilir; yeni kurulumda aşağıdaki migration komutunu çalıştırın.

```sh
dotnet run --project src/NbaBetMotor.Api --launch-profile http
```

API: `http://localhost:5080`; Swagger: `http://localhost:5080/swagger`.
Veritabanı kontrolü: `GET /health/database`.


## EF Core ve migration kullanımı

.NET 8 ile uyumlu EF Core 9 ve Npgsql EF provider 9 kullanılır. `DataAccess/NbaDbContext.cs` mevcut 19 tabloyu ve 14 view’ı eşler. Ayrı `Configurations` dosyaları kolonları, birleşik anahtarları, ilişkileri, kimlik üretimini, varsayılanları, indeksleri ve check kısıtlarını tanımlar. View modelleri `DataAccess/Views` altında keyless ve salt okunurdur; LINQ ile sorgulanabilir.

Standart okumalar LINQ ve `AsNoTracking` davranışıyla yapılır. Franchise ve venue kayıtları EF üzerinden yazılır. Scraper’ın `ON CONFLICT`, toplu kayıt, kaynak/provenance ve kısmi veri koruma işlemleri SQL olarak kalır. `PostgresSession`, bu komutları aynı scoped `NbaDbContext` bağlantısı ve transaction’ına bağlar; EF ve SQL kayıtları birlikte commit/rollback olur. Katmanlar arasındaki repository arayüzleri değişmez. EF paketleri Infrastructure katmanındadır.

`stat_count`, `stat_ratio` ve `nonnegative_numeric` PostgreSQL domain’leri korunur; özel type mapping ile EF’den okunup yazılır. `game_scopes.label`, veritabanındaki üretilmiş kolona shadow property olarak eşlenir; Domain nesnesi etiketi scope numarasından hesaplamayı sürdürür.

Komutları **server** klasöründe çalıştırın:

```sh
dotnet tool restore
dotnet ef database update --project src/NbaBetMotor.Infrastructure
```

`AdoptExistingNbaSchema`, boş veritabanında bütün tablo, domain ve view’ları kurar. Mevcut şemada kolonları, anahtarları, varsayılanları, indeksleri ve domain yapısını kontrol eder; uyumsuz bir şemayı devralmaz. Referanslanmayan UNIQUE constraint’ler aynı isimli unique index’lere çevrilir; benzersizlik kuralları korunur ve sonraki EF index migration’larıyla uyum sağlanır. Referanslanan alternate key constraint’leri korunur. Mevcut maç ve istatistik kayıtları değiştirilmez. Uygulanan migration’lar `nba.__EFMigrationsHistory` tablosunda tutulur. İlk migration’ın SQL/JSON kaynakları assembly içine gömülüdür; kardeş `database` klasörüne ihtiyaç duymaz.

Entity veya configuration değişikliğinden sonra:

```sh
dotnet ef migrations add DegisiklikAdi --project src/NbaBetMotor.Infrastructure --output-dir DataAccess/Migrations
dotnet ef migrations script --project src/NbaBetMotor.Infrastructure --output migration.sql
dotnet ef database update --project src/NbaBetMotor.Infrastructure
```

Oluşan migration’ı inceleyip uygulayın. Migration dosyaları ve `NbaDbContextModelSnapshot.cs` Git’e eklenir. Yalnızca uygulama kodu değiştiyse yeni migration gerekmez. Kontrol için:

```sh
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure
```

Design-time factory API’yi veya scraper’ı başlatmadan bağlantıyı API `appsettings.json` dosyasından okur. `ConnectionStrings__NbaBetMotor` ortam değişkeni verilirse onu kullanır. Parola migration dosyalarına yazılmaz. API açılışında otomatik migration çalıştırılmaz.

View SQL’i veya domain tanımı değişecekse yeni migration’ın `Up`/`Down` metodunda `migrationBuilder.Sql(...)` ile açıkça yönetin; EF bunların SQL gövdesindeki değişikliği kendiliğinden üretmez. İlk migration’daki gömülü kaynakları değiştirmeyin. Dolu veritabanını devralan başlangıç migration’ının `Down` işlemi engellenir; sonraki migration’lar kendi `Down` işlemleriyle geri alınabilir.

## Scrape başlatma

`POST /api/scraping/runs`:

```json
{
  "seasonEndYear": 2026,
  "mode": "daily",
  "fromDate": "2025-10-21",
  "toDate": "2025-10-21"
}
```

`seasonEndYear: 2026`, 2025–26 sezonudur. Tarihler Basketball Reference takvimindeki maç tarihini ifade eder. `daily` aynı iki tarih ister. `historical` ve `manual` isteğe bağlı bir tarih aralığı kabul eder; tarihler verilmezse sezonun bütün ayları okunur. İlk UI testi için tek günlük bir aralık uygundur.

Yanıt `202 Accepted`, `{ "runId": 123, "status": "running" }` ve durum adresini veren `Location` başlığıdır. İstek tamamlandıktan sonra scrape arka planda devam eder. Aynı anda bir scrape çalışır; ikinci başlatma `409` döndürür. Parser sürümünü backend belirler.

| İstek | Amaç |
| --- | --- |
| `GET /api/scraping/runs?limit=25` | Son çalışmalar |
| `GET /api/scraping/runs/123` | Durum, ilerleme ve kaynak yanıtları |
| `POST /api/scraping/runs/123/cancel` | Aktif işi durdurma |
| `GET /api/games?seasonEndYear=2026` | Kaydedilen normal sezon maçları |
| `GET /api/games?seasonEndYear=2026&fromDate=2025-10-21&toDate=2025-10-21` | Tarih aralığındaki maçlar |
| `GET /api/games/456?scopeNo=0` | Maç toplamı |
| `GET /api/games/456?scopeNo=1` | İlk çeyrek |
| `GET /api/games/456?scopeNo=5` | İlk uzatma |

`scopeNo=0` maç toplamı, `1–4` çeyrekler, `5` ve sonrası uzatmadır. Maç detayında takım/oyuncu isimleri, basic/advanced istatistikler, line score, mevcut dönemler ve `coverage` döner. Eksik kaynak veri `null`/`unavailable` olarak kalır. Eksik dönem yeniden scrape edildiğinde önceki başarılı veri korunabilir; `coverage` ve `sourceSnapshotId` verinin hangi kaynaktan geldiğini gösterir. DNP/DND/inactive oyuncular kadroda görünür, kendilerine sıfır istatistik üretilmez.

Durum yanıtı `{ "run": { ... }, "sourceSnapshots": [...] }` biçimindedir. `run.status` PostgreSQL'deki `running`, `succeeded`, `partial` veya `failed` değeridir. `run.progress` toplam, kaydedilen, atlanan ve başarısız maç sayılarını, aşamayı ve işlenen kaynak maç kimliğini taşır. UI, 1–2 saniyede bir sorgulayabilir. `canCancel` düğmenin kullanılabilirliğini gösterir. `executionState=finalization_pending` durumunda veri tabanına son durum yazılması tekrar denenir; yeni iş kabul edilmez.

`partial` bazı maçların kaydedildiğini, bazı maçların hata verdiğini belirtir. İptal edilen çalışma mevcut şema nedeniyle `failed` ve `Scrape cancelled.` mesajıyla kapanır. Yeni çalışmaların ilerleme sayaçları ve istek tarihleri PostgreSQL’de saklanır; yeniden başlatmadan sonra okunabilir. Eski çalışmalarda tarih aralığı tahmin edilerek geri yüklenir. Kalıcı durum ve kaynak snapshot kayıtları PostgreSQL'den okunur. Backend yeniden başladığında yarıda kalmış işler hata durumuna alınır; otomatik yeniden çalıştırılmaz.

## Kaynak erişimi

Takvim ayları keşfedilir, tamamlanmış maçlar tek tek okunur. Playoff, play-in, preseason ve NBA Cup finali kaydedilmez; normal sezona sayılan diğer Cup maçları alınır. Tamamlanmamış maçlar şimdilik atlanır. Oyuncu kimlikleri box-score bağlantılarından oluşturulur; oyuncu profil parser'ı mevcut olsa da her oyuncu için ayrı profil isteği yapılmaz.

Tek backend sürecinde tüm kaynak HTTP istekleri aynı limiter'dan geçer. İstekler arasında en az 3,1 saniye beklenir; yönlendirmeler ve yeniden denemeler de 20/dakika sınırına dahildir. `429` yanıtında `Retry-After` beklenir. `403` erişimi durdurur; backend yeniden başlatılana veya limiter açıkça sıfırlanana kadar yeni kaynak isteği gönderilmez. Yeniden başlatmak kaynak engelini kaldırmaz; kaynak erişimi düzelmeden tekrar başlatılmamalıdır. Bu düzen bir API süreci içindir; birden fazla backend süreci için ortak kuyruk ve dağıtılmış limiter gerekir.

React geliştirme sunucuları `localhost` / `127.0.0.1` üzerindeki `5173` ve `3000` portlarından bağlanabilir. Başka adresler için `Cors:AllowedOrigins` yapılandırılmalıdır.

## Doğrulama

```sh
dotnet run --project tests/NbaBetMotor.Scraping.Verification
```

Bu komut sentetik, kaynak yapısına benzeyen HTML fixture'larını ve HTTP/limiter testlerini çalıştırır; Basketball Reference'a istek göndermez.

```sh
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

İkinci komut `psql` ve `pg_dump` gerektirir. Yerel ayarlardan bağlantıyı okur, mevcut şemayı geçici bir test veritabanına kopyalar ve gerçek parser → iş akışı → PostgreSQL → HTTP API akışını temsilî HTML ile test eder. EF migration’ını mevcut şemada ve boş bir veritabanında doğrular. Test veritabanlarını kaldırır ve mevcut NBA tablolarındaki verilerin ve EF migration geçmişinin değişmediğini kontrol eder. Kalıcı veritabanı testlerinin tek başına çalıştırılması için önce doğrulama projesi derlenmiş olmalıdır.

Otomatik entegrasyon kontrolleri sentetik kaynak HTML’i kullanır ve Basketball Reference’a istek göndermez. Kaydedilmiş canlı 2022–23 HTML’leri ayrıca çevrimdışı incelenmiştir; kaynak erişimi ve yeni sezonların HTML yapısı ayrı koşullardır.

## Maç bazında scrape takibi

Önceki `002_scrape_game_tracking.sql` değişiklikleri ilk EF migration’ına dahildir. Yeni kurulum ve sonraki şema değişiklikleri için EF migration komutlarını kullanın.

`scrape_run_games`, takvimde bulunan maçları işlenmeden önce kaydeder. Durumlar: `pending`, `processing`, `succeeded`, `already_saved`, `failed`, `interrupted`, `not_ready`, `excluded`. Başarılı durum, box-score kayıtlarıyla aynı işlemde kaydedilir. İptal veya backend yeniden başlatması bekleyen/işlenen maçları `interrupted` olarak kapatır. Her maçın hata nedeni kalıcı saklanır; çalışma özetindeki ilk beş hata sınırı maç listesini etkilemez.

- `GET /api/scraping/runs/{runId}/games?group=saved&page=1&pageSize=50`: kaydedilenler ve zaten kayıtlı olanlar.
- `GET /api/scraping/runs/{runId}/games?group=unsaved&page=1&pageSize=50`: hatalı, yarıda kalan, bekleyen ve henüz tamamlanmamış maçlar. Sayfa boyutu en fazla 100’dür.
- `POST /api/scraping/runs/{runId}/retry` ve `{ "gameKey": "202210190UTA" }`: yalnızca bu maçı yeni çalışmada tekrar dene. `{ "gameKey": null }`: çalışmanın yeniden denenebilir tüm eksik maçlarını seç. Eski çalışma geçmişi korunur; yeni çalışmada `parentRunId` bulunur.

Aynı sezon/aralık tekrar başlatıldığında, final skoru ile maç toplamı, Q1–Q4 ve varsa bütün uzatmaların takım/oyuncu temel verileri ve coverage kayıtları kontrol edilir. Tamamlanmış maç için box-score HTTP isteği gönderilmez. Sezon takvimi yine okunur. Eksik bir çeyrek tekrar çekilmeyi gerektirir; isteğe bağlı gelişmiş istatistiklerin kaynakta bulunmaması tamamlanmış bir maçı yeniden çekmeye zorlamaz. Bilinçli düzeltme için API isteğinde `forceRefresh: true` kullanılabilir; UI’nın normal başlatması bu seçeneği göndermez.

Eski çalışmaların tarih aralığı saklanmadığından, backend saklanan takvim HTML’lerinden geçmişi kaynak isteği göndermeden oluşturur ve `historyInferred` ile işaretler. Eski kesin hata nedenleri geri getirilemeyebilir; yeni çalışmaların sezon, tarih aralığı, sayaçları ve maç durumları kalıcıdır. Saklanan kaynak dosyaları silinirse eski geçmişin geri yüklenmesi sınırlanır. Normal sezon sınırı, takvimdeki play-in/playoff başlangıcından önceki maçlarla belirlenir; box-score sınıflandırması da korunur.

## Hatalı kaynak istatistikleri

`AddBoxScoreWarnings` migration’ı `nba.box_score_warnings` tablosunu ekler. Yerel veritabanına uygulandıktan sonra backend yeniden başlatılmalıdır. Başka bir ortamda `dotnet ef database update --project src/NbaBetMotor.Infrastructure` komutuyla uygulanır.

Parser, kaynak sayıları alanın anlamına göre kontrol eder. Negatif temel sayımlar ve negatif oran/rating değerleri `null` yapılır; negatif `plusMinus`, `gameScore` ve `bpm` korunur. `threePaRate` 0–1 aralığıyla sınırlıdır; TS%, eFG% ve diğer tahmini oranlara topluca %100 üst sınırı uygulanmaz. Çelişen atış sayılarında hangi değerin doğru olduğu seçilmez; ilgili iki değer `null` tutulur. Desteklenen decimal hassasiyetini aşan değerler de uyarıya dönüşür. Eksik kaynak verilerinde ve geçerli sıfırlarda uyarı üretilmez.

Uyarı; maç, takım, oyuncu (varsa), dönem, dataset, alan adı, özgün `data-stat`, kaynak değeri, neden ve snapshot kimliğini taşır. Örneğin Denver–Utah 19 Ekim 2022 maçında Nickeil Alexander-Walker’ın kaynak AST% değeri `-505.3` olarak saklanır; `astRatio=null`, temel `ast=1` kalır. Kaynağın orijinal HTML’i korunur.

Uyarılar ve maç verileri aynı transaction’da kaydedilir. Yeni başarılı dataset, önceki uyarılarını değiştirir; kaynak düzeldiğinde uyarı kaldırılır. Dataset eksikse tutulan eski verinin uyarısı ve snapshot’ı da tutulur. Silinen oyuncu/dönem/faktların eski uyarıları temizlenir. Veri kalitesi uyarısı maçın durumunu `failed` yapmaz; bilinen anomali sürekli otomatik yeniden çekime yol açmaz. Bilinçli bir düzeltme çekimi için `forceRefresh=true` kullanılabilir.

`GET /api/games/{gameId}?scopeNo=...` yanıtında `warnings` seçilen döneme göre döner. React, ilgili hücrede `— ⚠` ve açıklama gösterir; maç detayında kaynak değerini ve nedenini listeler. Tanınmayan HTML yapısı, okunamayan sayılar ve skor/kimlik uyuşmazlıkları mevcut parser doğrulamasına tabidir; sessizce düzeltilmez.

Saklanan gerçek sayfayı ağ isteği göndermeden ayrı test veritabanında doğrulamak için:

```sh
NBA_SAVED_UTA_HTML=/tam/yol/202210190UTA.html python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```
