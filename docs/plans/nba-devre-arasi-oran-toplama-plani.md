# NBA devre arası oran toplama planı

Tarih 7 Kasım 2026

## Tasarım

Bilyoner oranları **manuel**, NBA ilk yarı istatistikleri **otomatik** toplanır. Gece girilen oranlar, devrede görülen NBA istatistikleri ve maç sonu box-score aynı maça bağlanan ayrı kayıtlardır. Amaç, ileride tahmin anında gerçekten mevcut olan verilerle model kurmak ve tahminleri maçın geri kalanıyla karşılaştırmaktır.

### Manuel oran girişi

- **Devre Arası** ekranı geceyi Türkiye saatiyle seçilen gün 12.00 ile ertesi gün 12.00 arasında listeler. Maç seçildiğinde takım adları, başlangıç saati ve varsa NBA devre skoru görünür. Maç NBA.com bağlantısı veya bağlantıdaki 10 haneli kimlikle eklenir. Ev sahibi ve deplasman NBA takım listelerinden seçilir, başlangıç saati TSİ girilir. D bölümünün ilk sürümünde worker bu kayıtlı maçları izler.
- **Toplam Sayı Alt/Üst (Uzt. Dahil)** satırında sayı çizgisi ile Alt ve Üst oranları girilir. Örneğin 171,5 için Alt 1,62 ve Üst 1,46. **Handikaplı Maç Sonucu (Uzt. Dahil)** satırında handikap büyüklüğü ve tarafı girilir. İki oran, takım adını gösteren ev sahibi ve deplasman sütunlarına yazılır. Ev sahibine uygulanan 0,5 ile deplasmana uygulanan 0,5 ayrı satırlardır. İki market de uzatma dahil tam maç içindir. Birden fazla çizgi girilebilir ve kapalı seçim boş bırakılabilir.
- Bilyoner’de oranın görüldüğü saat ile sisteme kaydedildiği saat ayrı tutulur. Kullanıcı devrede gördüğü oranı daha sonra girebilir. Farklı zamanlarda görülen oranlar ayrı gözlemler olarak saklanır. Oran kaydı `Bilyoner · Manuel` olarak görünür.
- Gece listesinden manuel maç bilgileri, kayıt geçmişinden oran satırları düzenlenebilir. Oran düzeltildiğinde sisteme ulaştığı saat güncellenir. Manuel maç silinmeden önce bağlı oran kayıtlarının sayısı gösterilir ve onay istenir. Maç ve bağlı manuel oranlar birlikte silinir. NBA devre gözlemi olan maçların kimliği ve maç bilgileri korunur.
- Devre Arası ekranındaki tek ayar her gece otomatik toplamayı yönetir. Backend NBA.com fikstürünü Türkiye saatiyle geceye göre içeri alır. Chrome eklentisi uygun maçları Bilyoner’de NBA ligi ve iki takım adına göre eşler. Devrede Alt/Üst ve Handikap oranlarını okur. Yerel API yalnızca NBA’in doğruladığı aralıktaki gözlemleri kaydeder. Ekran fikstür eşitlemesini, son Chrome temasını, maç durumlarını ve otomatik oran satırlarını gösterir. [Tarayıcı takibi](../../tools/BilyonerBrowserPilot/README.md)

### NBA canlı ilk yarı kaydı

