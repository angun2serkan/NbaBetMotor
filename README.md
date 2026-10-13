# NBA Bet Motor backend

.NET 8 backend; PostgreSQL `nba_bet_motor` veritabanındaki mevcut `nba` şemasını kullanır.

## Çalıştırma

`src/NbaBetMotor.Api/appsettings.json` içinde `ConnectionStrings:NbaBetMotor` yapılandırılmalıdır. Bu dosya Git tarafından yok sayılır. Mevcut `tables.sql` ve `views.sql` yeterlidir; bu adım için yeni SQL scripti gerekmez.

```sh
dotnet run --project src/NbaBetMotor.Api --launch-profile http
```

API: `http://localhost:5080`; Swagger: `http://localhost:5080/swagger`.
Veritabanı kontrolü: `GET /health/database`.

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

`partial` bazı maçların kaydedildiğini, bazı maçların hata verdiğini belirtir. İptal edilen çalışma mevcut şema nedeniyle `failed` ve `Scrape cancelled.` mesajıyla kapanır. İlerleme sayaçları ve istek tarihleri bellekte tutulur; yeniden başlatmadan sonra eski çalışmalarda bu alanlar `null` olabilir. Kalıcı durum ve kaynak snapshot kayıtları PostgreSQL'den okunur. Backend yeniden başladığında yarıda kalmış işler hata durumuna alınır; otomatik yeniden çalıştırılmaz.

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

İkinci komut `psql` ve `pg_dump` gerektirir. Yerel ayarlardan bağlantıyı okur, mevcut şemayı geçici bir test veritabanına kopyalar ve gerçek parser → iş akışı → PostgreSQL → HTTP API akışını temsilî HTML ile test eder. Test veritabanını kaldırır ve mevcut 17 tablodaki verilerin değişmediğini kontrol eder. Kalıcı veritabanı testlerinin tek başına çalıştırılması için önce doğrulama projesi derlenmiş olmalıdır.

Bu geliştirme sırasında örnek canlı Basketball Reference sayfaları `403` döndürdü. Sentetik fixture ve izole veritabanı doğrulaması canlı kaynak HTML'iyle başarılı scrape yapıldığı anlamına gelmez; ilk UI denemesinde gerçek kaynak erişimi ayrıca kontrol edilmelidir.
