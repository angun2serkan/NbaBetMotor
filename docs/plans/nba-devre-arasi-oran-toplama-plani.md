# NBA devre arası oran toplama planı

Tarih 7 Kasım 2026

## Tasarım

NBA’in resmî verisiyle devreye girdiği doğrulanan maçın Bilyoner’de o anda açık olan bahis türleri, seçimleri, varsa sayı çizgileri ve oranları arşivlenir. İlk tercih, görünen veriyi yapılandırılmış olarak okumak. Ayrıştırma güvenilir sonuç vermezse maçın oran ekranını PNG olarak kaydetmek yeterli. İlk aşamada gerçek devre pilotuyla hangi ekranların ve alanların erişilebilir olduğu doğrulanır.

### Takvim ve devre teyidi

- Takipçi, resmî NBA takviminden yaklaşan ve devam eden maçları izler. Türkiye saatiyle 22.00’de başlayan maç da ertesi sabah 06.00’da başlayan maç da kendi başlangıcı ve canlı durumu üzerinden takibe girer. Ertelenen maçta güncel takvim esas alınır. Saatleri UTC sakla ve arşivde `Europe/Istanbul` ile göster.
- Canlı maçlar varken NBA skor tablosunu ayarlanabilir kısa aralıkla kontrol et. Devreyi NBA’in açık devre durumuyla veya doğrulanmış Q2 bitişi ve Q3 başlangıcının henüz görülmemesiyle teyit et. Tek başına Q2 `0:00` yeterli sinyal sayılmaz. Gecikmiş veya çelişkili kaynak durumunu ayrı işaretle.
- NBA maç kimliğini baştaki sıfırlarıyla metin olarak sakla. Mevcut NBA box-score parser’ı tamamlanmış maçları kabul ediyor. Canlı takip ayrı bir okuyucu kullanır. [Mevcut NBA parser’ı](../../src/NbaBetMotor.Infrastructure/Scraping/Nba/NbaPageParser.cs#L54), [NBA skorları](https://www.nba.com/games)

### Bilyoner ve eşzamanlı maçlar

- Devreden önce Bilyoner canlı bülteninde NBA ligi, iki takım ve başlangıç saatiyle eşleştirme yap. Takım adı varyantlarını küçük bir sözlükle çöz. Tek aday varsa etkinlik kimliğini veya adresini sakla ve çekimden önce maç başlığıyla teyit et. Birden fazla aday varsa durumu kaydet.
- Devre teyit edilir edilmez maç için kalıcı iş aç. NBA’i kontrol eden döngüyle tarayıcı işleri ayrı ilerlesin. İlk sürümde PostgreSQL üzerinden ayarlanabilir sayıda paralel slot kullan. Başlangıç değeri üç olabilir. Pilot gecikmesine göre ayarla. Aynı maç için iki sonuç yayımlanmasını tekil anahtar ve süreli iş sahipliği engeller. [İş sahiplenme örneği](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalCleanupJobGuards.cs#L524)
- Oran kapalıysa slotu serbest bırakıp kısa aralıkla yeniden sıraya al. Q3 başlayınca çekim penceresini kapat. Maç eşleşmediyse, Bilyoner maç açmadıysa veya devre boyunca oran sunmadıysa ayrı sonuçlar kaydet. Bir Bilyoner ekranının devrede kaydedildiğini NBA teyit zamanı ve gerçek çekim saatiyle denetlenebilir kıl. [Bilyoner canlı basketbol bülteni](https://www.bilyoner.com/canli-iddaa/basketbol)

### DB, backend ve UI

| Katman | İlk sürüm |
| --- | --- |
| PostgreSQL | Maç ve sağlayıcı başına tek devre kaydı. NBA maç kimliği, ev ve deplasman takımları, planlanan başlangıç, NBA devre teyidi ve skoru, Bilyoner etkinlik kimliği/adresi, çekim zamanı, sonuç ve hata nedeni. Bekleyen işler için deneme, yeniden deneme zamanı ve lease alanları. Canonical `GameId` eşleştiğinde bağlanır. |
| Oran ve PNG | Yapılandırılmış veride kaynak pazar, seçim, varsa çizgi, decimal oran ve çekim zamanı. Ekran görüntüsünde dosyanın saklama anahtarı ve çekim zamanı. Birden çok sekme gerekirse her görüntünün kapsamı ayrıca belirtilir. |
| .NET backend | Mevcut API projesine ayrı `BackgroundService`, canlı NBA okuyucusu, Bilyoner tarayıcı adaptörü, kalıcı iş akışı ve salt okunur arşiv API’si. İşlemler her paralel slotta ayrı DB scope’u kullanır. Üretimde API ve worker açık kalan, süreç kesilince yeniden başlatılan bir makinede çalışır. |
| React UI | Sol menüde **Devre Arası Arşivi**. Tarih ve sonuç filtresi, maç, devre skoru, teyit ve çekim saati, oran tablosu veya görüntü, varsa hata nedeni. Canonical maç bağlıysa mevcut maç detayına bağlantı. |

### Pilotun karara bağlayacağı konular

- Bilyoner’in gerçek NBA devresindeki erişimi, doğru maç sayfası, pazar sekmelerinin kapsamı ve oranlar kapalıyken görünen durum.
- NBA devre işaretinin nasıl değiştiği ve çekimin ilk başarılı ana kadar geçen süresi. Aynı anda devreye giren birden fazla maçla slot sayısı ve kaynak erişim sınırları ölçülür.
- İlk gece yapılandırılmış oran satırlarını Bilyoner’deki açık seçimlerle karşılaştır. Otomatik okuma aksadığında devre içinde alınmış PNG yedeğini ayrıca doğrula. Gecenin tamamında takip edilen, yakalanan, kısmi kalan ve kaçan maçlar sayılır. Arşivlenen kaynak devre dışına taştığında başarılı gösterilmez.

## Uygulama checklist’i

### A. Backend ve ilk worker

- [x] **1. Backend başlangıcını doğrula.** `server` klasöründen SDK’yı, repo araçlarını ve çözüm derlemesini kontrol et.

  ```sh
  dotnet --version
  dotnet tool restore
  dotnet build NbaBetMotor.sln
  ```

  Doğrulama 7 Kasım 2026. SDK `8.0.406`, `dotnet-ef` `9.0.21`. Mevcut paketlerle `dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false` komutu 0 uyarı ve 0 hatayla tamamlandı.

- [x] **2. İlk .NET worker’ı oluştur.** Mevcut API projesinde `server/src/NbaBetMotor.Api/Services/HalftimeObserverWorker.cs` dosyasını aç. İlk iskelet 15 saniyede bir log üretir. Bu aşamada NBA, Bilyoner veya yeni DB tablosu gerekmez.

  ```csharp
  namespace NbaBetMotor.Api.Services;

  public sealed class HalftimeObserverWorker(ILogger<HalftimeObserverWorker> logger) : BackgroundService
  {
      protected override async Task ExecuteAsync(CancellationToken stoppingToken)
      {
          using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
          do
          {
              logger.LogInformation("Halftime observer tick");
          } while (await timer.WaitForNextTickAsync(stoppingToken));
      }
  }
  ```

  Doğrulama 7 Kasım 2026. Worker ve API kaydı eklendikten sonra çözüm 0 uyarı ve 0 hatayla derlendi.

- [x] **3. Worker’ı ayarla aç ve smoke test yap.** API `Program.cs` dosyasında diğer hosted service kayıtlarının yanına ekle. Ayar yokken worker çalışmaz.

  ```csharp
  if (builder.Configuration.GetValue<bool>("Halftime:Enabled"))
  {
      builder.Services.AddHostedService<HalftimeObserverWorker>();
  }
  ```

  `server` klasöründe API’yi aç. Sağlık isteğini ikinci terminalde çalıştır. En az iki tick gör, `Ctrl+C` ile kapat, ayarı `false` verip yeniden aç ve tick üretilmediğini doğrula. Sağlık uç noktası için yerel PostgreSQL bağlantısı gerekir.

  ```sh
  Halftime__Enabled=true dotnet run --project src/NbaBetMotor.Api --launch-profile http
  curl -fsS http://localhost:5080/health/database
  Halftime__Enabled=false dotnet run --project src/NbaBetMotor.Api --launch-profile http
  ```

  Doğrulama 7 Kasım 2026. İzole PostgreSQL üzerinde iki ayarda da `/health/database` yanıtı `200 Healthy` döndü. Worker kapalıyken 0, açıkken 2 döngü logu görüldü. API her iki çalıştırmada da `SIGINT` ile düzgün kapandı.

### B. Tarayıcı ve kaynak pilotu

- [x] **4. Playwright ve Chromium’u kur.** `server/Directory.Packages.props` dosyasına `Microsoft.Playwright` `1.64.1` ekle. Infrastructure projesine sürümsüz `PackageReference` koy. Yerel ortamda `pwsh` bulunmadığı için verification projesine açık bir `--install-halftime-chromium` seçeneği ekle. Seçenek `Microsoft.Playwright.Program.Main(new[] { "install", "chromium" })` çıkış kodunu döndürsün. `--verify-halftime-chromium` ile headless Chromium’da bir test sayfası açıp başlığını oku. Linux sunucuda tarayıcı sistem bağımlılıklarını dağıtım sırasında kur. [Playwright tarayıcı kurulumu](https://playwright.dev/dotnet/docs/browsers#install-browsers)

  ```sh
  dotnet build NbaBetMotor.sln --disable-build-servers -m:1 -p:UseSharedCompilation=false
  dotnet run --no-build --project tests/NbaBetMotor.Scraping.Verification -- --install-halftime-chromium
  dotnet run --no-build --project tests/NbaBetMotor.Scraping.Verification -- --verify-halftime-chromium
  ```

  Doğrulama 7 Kasım 2026. Playwright `1.64.1` ve Chromium `156.0.8078.4` macOS arm64 üzerinde kuruldu. Headless tarayıcı test sayfasının başlığını okudu ve düzgün kapandı. `System.Text.Json` EF’in kullandığı `9.0.21` sürümünde eşitlendi. Çözüm 0 uyarı ve 0 hatayla derlendi, mevcut çevrimdışı doğrulamalar geçti.

- [ ] **5. Gerçek kaynakları bir NBA devresinde dene.** NBA takvimi ve canlı skorundan aynı maçın kimliğini, devre işaretini ve Q3 geçişini gözlemle. Bilyoner’de canlı basketbol bülteni, maç detayı, ilk açık oran anı, varsa pazar sekmeleri ve kilitli oran görünümünü kontrol et. Erişilebilen DOM alanlarını ve örnek PNG’yi kaydet. Üretim seçicilerini bu pilotun kanıtına göre belirle. [NBA skorları](https://www.nba.com/games), [Bilyoner canlı basketbol bülteni](https://www.bilyoner.com/canli-iddaa/basketbol)

### C. DB ve NBA devre takibi

- [ ] **6. EF kayıtlarını ekle.** Domain’e devre kaydı ve yapılandırılmış oran için entity ekle. Infrastructure’da entity mapping’lerini, `NbaDbContext` içinde `DbSet`’leri tanımla. Maç + sağlayıcı tekilliğini ve opsiyonel canonical `GameId` ilişkisini DB’de koru. UTC çekim alanlarını `timestamptz`, oranları decimal olarak sakla. Çizgi alanı bulunmadığında boş bırak. Yapılandırılmış pazar/seçim kaydında kaynak etiketlerini tut. Ekran görüntüsü için dosya anahtarı ve kapsamı kaydet.
- [ ] **7. Kuyruk alanlarını ve migration’ı ekle.** İlk sürümde devre kaydı aynı zamanda kalıcı işi temsil edebilir. Durum, `next_attempt_at`, `attempt_count`, `lease_owner`, `lease_expires_at`, artan lease sürümü ve son hata nedenini ekle. Hazır işlerin sorgusu için indeks oluştur. EF migration’ı incele, yalnızca yeni tabloları ve gerekli indeksleri içerdiğini doğrula. Önce bir test PostgreSQL bağlantısı seç ve migration’ı orada uygula.

  ```sh
  dotnet ef migrations add AddHalftimeCaptures --project src/NbaBetMotor.Infrastructure --output-dir DataAccess/Migrations
  dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure
  dotnet ef database update --project src/NbaBetMotor.Infrastructure
  ```

  Komutlar `server` klasöründen çalışır. Bağlantı `ConnectionStrings__NbaBetMotor` ile verilebilir. Migration ayrı bir dağıtım adımıdır. [Repo migration komutları](../../README.md#ef-core-ve-migration-kullanımı)

- [ ] **8. NBA canlı veri adaptörünü ekle.** NBA takvimi ve skor tablosu için süre sınırı olan bir istemci yaz. Maç kimliği, başlangıç saati, iki takım, skor, periyot, saat ve durum sinyalini tek modele dönüştür. Gerekirse pilotta doğrulanan NBA play-by-play kaynağıyla Q2 bitişi ve Q3 başlangıcını kontrol et. Geçici kaynak hatasını boş maç listesi olarak yorumlama. Canlı adaptörü tamamlanmış maç importundan ayrı kaydet.
- [ ] **9. Observer iskeletini gerçek döngüye çevir.** `TimeProvider`, `IServiceScopeFactory` ve `Halftime` ayarlarını kullan. Her tarama için yeni DI scope’u aç. Takvimi daha seyrek, canlı maç varken skor tablosunu başlangıçta 15 saniyede bir kontrol et. Bir maç hata verdiğinde öteki maçların izlenmesini sürdür. Zaman aşımı ve servis kapatma token’ını HTTP ve DB çağrılarına geçir.
- [ ] **10. Devre tetikleyicisini ve Q3 kapanışını yaz.** Planlanan, canlı, devre teyitli ve Q3 başlamış durumlarını ayır. İlk güvenilir devre gözlemiyle tekil işi oluştur ve skor, kaynak kanıtı ve teyit zamanını sabitle. Tekrarlanan skor verisi ikinci iş üretmesin. NBA Q3’ü gösterdiğinde açık çekim penceresini kapat. İlk gözlem Q3’te geldiyse arşivde kaçırıldı olarak göster.

### D. Bilyoner yakalama akışı

- [ ] **11. Bilyoner maç eşleştirmesini ekle.** Canlı basketbol bülteninde NBA ligi, iki takım ve başlangıç saatinden tek aday bul. Kaynak takım adı varyantları için açık bir eşleştirme sözlüğü kullan. Mümkünse maç adresini devreden önce hazırla. Detay açıldığında iki takımı doğrula. Belirsiz aday, maç bulunamadı ve erişim hatası ayrı görünür olsun.
- [ ] **12. Yapılandırılmış DOM okuyucusunu yaz.** Pilotun gösterdiği pazar gruplarından başlık, seçim, varsa handikap/toplam çizgisi ve decimal oranı oku. Gerekli sekmeleri aç ve içeriğin geldiğini doğrula. Askıya alınmış seçimleri açık oran sayma. Boş veya eksik sayfayı tamamlanmış sonuç olarak yayınlama. Kaynak etiketlerini ve çekim zamanını sakla.
- [ ] **13. Atomik claim ve finalize işlemlerini ekle.** PostgreSQL’de uygun işi kısa transaction ile `FOR UPDATE SKIP LOCKED` kullanarak sahiplen. Ağ ve tarayıcı işini transaction dışında yap. Tamamlarken işin güncel lease sahibini ve sürümünü kontrol et. Oranları ve sonuç durumunu tek transaction’da kaydet. [Repodaki claim örneği](../../src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/HistoricalCleanupJobGuards.cs#L524)
- [ ] **14. Çekim worker’ını kur.** Observer’dan ayrı bir `BackgroundService` kullan. İlk ayarda üç paralel iş slotu aç ve her iş için ayrı tarayıcı sayfası ile ayrı DI scope’u kullan. Tarayıcı başlangıcını ve kapanışını servis yaşam döngüsüne bağla. Slot sayısını ve Bilyoner istek hızını ayardan yönet. Tek bir yavaş maç başka maçın devre penceresini tüketmesin.
- [ ] **15. Retry, restart ve Q3 belirsizliğini yönet.** Bilyoner pazarları geçici olarak kapalıysa işi kısa gecikmeyle yeniden sıraya bırak ve slotu boşalt. Süresi dolan lease’i sonraki worker devralabilsin. NBA verisi bayatsa veya Q3 durumu doğrulanamıyorsa sonucu devrede çekilmiş olarak yayınlama. Q3 başladıktan sonra yeni çekim yapılmaz. Sonuçları `captured`, `partial`, `unmatched`, `odds_unavailable`, `missed` veya kaynak hatası gibi açıklayıcı kategorilere ayır.
- [ ] **16. PNG yedeğini ekle.** Yapılandırılmış okuma güvenilir sonuç vermediğinde doğrulanmış maçın görünen oran alanını PNG olarak çek. Gerekirse sekme veya görünür alan başına ayrı görüntü kaydet. Dosyayı kalıcı dizine geçici dosya ve atomik taşıma ile yaz. PNG hazır olduktan sonra dosya anahtarı, hash ve gerçek çekim zamanını güncel lease ile DB’ye bağla. [Repo dosya saklama deseni](../../src/NbaBetMotor.Infrastructure/Scraping/FileRawHtmlStore.cs#L18)

### E. Arşiv, doğrulama ve açılış

- [ ] **17. Salt okunur API’yi ekle.** `GET /api/halftime-captures` tarih ve duruma göre listeyi, `GET /api/halftime-captures/{captureId}` çekim detayını döndürsün. PNG içeriğini kayıt ve görüntü kimliği üzerinden ayrı GET ile sun. Fiziksel dosya yolunu API’ye verme. Liste uç noktası, oranı veya görüntüsü olmayan maçları da gösterir.
- [ ] **18. React arşivini ekle.** `ui/src/routes.js`, `api.js`, `App.jsx` ve `components/Sidebar.jsx` içine yeni ekranı bağla. `pages/HalftimeCapturesPage.jsx` içinde Türkiye tarih filtresi, sonuç durumu, skor, teyit ve çekim zamanı, oran tablosu veya PNG göster. Arşiv rotasında dahili `captureId` kullan. Resmî NBA maç kimliğinin başındaki sıfırları koru. Canonical `GameId` varsa mevcut maç detayına bağlantı göster.
- [ ] **19. Çevrimdışı, PostgreSQL ve UI testlerini çalıştır.** Q2 `0:00` ama bitmemiş, gerçek devre, Q3, tekrar gelen devre, eşzamanlı iki maç, lease kaybı, Bilyoner pazar kilidi, eksik DOM, PNG yedeği ve gecenin iki tarafındaki Türkiye saatlerini fixture’larla sınamaya al. PostgreSQL’de iki worker’ın aynı işi sahiplenemediğini ve kesinti sonrası devralmayı doğrula. UI’da oran, PNG ve hata durumlarını dene.

  Backend kontrollerini `server` klasöründen çalıştır.

  ```sh
  dotnet build NbaBetMotor.sln
  dotnet run --project tests/NbaBetMotor.Scraping.Verification
  python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
  ```

  UI kontrollerini `ui` klasöründen çalıştır.

  ```sh
  npm ci
  npm test
  npm run build
  npm run dev
  ```

  Geliştirmede API `http://localhost:5080`, UI `http://127.0.0.1:5173`. Vite, `/api` ve `/health` isteklerini API’ye yönlendirir. [Backend doğrulama komutları](../../README.md), [UI komutları](../../../ui/README.md)

- [ ] **20. Canlı gece pilotunu çalıştır.** Önce tek maçta, ardından aynı gece örtüşen maçlarda NBA devre teyidinden ilk kayda kadar süreyi ve pazar kapsamını ölç. Hangi maçın neden kaçtığını arşivden ve logdan kontrol et. Yapılandırılmış satırları Bilyoner ekranıyla karşılaştır. Gecenin maç sayısını başarı, kısmi başarı ve kaçan sonuçlarla kapat. Tarayıcı eşzamanlılık ayarını bu ölçüme göre güncelle.
- [ ] **21. Sürekli çalışmayı aç.** Hedef PostgreSQL’e migration’ı uygula, Chromium ve kalıcı ekran görüntüsü dizinini hazırla. API’yi uykuya geçmeyen ve kesintide yeniden başlatan bir ortamda çalıştır. `Halftime__Enabled=true` ayarını yalnız bu hostta aç. Servis açılışı, DB sağlığı, son NBA kontrolü ve son başarılı çekimi gözle. UI kapalıyken takip sürmeli.