- Worker, manuel kayıtlı maçları başlangıç saatine göre izler. İlk deneme için başlangıçtan 25 dakika sonra durum kontrolü başlar. Maç normal akışındayken 30–60 saniyede bir, ikinci çeyreğin son iki oyun dakikasında 10–15 saniyede bir kontrol hedeflenir. Bu değerler ayarlanabilir. NBA durumu gecikme gösteriyorsa takip sürer. Maçlar gün değişiminden bağımsız ve ayrı ayrı izlenir.
- Kayıtlı NBA kimliği ve takımlar eşleşince `HALF` durumu ya da üçüncü çeyrek başlamadan görülen `Q2 END` ile devre teyit edilir. NBA.com Box Score sayfasından devre skoru ve yalnız ilk yarının takım ve oyuncu istatistikleri kaydedilir. Okuma sırasında üçüncü çeyrek başlarsa canlı devre kaydı oluşturulmaz. [NBA canlı box-score örneği](https://www.nba.com/game/den-vs-ind-0022600189/box-score)
- Pilot .NET worker’ın pencereli Chrome ile canlı çeyrek durumunu okuyabildiğini gösterdi. D.11 için gerçek devrede ilk yarı istatistik tablosu, skor eşleşmesi ve Q3 geçişi doğrulanacak. Kaynak bazı alanları vermiyorsa gözlem kısmi olarak kaydedilir. Kaçırılan devre ve kaynak hatası ayrı durumlar olarak tutulur.
- NBA maç kimliğini baştaki sıfırlarıyla metin olarak sakla. Resmî NBA kimliğiyle maç ve devre verisini eşleştir. Mevcut `GameId`, kanonik maç eşleştiğinde bağlanır. Saatler UTC saklanır ve ekranda `Europe/Istanbul` ile gösterilir.
- Önerilen arayüz mevcut **Devre Arası** ekranıdır. Gece listesinde **NBA ilk yarı** durumu ile manuel oran kaydı sayısı ayrı görünür. Maç seçildiğinde açılır ilk yarı box-score bölümünde devre skoru, takım ve oyuncu istatistikleri ile gözlem saati gösterilir. Kaynak hatasında manuel oran formu kullanılabilir.
- **NBA takip geçmişi**, maç bazında deneme sayısını, saatini, adımını ve hatayı gösterir. Başarılı bir yeniden deneme önceki hatayı geçmişten silmez. Kaynak erişimi, maç eşleşmesi, devre teyidi, box-score ve veritabanına yazma ayrı adımlar olarak izlenir. Veritabanına yazılamadığında API içerik dizini altındaki `data/logs/halftime-worker.jsonl` kullanılır.

### Model için veri sınırı

- İlk yarı gözleminde skor, maç ve oyuncu kimlikleri, dakika, faul, sayı, ribaund, asist, top kaybı ve şut deneme/isabet adetleri saklanır. NBA.com’da o anda görünüyorsa ilk beş, kadro ve oyuncunun uygunluk durumu da kayda girer. Devrede oynamamış uygun oyuncular kadroda kalır. Kaynağın bildirmediği veri bilinmiyor olarak tutulur.
- NBA devre teyidi, istatistiğin okunma ve kayıt zamanı ile üçüncü çeyrek sınırı ayrı kaydedilir. Modelin tahmin anı devre teyidinden sonra ve Q3 başlamadan önce seçilir. Eğitim ve canlı tahmin aynı zaman kuralını kullanır. Tahmin anına kadar erişilebilir olan veri girdiye girer. Kullanılan oyuncu kartları maç öncesindeki geçmişten gelir. Maç sonu oyuncu katılımı ve sonradan yapılan istatistik düzeltmeleri final kaydında kalır.
- Maç sonu box-score, gerçekleşen sonucu sağlar. İlk hedefler oyuncunun ikinci yarı süresi, şut deneme/isabet adetleri ve takımların Q3+Q4 sayılarıdır. Uzatma, hedefe ancak ilgili kapsam bunu gerektiriyorsa dahil edilir. Q3+Q4 detayları kaynakta yoksa ilgili hedef eksik olarak işaretlenir.
- Geçmiş maçların final Q1+Q2 verisinden üretilen ilk yarı, geriye dönük örnek olarak kaynak etiketiyle saklanır. Gerçek devre gözlemleri canlı koşulları yeniden oynatmak ve ölçmek için ayrı seçilebilir. Eğitim ve değerlendirme tarih sırasıyla bölünür. [Oyuncu kartları ve devre arası modelleme planı](oyuncu-kartlari-ve-devre-arasi-modelleme-plani.md)
- Manuel Bilyoner oranları tahminin ilgili çizgi ve fiyatla karşılaştırılmasını sağlar. Geriye dönük değerlendirme için oranın görüldüğü zaman, canlı model girdisi olarak kullanılacaksa sisteme gerçekten ulaştığı zaman esas alınır. Oran girilmeyen maçlar istatistik temelli model için kullanılabilir.

### Maç sonu box-score

Final box-score çekimi her maç için kaynakta bulunan tam maç kapsamıyla çalışır. Sonradan kesinleşen ilk yarı ve ikinci yarı bilgileri mevcut maç sonu tablolarına yazılır. Gece kaydedilen NBA devre gözlemi ayrı saklanır. Böylece devrede bilinen veri ve sonradan düzeltilen sayı veya oyuncu istatistikleri karşılaştırılabilir. Devrede yakalanamamış bir ilk yarı sonradan hesaplanırsa kaynağı ve zamanı ayrı gösterilir. [Mevcut NBA final ayrıştırıcısı](../../src/NbaBetMotor.Infrastructure/Scraping/Nba/NbaPageParser.cs#L46) · [Mevcut NBA final veri kapsamı](../../src/NbaBetMotor.Application/Scraping/Nba/NbaBatchBuilder.cs#L38)

### Worker kodunun temizliği

Gerçek takip döngüsü devreye alındığında iskeletteki deneme logunu kaldır. NBA okuyucusu doğrulandıktan sonra pilotta eklenen ayarları, Playwright bağımlılığını, `System.Text.Json` sürüm uyumunu ve Chromium kurulum ve doğrulama komutlarını kullanım yerlerine göre gözden geçir. Yalnızca artık kullanılmayan parçaları ve geçici deneme araçlarını kaldır. Pilot sonuçlarını plan kaydında koru. Canlıya geçmeden çözümü derle ve NBA devre takibi ile manuel oran kaydını tekrar doğrula.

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

Bu bölüm önceki erişim ve otomatik okuma denemelerinin kaydıdır. Güncel kapsam C bölümünde başlar.

- [x] **4. Playwright ve Chromium’u kur.** `server/Directory.Packages.props` dosyasına `Microsoft.Playwright` `1.64.1` ekle. Infrastructure projesine sürümsüz `PackageReference` koy. Yerel ortamda `pwsh` bulunmadığı için verification projesine açık bir `--install-halftime-chromium` seçeneği ekle. Seçenek `Microsoft.Playwright.Program.Main(new[] { "install", "chromium" })` çıkış kodunu döndürsün. `--verify-halftime-chromium` ile headless Chromium’da bir test sayfası açıp başlığını oku. Linux sunucuda tarayıcı sistem bağımlılıklarını dağıtım sırasında kur. [Playwright tarayıcı kurulumu](https://playwright.dev/dotnet/docs/browsers#install-browsers)

  ```sh
  dotnet build NbaBetMotor.sln --disable-build-servers -m:1 -p:UseSharedCompilation=false
  dotnet run --no-build --project tests/NbaBetMotor.Scraping.Verification -- --install-halftime-chromium
  dotnet run --no-build --project tests/NbaBetMotor.Scraping.Verification -- --verify-halftime-chromium
  ```

  Doğrulama 7 Kasım 2026. Playwright `1.64.1` ve Chromium `156.0.8078.4` macOS arm64 üzerinde kuruldu. Headless tarayıcı test sayfasının başlığını okudu ve düzgün kapandı. `System.Text.Json` EF’in kullandığı `9.0.21` sürümünde eşitlendi. Çözüm 0 uyarı ve 0 hatayla derlendi, mevcut çevrimdışı doğrulamalar geçti.

- [x] **5. Gerçek kaynakları bir NBA devresinde dene.** NBA takvimi ve canlı skorundan aynı maçın kimliğini, devre işaretini ve Q3 geçişini gözlemle. Bilyoner’de canlı basketbol bülteni, maç detayı, ilk açık oran anı, varsa pazar sekmeleri ve kilitli oran görünümünü kontrol et. Erişilebilen DOM alanlarını kaydet. Oranlar görünürken otomatik okuma eksik kalırsa PNG yedeğini al. Üretim seçicilerini bu pilotun kanıtına göre belirle. [NBA skorları](https://www.nba.com/games), [Bilyoner canlı basketbol bülteni](https://www.bilyoner.com/canli-iddaa/basketbol)

  Ön kontrol 7 Kasım 2026, 16.24 TSİ. Bu makinedeki .NET Playwright Chromium, NBA fikstürü ve maç akışında HTTP `403` aldı. Bilyoner canlı basketbol bülteni HTTP `400` ve uygulama kodu `40319` döndürdü. Codex’in tarayıcısında iki sayfa da açıldı. NBA dışı canlı bir basketbol maçının detayında DOM’dan 7 market, 14 açık ve 2 kapalı seçim okundu. `.market-box__header` marketi, `.odd__name` ve `.odd__value` seçimi ve oranı, `.odd--closed` ve `—` kapalı seçimi gösterdi. Sayı çizgisi ayrı okundu. Bu prova, NBA devresinde aynı maçı eşleştirme ve .NET worker erişimi için ayrı doğrulama gerektiriyor. [Bilyoner prova maçı](https://www.bilyoner.com/mac-karti/basketbol/3271286/oranlar/1)

  İlk pilot adayı Denver–Indiana, NBA maç kimliği `0022600189`. Resmî fikstürde 8 Kasım 01.00 TSİ başlangıcı var. [NBA maç akışı](https://www.nba.com/game/den-vs-ind-0022600189/play-by-play)

  Canlı devre 8 Kasım 2026, TSİ. NBA.com `Q2 END` olayını 02.13.14,169’da gösterdi. Devre skoru Denver 64–41 Indiana. NBA başlığı 02.13.56’da `HALF` oldu. Bilyoner’de NBA ligindeki Indiana–Denver satırı `3276089` numaralı maç detayına açıldı. 02.13.16,503’te Bilyoner saati `2ÇS'` gösterirken **Tümü** görünümündeki 10 marketten 45 açık seçim DOM üzerinden okundu. Devre teyidi ile okuma arasındaki fark bu denemede 2,334 saniyeydi. [NBA maç akışı](https://www.nba.com/game/den-vs-ind-0022600189/play-by-play) · [Bilyoner maç detayı](https://www.bilyoner.com/mac-karti/basketbol/3276089/oranlar/1)

  NBA.com 02.27.25’te hâlâ `HALF`, 02.29.25’te `Q3 12:00` gösterdi. Üçüncü çeyreğe geçiş ve çekimin devre penceresi içinde kaldığı doğrulandı. [NBA skor kartı](https://www.nba.com/game/den-vs-ind-0022600189/box-score)

  Örnekler arasında uzatma dahil toplam sayıda 218,5 Alt `1,70`, 218,5 Üst `1,39` ve uzatma dahil handikapta 20,5 çizgisi için HMS 1 `1,69` vardı. Tümü, Bana Özel, MS, Alt/Üst ve Periyot sekmeleri görünüyordu. İlk çeyrekte aynı maçta `—` ile kapalı seçimler görüldü. Devre okuması yapılandırılmış veri üretti.

  Erişim farkı devrede tekrarlandı. Yerel .NET Playwright 02.13.46’da NBA.com’da HTTP `403`, Bilyoner’de HTTP `400` ve uygulama kodu `40319` aldı. Canlı eşleştirme ve otomatik DOM okuması Codex’in tarayıcısında doğrulandı. Worker’ın kullanacağı ortamda kaynak erişimi ayrı doğrulama gerektiriyor.

  Worker erişim kontrolü 8 Kasım 2026. Aynı iki URL, yerel .NET Playwright ile paket Chromium ve kurulu Google Chrome üzerinden ayrı ayrı, girişsiz headless oturumlarda denendi. İki tarayıcıda da NBA.com `403`, Bilyoner `400/40319` döndürdü. Kesin ret nedeni belirlenemedi. Worker’ı çalıştıracağımız ortamda NBA maç durumunun ve Bilyoner’in dolu canlı bülteninin okunabildiği ayrı bir erişim testi gerekli.

  Yerel Chrome karşılaştırması 8 Kasım 2026. Normal Chrome’da NBA.com canlı maç akışı girişsiz açıldı. Bilyoner canlı bülteni mevcut oturumla açıldı ve aynı NBA maçı listelendi. Bilyoner’in gizli penceredeki erişimi bu denemede doğrulanamadı. .NET Playwright tekrarında iki tarayıcı da aynı `403` ve `400/40319` yanıtlarını verdi.

  Pencereli worker denemesi 8 Kasım 2026. .NET Playwright, ayrı ve girişsiz Chrome oturumunda NBA.com maç akışını HTTP `200` ile açtı ve canlı `Q3 4:45` durumunu okudu. Bilyoner ana sayfası açıldı ancak canlı bülten hem doğrudan hem ana sayfadan sonra HTTP `200` içinde `40319` döndürdü ve maç satırı yüklenmedi. Pencereli Chrome NBA için çalışan bir aday. Bilyoner’i ayrı Chrome profiliyle normal oturumda, ardından aynı profili kullanan worker’da sınamak gerekiyor.

  Ayrı profil giriş denemesi 8 Kasım 2026. Bilyoner’in resmî giriş formu pencereli Playwright profilinde açıldı. Form, Cloudflare insan doğrulaması tamamlanana kadar giriş düğmesini devre dışı bıraktı. Doğrulama bekleme süresi dolduğu için oturum açılmış profilde canlı bülten okuması bekliyor.

  Normal Chrome profil aktarımı 8 Kasım 2026. Kullanıcı, ayrı veri diziniyle normal Google Chrome’da Bilyoner’e giriş yaptığını doğruladı ve test Chrome’unu kapattı. .NET Playwright aynı dizini açtığında ilk canlı bülten yanıtı HTTP `200` geldi ancak maç satırı yüklenmedi. Tekrarda bülten `400/40319`, ana sayfa da HTTP `400` döndürdü. Worker oturumun etkinliğini doğrulayamadı ve canlı oran okuyamadı. Test profili kaldırıldı. Bilyoner’in desteklediği otomatik, salt okunur erişim yolu hâlâ açık konu.

### C. Manuel oran girişi

- [x] **6. Saklama modelini ekle.** Maç, NBA devre gözlemi ve manuel Bilyoner gözlemlerini ayrı tablolarda tut. NBA kimliğinin baştaki sıfırlarını koru. Varsa mevcut `GameId` ile bağla. NBA gözlemi için devre teyidi, okuma ve kayıt zamanı, skor ve istatistik alanını ayır. Oyuncu istatistik sözleşmesi ve canlı kaydın doldurulması D bölümündedir. Oran satırlarında iki marketin çizgilerini ve decimal fiyatlarını sakla. Handikapta çizginin tarafını ve her oranın hangi takıma ait olduğunu kaydet.
- [x] **7. EF migration’ını hazırla.** Test PostgreSQL üzerinde yeni kayıtları ve mevcut maçlarla ilişkiyi doğrula.

  ```sh
  dotnet ef migrations add AddHalftimeObservations --project src/NbaBetMotor.Infrastructure --output-dir DataAccess/Migrations
  dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure
  dotnet ef database update --project src/NbaBetMotor.Infrastructure
  ```

  Komutlar `server` klasöründen çalışır. Bağlantı `ConnectionStrings__NbaBetMotor` ile verilebilir. [Repo migration komutları](../../README.md#ef-core-ve-migration-kullanımı)

  Doğrulama 8 Kasım 2026. `20261108160936_AddHalftimeObservations` izole PostgreSQL 18’de uygulandı. Mevcut maç kaydı korundu ve EF bekleyen model değişikliği bulmadı. Aynı gün çalışan yerel uygulamada genel sağlık kontrolü başarılıyken devre arası maç listesi `503` döndü. Yerel veritabanında eksik olan tek migration buydu. Uygulandıktan sonra maç listesi, Philadelphia–Chicago maçının eklenmesi ve kayıtlı oranların okunması yerel arayüz üzerinden doğrulandı.

- [x] **8. Manuel kayıt API’sini ekle.** Geceye göre maç listele, resmî NBA kimliğiyle maç ekle, kayıtlı oranları döndür ve iki marketin satırlarını bir işlemde kaydet. Aynı gönderim tekrarlandığında çift kayıt oluşturma. Farklı zamanlarda görülen oranları ayrı sakla. Görülme saati, kaydetme saati ve kaynak ayrı görünsün. Manuel maç ve oran kayıtları için düzenleme ve silme işlemlerini destekle.
- [x] **9. Devre Arası ekranını ekle.** Sol menüden gece maçlarına ulaş ve gerekiyorsa NBA.com maç bağlantısıyla maç ekle. Seçilen maçta devre skorunu ve iki marketin hızlı giriş tablolarını göster. Satır eklemeyi, `1,85` ve `1.85` girişini ve klavyeyle dolaşmayı destekle. Maç ve kayıtlı oran düzenleme formlarını mevcut değerlerle aç, silmeden önce onay iste.
- [x] **10. Manuel akışı doğrula.** NBA gözlemi bulunan ve bulunmayan iki maçta oran gir. Türkiye saatiyle gece yarısını, birden fazla çizgiyi, aynı handikap büyüklüğünün iki ayrı tarafta olmasını, kapalı seçimi, sonradan girişi ve kaydetme hatasında form değerlerinin korunmasını sına.

  Doğrulama 8 Kasım 2026. İzole PostgreSQL ve gerçek HTTP ile gece yarısı ve öğlen sınırı, NBA gözlemli ve gözlemsiz maçlar, kanonik kimlik bağlantısı, eşzamanlı tekrar, ayrı gözlemler ve hatalı satırda kısmi yazım olmaması doğrulandı. Chromium’da NBA.com bağlantısıyla maç ekleme, iki markette çoklu satır, Tab ile gezinme, geçici API hatasında formu koruma ve sayfa yenilendiğinde kaydı okuma geçti. Backend çevrimdışı doğrulamaları, 187 UI testi ve UI derlemesi geçti.

  Düzenleme ve silme doğrulamasında maç kimliği düzeltilince bağlı oranların korunduğu, takımlar yer değiştirince handikapın doğru takımla kaldığı ve güncelliğini yitirmiş kayıtların değiştirilemediği görüldü. İzole PostgreSQL ve Chromium testleri, NBA gözleminin korunmasını ve onaylanan silme işlemlerini doğruladı.

### D. NBA ilk yarı worker’ı

- [x] **11. Devre istatistiklerinin canlı erişimini doğrula.** Hedef ortamda gerçek bir NBA devresinde aynı maçın `HALF` veya `Q2 END` sinyalini ve temel Box Score alanlarını oku. Takım sayılarını devre skoruyla karşılaştır, görünür kadro kapsamını belirle ve Q3 geçişini gözle.

  Ön kontrol 8 Kasım 2026. Girişsiz, pencereli Chrome ile NBA.com üzerinden tamamlanmış Denver–Indiana ve başlamamış Philadelphia–Chicago maçları doğru durumlarla okundu. 9 Kasım pilotunda Philadelphia–Chicago, Lakers–Detroit ve Boston–Milwaukee devreleri canlı kaydedildi. Üçünde de devre skoru, takım istatistiğindeki sayı ve oyuncu sayıları toplamı eşleşti. İki takımda da toplam oyuncu süresi 120 dakikaydı.
- [x] **12. Canlı NBA adaptörünü ekle.** Kayıtlı NBA maç kimliğiyle canlı durum ve Box Score oku. Tamamlanmış maç importundan ayrı işle. Maç kimliği, skor, temel istatistikler, kaynak ve UTC gözlem zamanı kayda girsin.
- [x] **13. Observer iskeletini gerçek takip döngüsüne çevir.** Manuel maç listesini başlangıç saatine göre izle. Yeni eklenen veya saati düzeltilen maçları sonraki döngüye al. Kontrol aralığını maç durumuna göre ayarla ve iskeletteki deneme logunu kaldır. Bir maçtaki erişim hatası diğer maçların takibini kesmesin.
- [x] **14. Devreyi kaydet ve Q3 sınırını uygula.** Teyit ve istatistiğin okunma saatini ayrı kaydet. Yazmadan önce maç kaydının değişmediğini kontrol et. Tekrarlanan NBA yanıtları aynı gözlemi iki kez oluşturmasın. Kaynak eksikse kısmi olarak, Q3 başladığında devre gözlemi yoksa kaçırılmış olarak göster.
- [x] **15. NBA devre verisini ekranda göster.** Mevcut Devre Arası ekranında manuel oran durumu ve NBA gözlemi ayrı görünsün. Seçilen maçın açılır box-score bölümünde devre skoru, takım ve oyuncu tablosu ile gözlem zamanı gösterilsin.

  Doğrulama 8 Kasım 2026. İzole PostgreSQL, gerçek worker ve taklit NBA kaynağı ile başarısız deneme sonrası başarılı kayıt, hata geçmişi, kısmi devre, Q3 sınırı ve gece yarısı geçişi doğrulandı. Chromium, geçici kaynak hatası ve otomatik yenilemede manuel oran taslağının korunduğunu gösterdi. `20261108183059_AddHalftimeTracking` yerel veritabanına uygulandı.

  İlk gece pilotu 8–9 Kasım 2026. Kayıtlı yedi maçtan üçünde tam ilk yarı verisi alındı. Utah–Minnesota, Brooklyn–Dallas, New Orleans–Clippers ve Miami–Sacramento maçlarında Chrome gezinme hatalarından sonra ilk başarılı okuma ikinci yarıya denk geldi. macOS güç günlüğü 03.00.06 TSİ’de kapak uykusu ve ardından yaklaşık 15 dakikada bir kısa bakım uyanışı gösteriyor. Maçların deneme zamanları bu uyanışlarla örtüşüyor. Sonraki uçtan uca pilotta worker kesintisiz uyanık bir ortamda çalıştırılacak. E.20 açık.

### E. Maç sonu entegrasyonu ve doğrulama

- [ ] **16. Maç kimliği bağlantısını doğrula.** Canlı fikstürdeki maçın daha sonra gelen final box-score ile tek kanonik maça bağlandığını göster. NBA ve diğer kaynak kimlikleri çakıştığında belirsiz kayıtları incelemeye ayır.
- [ ] **17. Tam maç importunu devre kaydı olan maçta çalıştır.** Final verisi kendi tablolarına yazılsın. Canlı devre gözlemi ve manuel oranlar aynı maçtan erişilebilir kalsın. Tekrar importu ve final istatistik düzeltmesini sına.
- [ ] **18. Model örneği sözleşmesini doğrula.** Aynı maçta devre anına kadar erişilebilir girdileri Q3+Q4 gerçekleşen hedefleriyle birleştir. Geriye dönük hesaplanan ilk yarının kaynağını ayrı göster. Eksik hedefleri işaretle ve tarih sıralı değerlendirme bölmesini tanımla.
- [ ] **19. Backend, UI ve model veri sınırını test et.** Eşzamanlı iki devreyi, kaynak hatasını, manuel kayıt ve final importunu, Q3 sınırını ve gece yarısını sına. İkinci yarıda oyuna giren bir oyuncunun maç sonu katılımının canlı girdiye eklenmediğini ve geç girilen oranın geçmiş canlı tahmine katılmadığını kontrol et. [Backend doğrulama komutları](../../README.md) · [UI doğrulama komutları](../../../ui/README.md)
- [ ] **20. Gece pilotunu doğrula.** Worker’ı kesintisiz uyanık bir ortamda çalıştır ve birden fazla gerçek NBA maçında ilk yarı gözlemini doğrula. Chrome pilotunda gerçek NBA devresinde iki marketi ekrandaki değerlerle karşılaştır. Eşzamanlı maçları ve oturum kesilince eksik kaydın doğru işaretlenmesini sına. Ertesi gün tam box-score çekip aynı maç için bir örnek devre girdisi ile gerçekleşen hedefi yan yana doğrula.

  9–10 Kasım gecesi için resmî fikstürdeki sekiz maç arayüze geldi. İlk maçlar 10 Kasım 03.00 TSİ’de başlıyor. Mac’in kapağı açık, Chrome ve yerel API çalışır durumda kalmalı. Sabah her maçta **Bilyoner · Otomatik** bölümünü açıp iki marketi, çizgileri ve gözlem saatini ayrı doğrula. Bir gözlemin kaydedilmesi iki marketin de okunduğunu göstermez. [Resmî NBA fikstürü](https://www.nba.com/games?date=2026-11-09)

  Hazırlık doğrulaması 9 Kasım 2026. İzole Chromium iki maç detayını ayrı sekmelerde açtı, e-basketbol eşleşmesini eledi ve iki maçtan gönderim yaptı. İzole PostgreSQL testinde NBA teyidini bekleme, yanlış takım ve Q3 reddi, tekrar gönderimde tek kayıt ve maç başına sayaç doğrulandı. Yerel pilot migration’ı uygulandı. Chrome eklentisi yerel API’den iki fikstürü getirdi ve kullanıcı panelde izlemenin açık olduğunu doğruladı.

  Otomatik takibe geçişte arayüzden açma ve kapama, tüm gece fikstürü ve maç bazında son tarayıcı durumu eklendi. İzole Chromium dört eşzamanlı maçın ayrı sekmelerde işlendiğini doğruladı. İzole PostgreSQL’de yeniden başlatma sonrası ayar korundu, resmî fikstür aktarımı ve maç saati düzeltmesi geçti. Yerel `AddBilyonerAutomation` migration’ı uygulandı, Chrome eklentisi 0.3.0’a yenilendi ve ekrandan otomatik toplama açıldı. Chrome sekiz maçın her biri için başlangıç bekleme durumunu bildirdi. Canlı NBA devresinde iki marketin kapsamı ve oran satırları kontrol edilecek.
- [ ] **21. Worker pilotundan kalan kodu temizle.** Aktif NBA okuyucusunun kullandığı dosya, ayar, paket ve doğrulama komutlarını belirle. Kullanımı kalmayan parçaları kaldır. Temizlikten sonra derleme, devre takibi ve manuel oran kaydını doğrula.
- [ ] **22. NBA worker’ını sürekli çalıştır.** Test edilen ortamda `Halftime__Enabled=true` ayarını aç. UI kapalıyken canlı NBA takibini ve yeniden başlatma sonrası toparlanmayı doğrula.
