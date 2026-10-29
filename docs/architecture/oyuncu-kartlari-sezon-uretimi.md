# Sabit sezon kartlarının üretimi

Tarih: 28 Ekim 2026. Geliştirme planındaki 5. adımın uygulama mantığıdır. Hesap formülleri [saf hesaplama](oyuncu-kartlari-saf-hesaplama.md), tablolar ve değişmezlik kuralları [veritabanı](oyuncu-kartlari-veritabani.md) belgesindedir.

29 Ekim ek teslimi: bu hesaplayıcı artık **Sabit sezon kartları** UI'ından da yönetilir. Önceki sezon kartına bağımlı olmayan ilk kurulum, kalıcı annual iş kuyruğu, API ve atomik iş/yayın kaydı [ilk kurulum ve sezon yönetimi](oyuncu-kartlari-ilk-kurulum-ve-sezon-yonetimi.md) belgesindedir. Aşağıdaki CLI ve 5. adım sonuçları tarihsel teslim kaydıdır.

## 1. Üretilen şey

Her oyuncu için tamamlanmış tek bir sezonun `SeasonCardResult` sonucu üretilir. H1=Q1+Q2, H2=Q3+Q4; süre, temel üretim, FT/2P/3P hacimleri, ham isabet oranları, katılım ve gözlenen takım dönemleri korunur. Toplamlar ve maç başı değerler ayrı taşınır. Kartta önceki sezonun sayımları, yaş, 36 dakika başı değerler veya uzatma yoktur. Yıllık ham yüzdelere günlük kartın 20 denemelik prior'ı uygulanmaz.

`ready`, `no_played_games`, `no_history` ve `no_usable_history` geçerli hesap sonuçlarıdır. `no_usable_history`, oyuncunun gözlenen bütün maçları review politikasıyla dışlandığı için kullanılabilir gözlem kalmadığını belirtir; hiç geçmiş gözlenmemesi anlamındaki `no_history` ile aynı değildir. Bu durumlar hata diye atılmaz ve sıfır yetenek anlamına gelmez. Bilinmeyen sayımlar null ve alan bazlı destek sayılarıyla taşınır. Oyuncunun takasla birden fazla takımda görünmesi aynı canonical oyuncunun sezon kartını parçalamaz.

Yeni yayımlanan annual kartlar `season-card-v3` profilini kullanır. Temel H1/H2 formülleri korunur; v2 review dışlama/kapsam bilgisini, v3 ise aynı tarihli farklı roster gözlemlerinin yıllık toplamda desteklenmesini sürümler. Önceden üretilmiş v1/v2 kayıtları değişmez; kimlikleriyle okunabilir, desteklenen annual referansı/karşılaştırması olarak kabul edilir. Eski payload'da `Coverage` alanı bulunmayabilir; bu durumda dışlama veya tam kapsam bilgisi varmış gibi türetilmez.

Gerçek ilk denemede Mo Bamba ve Davon Reed'in 9 Şubat 2023'te iki maçta inactive roster kaydı bulunması, yıllık hesapta gereksiz aynı-tarih reddine yol açtı. Annual toplamlar ve paydalar bütün bu gözlemleri kullanabilir; gün içi sıra gerektirmez. V3 bu durumu kabul eder, eşit tarihli kimlikleri yalnız deterministik serileştirme için sıralar. Bu oyuncuların sıralı `TeamStints` listesi boş bırakılır; `same_date_roster_order_ambiguous` ve `team_stints_unavailable_same_date` nedenleri korunur. Daily recency pencerelerinde aynı tarih belirsizliği reddedilmeye devam eder.

İlk v2 denemesi `run_id=1`, 552 başarılı / 2 başarısız item ile partial kaldı; yayın oluşturmadı. Bu 552 taslak kart ve çalışma audit geçmişi korunur. V3 ayrı profil/iş kimliğiyle üretildi; yayımlanan kart sayısı ile depoda korunan eski taslak sürümleri ayrı sayılır.

Bu adım tek seferlik çalıştırılan bir üretici sunar. Günlük güncelleme, geçmiş gün backfill'i, HTTP/UI ve cron ayrı geliştirme adımlarıdır.

## 2. Kod ve işlem sınırları

| Bileşen | Görev |
| --- | --- |
| Application `ISeasonCardGenerationService` / `SeasonCardGenerationService` | Frozen annual snapshot'ı doğrular, run ve oyuncu sonuçlarını yönetir, istenirse tam yayın yapar. |
| Application `SeasonCardGenerationRequest/Result` | Snapshot, idempotency/retry ve açık yayın isteği; teknik sonuç, kalite özeti ve yayın sonucunu ayrı raporlar. |
| Application `ISeasonCardManifestBuilder` / Infrastructure `SeasonCardManifestBuilder` | Saklanan takvim/boxscore dosyalarını ve canonical eşleşmeleri salt okunur doğrular; sürümlü annual capture isteği ve kaynak kanıtı hazırlar. |
| Infrastructure `PostgresSeasonCardGenerationLease` | Aynı sezon için iki manuel üreticinin eşzamanlı ilerlemesini önler. |
| Mevcut `CardInputReader` | Review-aware Q1–Q4 görünümü ve manuel kanıtları tutarlı kaynak transaction'ında yakalar. |
| Mevcut `CardPersistenceStore` | Frozen girdi, annual kart, run/item, manifest ve head işlemlerini transaction'larla kalıcılaştırır. |
| `tools/NbaBetMotor.PlayerCards.Cli` | Web sunucusu veya scraper başlatmadan prepare / inspect / capture / generate komutlarını çalıştırır. |

Kaynak inceleme, capture, hesap ve yayın ayrı açık çağrılardır. `generate` canonical box-score verisini yeniden sorgulamaz; belirtilen snapshot'ın değerlerini kullanır. Kaynak düzeltmesinin girmesi için yeni capture gerekir.

Üretici Application DI'a, PostgreSQL kilidi ve manifest builder Infrastructure DI'a eklendi. Üretici ilk olarak mevcut 11 ML tablosunu kullandı. Kullanıcı tarafından onaylanan review dışlama davranışı için `20261028120157_AddPlayerCardReviewExclusions` migration'ı, `ml.card_input_snapshots` tablosuna `review_policy` ve `excluded_games_json` alanlarını ekler; yeni tablo veya canonical NBA değişikliği içermez. Eski snapshot'ların varsayılanı `block` ve boş dışlama listesidir. JSON alanının dizi/nesne yapısı, annual politika sınırı ve dışlama-kapsam bağları DB kurallarıyla korunur. Dışlama politikasını kullanan snapshot varken migration geri alınamaz; audit alanları sessizce silinmez.

## 3. Kaynak kapsamı ve manuel kanıt

`CardInputReadRequest` annual türde, cutoff olmadan hazırlanır. Şu bilgiler ayrı bildirilir:

- `ExpectedGameIds` + `SourceCatalogVersion`: bağımsız doğrulanmış maç kataloğu ve sürümü.
- `ExpectedPlayerIds` + `PlayerUniverseVersion`: hedef sezonun tam oyuncu evreni ve tanımı.
- `SeasonClosureConfirmed`: sezonun kaynak takvimiyle kapanışının doğrulanması.
- `QualityAccepted`: nullable alanları ve uyarıları nasıl ele aldığımızın kabulü.
- `ReviewPolicy`: varsayılan `block`; yalnız annual için açıkça seçilebilen `exclude_pending_reviews_v1`.
- `AttestationEvidenceJson`: bu kararların kanıtını/gerekçesini taşıyan opsiyonel JSON nesnesi metni. Örneğin incelenen kaynak snapshot/hash'leri, kapanış kararı ve kalite politikasının adı. Reader bunu `EvidenceJson.callerAttestationEvidence` içine JSON nesnesi olarak dondurur.

Yalnız yılın geçmiş olması, canonical maçların sayısı veya aynı maç ID'lerinin tekrar expected listesine kopyalanması bağımsız kapanış/katalog kanıtı değildir. Saklanan sezon/ay takvimleri ve istisnaları doğrulanıp sürümlenmelidir. `scrape_run_seasons` içindeki takım/depth-chart kataloğu, maç takvimi kapanış kanıtı yerine kullanılamaz. Manifest elle sağlanabilir veya aşağıda açıklanan `prepare` doğrulamasıyla hazırlanabilir. Kaynakları internetten yeniden keşfetme, veri kabulü için otomatik koordinatör ve worker 8. adımdadır; `prepare` mevcut yerel kanıtları doğrular.

Oyuncu evreni yalnız `played` oyunculardan oluşmaz: tam sezonun katılım kayıtlarındaki DNP/DND/inactive oyuncular da dahildir. Beklenen evrene ayrıca açıkça seçilmiş `no_history` oyuncuları dahil edilebilir. Bugünkü depth chart geçmiş sezonun kadrosu diye kullanılmaz.

Preflight ve capture arasında yeni oyuncu eklenmesi riskine karşı reader annual okumada **bütün eligible maçların bütün canonical roster oyuncularını aynı repeatable-read görünümünde** denetler. Beklenen evrende olmayan oyuncu varsa capture reddedilir. Seçili altküme okuyabilmek, eksik evreni full yayınlayabilmek anlamına gelmez.

Varsayılan `block` politikasında aktif ve görünürlüğü engelleyen review, `QualityAccepted=true` verilse bile `blocked` kalır. Kullanıcı, inceleme bekleyen maçların tamamının hesaplardan dışlanarak gerçek annual kartların üretilmesini ayrıca onayladı. Bu açık seçim `exclude_pending_reviews_v1` ile dondurulur; varsayılan bloklama kuralını değiştirmez ve daily capture'da kullanılamaz.

Dışlama politikasında `IsCurrent=true` ve `Status != approved` olan review'un **bütün maçı** çıkarılır. `KeepsApprovedData=true` olsa bile o maçın önceki onaylı değerlerine dönülmez. Dışlanan maç hiçbir oyuncunun sayım, dakika, şut, katılım/ilk beş paydası veya takım dönemi hesabına girmez; yalnız sorunlu alanı veya oyuncuyu çıkarmak yeterli değildir. Review kayıtları onaylanmaz veya değiştirilmez, kaynak sayılar geri açılmaz. Alan uyarıları ve kabul edilmiş nullable metrikler tek başına toplu hesap hatasına çevrilmez; nedenleri kartlarda korunur.

Tam sezon kataloğu `GameIds/ExpectedGameIds` ve bütün roster oyuncularından kurulan oyuncu evreni korunur. Review dışlaması expected maç listesini ya da hedef oyuncu sayısını küçültmez. `excluded_games_json`; dışlanan maçın ID'sini, nedenini, o maçın bütün canonical roster oyuncularını ve ilgili current review ID/sürüm/durum/`KeepsApprovedData`/fingerprint kanıtlarını taşır. Sayısal input satırları yalnız dahil edilen maçlardan oluşur. Politika ve dışlama kanıtı input hash'ine girer; daha sonra review onaylanması eski snapshot veya kartı değiştirmez, yeni capture/revision gerektirir.

Kalıcı her v2 kartın `Coverage` alanı şu ayrımı verir:

| Alan | Anlam |
| --- | --- |
| `ReviewPolicy` | Bu snapshot'ta kullanılan açık politika. |
| `SeasonGameCount` | Dışlanan maçlar dahil tam sezon kataloğu. |
| `IncludedSeasonGameCount` / `ExcludedSeasonGameCount` | Sezon genelinde sayısal girdiye alınan/dışlanan maç sayıları. |
| `IncludedPlayerGames` | Oyuncunun dahil edilen maçlardaki gözlenen roster sayısı; yalnız oynanmış maç sayısı değildir. |
| `ExcludedPlayerGames` / `ExcludedPlayerGameIds` | Oyuncunun roster kaydı bulunduğu dışlanmış maçlar. |
| `Status` | `complete`, `review_games_excluded` veya oyuncunun bütün gözlemleri dışlanmışsa `all_observed_games_excluded`. |

Sezon genelindeki dışlama ile oyuncunun kendi dışlanan maçları ayrı okunur. Bir oyuncu dışlanan hiçbir maçta bulunmasa da sezon kataloğunun dışlama durumu görünür kalır. Buradaki `complete`, review nedeniyle maç dışlanmadığını belirtir; bütün metriklerin veya kaynak alanlarının eksiksiz olduğu anlamına gelmez. Alan geçerliliği ve destek sayıları ayrıca okunur. `no_usable_history` kartı, dışlanan maçlardan sıfır performans veya DNP türetmez.

### Saklanan kaynaklardan manifest hazırlama

`prepare`, kendi salt okunur repeatable-read transaction'ında yalnız önceki sezonu inceler. BRef HTTPS sezon/ay URL'lerine ait başarılı kaynak snapshot'larını seçer. Absolute HTML kökü altındaki dosyanın gövde SHA256'sı hem `SourceSnapshot.BodySha256` hem dosya adıyla eşleşmelidir. HTML içindeki canonical etiket aylık sayfalarda da sezon ana URL'sini gösterebildiği için ay kimliği `SourceSnapshot.Url` üzerinden belirlenir.

Mevcut `IScheduleHtmlParser` ile aylık bağlantı zinciri çıkarılır; bağlantı verilen bütün ay belgeleri mevcut ve doğrulanmış olmalıdır. Bütün sayfalardan türetilen en erken `FirstPostseasonDate` global sınır olarak uygulanır. Mayıs/Haziran sayfaları postseason başlığını tekrar etmeyebileceği için tek sayfanın varsayılan sınıflandırması yeterli değildir. Kaynakta gözlenen bu sınır, tamamlanmış geçmiş sezon takvimi ve beklenen normal sezon maçlarının tamamının final olması kapanış kanıtını birlikte oluşturur.

Takvimde genel `NBA Cup` / `In-Season Tournament` notu finali tek başına ayırmaz. Belirsiz Cup maçları hash'i doğrulanmış saklanan boxscore HTML'i üzerinden mevcut `IBoxScoreHtmlParser.ClassifyGame` ile sınıflandırılır; yalnız kesin Cup finali normal sezon evreninden çıkarılır, normal sezona sayılan diğer Cup maçları korunur. Finalin kimliği ve kaynak kanıtı manifestte ayrıca yer alır. Tarih veya sabit 1.230 maç sayısı dışlama/kapanış kuralı değildir.

Kaynak maç kimlikleri canonical final/regular/counts-toward-regular-season kayıtlarına aynı tarih, deplasman ve ev sahibi takım kodlarıyla bağlanır. Kaynaktan çıkan tam normal sezon ID kümesi ile canonical uygun küme eşit olmalıdır; eksik, fazla veya belirsiz eşleşme hazırlığı durdurur. Oyuncu evreni bu tam maç kümesindeki bütün `GamePlayers` kayıtlarından alınır; review dışlaması bu aşamada evreni daraltmaz. Kanıt; kaynak URL/ID/hash/parser bilgilerini, aylık zinciri, postseason sınırını, canonical eşleşmeleri, Cup final istisnalarını ve açık kalite/review politikasını taşır. Kanıt hash'i `SourceCatalogVersion`, ayrı evren hash'i `PlayerUniverseVersion` olarak isteğe bağlanır.

## 4. Üretim akışı

1. Sealed snapshot yüklenir. Tür annual, cutoff boş, sezon kapanmış, maç kataloğu complete/eşit ve tam oyuncu evreni sürümlü/eşit olmalıdır. Boş maç evreni reddedilir. Ortak NBA sezon takvimine göre devam eden veya gelecek sezon da reddedilir; tarih kontrolü ek korumadır, kapanış kanıtının yerini almaz.
2. Sezon için PostgreSQL session advisory lock alınır. Kilit başka üreticideyse işlem yeni run açmadan sonlanır.
3. Sabit annual profil bulunur. Logical job anahtarı `annual:<seasonEndYear>:<profileId>:full` olur. İstek idempotency anahtarı aynı run'a, snapshot ve retry bağımlılıklarına bağlıdır.
4. Beklenen her oyuncu run item olarak izlenir. Başarılı item'ın exact kart kimliği tekrar kullanılır; diğer aktif item'lar `running` olur, frozen veriden hesaplanır ve `succeeded` ya da `failed` kaydedilir.
5. Bütün hedefler terminal olduğunda run `succeeded`, `partial` veya `failed` olur. `no_history` / `no_played_games` / `no_usable_history` kartları başarılı item sayılır; kapsam farkları sonuçta korunur.
6. `Publish=true`, bütün item'lar başarılı ve readiness `ready` ise tam manifest yayınlanır. Manifest, item'lar ve head tek transaction'da görünür hale gelir. Başka durumlarda önceki yayın korunur.

Hesaplama sırasında bilinen argüman/tutarlılık/aritmetik hatası ilgili oyuncuda `annual_calculation_failed` olur ve kalan oyuncular devam eder. Beklenmedik altyapı hataları veya iptal, kalan oyuncuları yapay failed/succeeded yapmadan çağrıyı durdurur. Teknik hata mesajları üretim raporuna/parola içerebilecek ham exception metni olarak yazılmaz.

## 5. Tekrar, iptal ve yayın düzeltmesi

| Durum | Davranış |
| --- | --- |
| Aynı snapshot + idempotency | Aynı run ve başarılı kartlar kullanılır. Terminal başarılı run yeniden hesaplanmadan tekrar yayınlanabilir. |
| Yarım kalmış aktif run | Aynı idempotency ile devam edilir; başarılı item'lar korunur. |
| Terminal partial/failed run | Yeni idempotency ve `ParentRunId` gerekir. Bütün beklenen evren ve frozen bağımlılıklar miras alınır; başarılı kartlar tekrar kullanılır. |
| Yanlış snapshot ile aynı idempotency | Reddedilir. |
| Ctrl+C / cancellation | İptal iletilir; session kilidi bırakılır, yayın yapılmaz. Commit edilmiş sonuçlar korunur. |
| Hesap başarılı, varsayılan `block` politikası kaynak review nedeniyle blocked | Teknik run başarılı olabilir; yayın sonucu `blocked_quality` olur. |
| Açık annual dışlama politikası | Review maçları tüm oyuncular için çıkarılır; tam katalog/oyuncu evreni ve dışlama kanıtı korunur. Diğer kapsam/kapanış/kalite koşulları sağlanıyorsa yayın yapılabilir. |
| Hesap başarılı, yayın başarısız | Run ve kartlar başarılı kalır; yayın sonucu `failed`. Aynı run ile yayın tekrar denenebilir. |
| Aynı sezonun yeni kaynak revision'ı | Yeni snapshot ve yeni run gerekir. Eski kart payload'ı değişmez. |
| Mevcut annual head'e düzeltme | Güncel `ExpectedHeadPublicationId` verilmelidir. Uyuşmazlık `conflict` / `annual_publication_head_conflict` döner. |

Üretici bütün sezonu kapsayan dev bir transaction açmaz. Session kilidi ayrı bir bağlantıda kalır; kart/item/yayın işlemlerinin kendi kısa transaction'ları vardır. Başka sezon paralel çalışabilir. Süreç kapanırsa bağlantının kapanması kilidi bırakır. Session bağlantısı beklenmedik biçimde koparsa kilit de düşer; başka bağlantılardaki üretimin bu anda durduğunu garantileyen fencing mekanizması bu sürümde yoktur. Güçlü worker sahipliği, otomatik yeniden başlatma, cancel endpoint'i ve zamanlama 8. adımın konusudur. Değişmez sonuçlar, benzersiz anahtarlar ve yayın compare-and-set kuralları ayrıca korunur.

`CalculatedPlayers`, bu çağrıda hesaplama/saklama yolundan başarıyla geçen item sayısıdır; SQL'e mutlaka yeni kart eklendiği anlamına gelmez, store semantik dedup yapabilir. `ReusedPlayers`, çağrıya başarılı item olarak gelen sonuç sayısıdır. Kalite özeti başarılı kartların `ready/no_history/no_played_games/no_usable_history`, issue sahibi oyuncu ve issue kodu sayılarına ek olarak dışlanan maçı bulunan oyuncu sayısını ve sezonun dışlanan maç sayısını verir; teknik failed item sayısı run içinden okunur.

## 6. Veritabanı okuma maliyeti

Önceki `CalculateSeasonAsync` her oyuncu için sezonun bütün input ve provenance satırlarını tekrar yüklüyordu. Hesaplama yolu artık `snapshot_id + player_id` ile filtrelenir; bütün oyuncular aynı snapshot kimliğine bağlı kalır. Hesap içi header projeksiyonu global `EvidenceJson`'ı, satır projeksiyonu da provenance gövdesini tekrar taşımaz; sayısal girdi ve saklanmış global input hash'i kullanılır. Public snapshot okuması bütün kanıtları korur. Profil/result tekilleştirmesi değişmez.

Batch'in ilk doğrulaması ve yayın kontrolü tam snapshot'ı okuyabilir; her oyuncuda bütün sezonun yeniden okunması kaldırılmıştır. Snapshot'ların CPU/boyut ölçümü ve büyük tarihsel batch ayarları gerçek veri pilotunda ayrıca ele alınacaktır.

## 7. CLI kullanımı

Komutlar server dizininden çalıştırılır:

```sh
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- --help
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- prepare --season 2026 --output /absolute/path/annual-2026-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- inspect --manifest /absolute/path/annual-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- capture --manifest /absolute/path/annual-manifest.json
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- generate --snapshot 123 --key annual-2026-v1
dotnet run --project tools/NbaBetMotor.PlayerCards.Cli -- generate --snapshot 123 --key annual-2026-v1 --publish
```

`prepare` DB'de yalnız okur ve doğrulanmış `CardInputReadRequest` manifestini yeni bir absolute çıktı dosyasına yazar; mevcut dosyanın üzerine yazmaz. Çıktı dizini önceden var olmalıdır. Raw HTML kökü, göreli yapılandırılmışsa seçilen settings dosyasının dizinine göre absolute hale getirilir. Hazırlanan istek kullanıcı tarafından onaylanan `exclude_pending_reviews_v1` annual politikasını taşır. `inspect` sadece okur; `capture` frozen snapshot'ı kaydeder ve snapshot ID döndürür; `generate` yalnız verilen snapshot'ı işler. Son komut, önceki komutta başarıyla üretilen aynı run'ı yeniden kullanıp açık yayın ister. Düzeltmede `--expected-head <id>`, terminal retry'da yeni `--key` ile `--parent-run <id>` eklenir.

Manifest `CardInputReadRequest` JSON sözleşmesidir. Kimlik listeleri ve kanıtlar gerçek incelenen kapsamla doldurulmalıdır. Bağlantı `ConnectionStrings__NbaBetMotor` ortam değişkeninden veya API'nin yerel appsettings dosyasından okunur; farklı dosya için `--settings /absolute/path/appsettings.json` verilebilir. Yardım ve argüman doğrulama, bağlantı kurulmadan yapılır. CLI ham bağlantı, exception mesajı/stack, source evidence veya oyuncu box-score satırlarını stdout'a yazmaz.

Çıkış kodları: 0 başarılı işlem, 1 işlem/altyapı hatası, 2 geçersiz istek, 3 kalite/kapsam/yayın nedeniyle tamamlanmamış üretim sonucu, 130 iptal. `inspect` başarılı okumada 0 döner; kaynak hazır olmasa da hazır olmadığı raporda görünür. `--publish` verilmeden tamamlanan teknik üretim de yayınlanmamış olsa bile 0 dönebilir. JSON raporundaki teknik durum ve yayın durumu birlikte okunmalıdır.

## 8. Doğrulama sonuçları

28 Ekim 2026 ilk üretici doğrulaması, review dışlama ve retained-source `prepare` eklerinden önce:

| Kontrol | Sonuç |
| --- | --- |
| Çözüm derlemesi, CLI dahil | 0 uyarı, 0 hata. Yeni NuGet bağımlılığı eklenmedi. |
| `PlayerCardsVerification` | 85 mevcut saf hesaplama kontrolü geçti. |
| `SeasonCardGenerationVerification` | 76 yeni çevrimdışı üretim kontrolü geçti. |
| `PlayerCardPersistenceVerification` | Önceki 83 kontrol dahil toplam 106 izole PostgreSQL kontrolü geçti. |
| Mevcut backend paketi | Parser, transport, EF, review, scraping, listing, players/teams, API ve gerçek entry point doğrulamaları geçti. |
| CLI isolated subprocess | Gerçek CLI üzerinden inspect → aynı capture kimliği → aynı run/kart/yayının yeniden kullanılması geçti. |
| CLI yardım/geçersiz istek | Bağlantı kurmadan argüman, aktif sezon ve manifest doğrulaması ayrıca sınandı. |

Çalıştırılan ana komutlar:

```sh
dotnet restore NbaBetMotor.sln --ignore-failed-sources -p:NuGetAudit=false
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

PostgreSQL doğrulaması için önce CLI dahil çözüm derlenmelidir. Doğrulama projesi CLI DLL'ini ayrı process olarak yalnız izole test DB'siyle çalıştırır. Gerçek bağlantı ortam değişkeniyle iletilir; stdout'a yazılmaz.

Yeni çevrimdışı testler, üretici dallarını fake store ve lease ile sınar. İzole PostgreSQL testleri gerçek capture → batch → card → run → manifest/head akışını, bağımsız bağlantılardaki kilidi, tekrar üretimi, no-history oyuncuyu, canonical düzeltme izolasyonunu, CAS düzeltmesini ve review nedeniyle yayın engelini sınar. Kaynak NBA tabloları testlerin dışında tutulur; test veritabanları temizlenir.

Ara iptalden sonra aynı idempotency ile devam senaryosu da doğrulandı: ilk başarılı oyuncu yeniden hesaplanmadı, kalan üç oyuncu tamamlandı ve tek tam yayın oluşturuldu. Yayın hatası/conflict sonrası teknik run başarılı kaldı; yalnız yayın tekrarında hazır sonuçlar kullanıldı.

Review dışlama, migration, aynı tarihli annual roster ve `prepare` eklerinden sonra son doğrulama: CLI dahil çözüm **0 uyarı / 0 hata**, **97 saf hesaplama**, **76 üretim akışı**, **136 izole PostgreSQL** kontrolü ve mevcut backend paketi geçti. Ek 12 saf kontrol, annual aynı gün inactive/played gözlemlerinde toplam/payda ve input sırasından bağımsız sonucu, açıklamalı boş takım dönemlerini ve daily reddini sınar. Ek PostgreSQL kontrolleri bütün maçın dışlanmasını, protected review ayrımını, yalnız dışlanmış geçmişi, onay sonrası yeni sürümü ve dışlanan satırların DB düzeyinde geri eklenememesini doğruladı.

## 9. Yerel gerçek veri ön kontrolü

28 Ekim 2026'da, kullanıcı yeni dışlama politikasını onaylamadan önce alınan salt okunur envanter:

| Sezon | Normal sezon final maçı | Gözlenen oyuncu | Görünürlüğü engelleyen açık review |
| --- | ---: | ---: | ---: |
| 2022–23 | 1.230 | 554 | 1 |
| 2023–24 | 1.230 | 595 | 6 |
| 2024–25 | 1.230 | 589 | 3 |
| 2025–26 | 1.230 | 602 | 7 |

Sezonların `RegularSeasonStart/End` metadata'sı o ön kontrolde dolu değildi. Sayılar tek başına tamamlık/kapanış kabulü sayılmadı. Toplam 17 görünürlüğü engelleyen review nedeniyle, o sıradaki varsayılan `block` politikası gerçek yayını engelledi. Bu tarihsel ön kontrol, yeni politikanın dışlayacağı bütün current/onaysız review sayısı değildir: `KeepsApprovedData=true` olan current/onaysız review'lar da açık dışlama politikasına dahildir. Kesin dışlama sayıları capture sırasında dondurulur.

Kullanıcı daha sonra inceleme bekleyen maçların tamamını sayısal girdiden çıkararak üretime devam etmeyi onayladı. Aktif üretim bu açık `exclude_pending_reviews_v1` politikasıyla ilerler; review'ların onaylanması önkoşul olarak beklenmez. Katalog/kapanış/oyuncu evreni kanıtları ve nullable kalite sözleşmesi yine zorunludur. Uygulama/test teslimi ile gerçek yayın sonucu ayrı kaydedilir.

Yeni politika öncesindeki yerel gerçek CLI `inspect` kontrolünde 2025–26 için 602 oyuncu, 1.230 maç ve **43.022 oyuncu–maç gözlemi** okunmuştu. O istekte bağımsız katalog/kapanış beyanı verilmediğinden `sourceCoverage=unknown`, `isSeasonClosed=false`; `block` politikası nedeniyle `qualityStatus=blocked` raporlandı. `generationEligible=false` ve `publicationReady=false` kaldı. O kontrolün öncesi/sonrası karşılaştırmasında **32 NBA tablosu, 11 ML tablosu ve migration geçmişi değişmedi**; annual kart/yayın sayısı o anda 0'dı. Bu kayıt sonraki üretimin güncel sayısı olarak okunmamalıdır.

### Doğrulanan gerçek manifest hazırlığı

Dört sezonun `prepare` işlemi saklanan yerel kaynaklarla geçti. Kaynak zinciri, postseason sınırı, Cup final ayrımı ve canonical eşleşmeler doğrulandı:

| Sezon | Tam normal sezon kataloğu | Tam roster oyuncu evreni | Kaynak postseason başlangıcı | Hash'i doğrulanan kanıt belgesi |
| --- | ---: | ---: | --- | ---: |
| 2022–23 | 1.230 | 554 | 11 Nisan 2023 | 10 |
| 2023–24 | 1.230 | 595 | 16 Nisan 2024 | 77 |
| 2024–25 | 1.230 | 589 | 15 Nisan 2025 | 77 |
| 2025–26 | 1.230 | 602 | 14 Nisan 2026 | 77 |

Kanıt belgesi sayısı takvim ve gerektiğinde Cup sınıflandırması için okunan boxscore kaynaklarının toplamıdır. 1.230 sayısı kaynak doğrulamasının gözlenen sonucudur; algoritmanın sabit beklentisi değildir. Bu tablo tam katalog/oyuncu evrenini gösterir; review dışlaması sonrası hesapta kalan maç sayısını göstermez.

## 10. Tamamlanan gerçek üretim ve yayın

28 Ekim 2026'da yerel geliştirme veritabanına `20261028120157_AddPlayerCardReviewExclusions` uygulandı. Sonrasında dört doğrulanmış sezon, `exclude_pending_reviews_v1` ve `season-card-v3` ile üretildi ve tam oyuncu manifesti olarak yayınlandı:

| Sezon | Tam katalog | Dışlanan maç | Hesaba açık maç | Oyuncu kartı | Frozen gözlem | Snapshot | Run | Publication |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 2022–23 | 1.230 | 1 | 1.229 | 554 | 40.889 | 1 | 2 | 1 |
| 2023–24 | 1.230 | 6 | 1.224 | 595 | 43.189 | 2 | 3 | 2 |
| 2024–25 | 1.230 | 3 | 1.227 | 589 | 43.282 | 3 | 4 | 3 |
| 2025–26 | 1.230 | 7 | 1.223 | 602 | 43.022 | 4 | 5 | 4 |
| **Toplam** | **4.920** | **17** | **4.903** | **2.340** | **170.382** | | | |

Bu sayılar oyuncu × sezon kartlarıdır; dört sezonun tekil kişi sayısı değildir. Bütün dört run `succeeded/ready`; başarılı item sayıları beklenen tam oyuncu kümeleriyle aynı ve failed item sayıları 0'dır. Dört full annual head published manifestlere bağlıdır.

Kart durumları:

| Sezon | `ready` | `no_played_games` | `no_usable_history` | `no_history` |
| --- | ---: | ---: | ---: | ---: |
| 2022–23 | 539 | 15 | 0 | 0 |
| 2023–24 | 572 | 23 | 0 | 0 |
| 2024–25 | 569 | 20 | 0 | 0 |
| 2025–26 | 582 | 20 | 0 | 0 |

`ready` hesap sonucu durumudur; bütün alanların eksiksiz olduğu iddiası değildir. DNP/eksik periyot uyarıları ve alan bazlı destek/null bilgisi korunur. 2025–26 girdilerinde periyot sınırını aşan 12 süre gözlemi mevcut hesap kuralıyla null bırakılıp `duration_exceeds_period` olarak raporlandı; kaynak değerleri değiştirilmedi. Aynı tarihli roster belirsizliği nedeniyle sıralı takım dönemleri 2022–23'te iki, 2024–25 ve 2025–26'da birer oyuncuda açıklamalı boş kaldı.

Her üretim aynı snapshot/idempotency ile tekrar çalıştırıldı: yeni hesaplanan item 0, yeniden kullanılan item sayısı sırasıyla 554/595/589/602; run ve publication kimlikleri aynı kaldı. İlgili kart kimliği ve hash'leri değişmedi. İlk partial v2 denemesinin 552 taslak kartı ve run 1 saklanır; depodaki toplam annual sürüm sayısı bu nedenle **2.892**, aktif tam yayınların v3 kart sayısı **2.340**'tır. Taslak sürümler yayınlara karışmaz.

Üretim sonrası ek kontroller:

- Dışlanan maçlardan `card_input_rows` sayısı **0**.
- Daily state sayısı **0**; bu işlem günlük aşamayı başlatmadı.
- Bağımsız SQL, bütün 2.340 yayın kartında H1/H2 için sayı ve saniye metriklerini dondurulmuş çeyrek girdilerinden yeniden topladı. Alanın iki çeyrekte de geçerli olması, doğrulanmış oynamama sıfırları, süre sınırı ve alan paydaları korundu. **9.360 yarı/metrik toplam–geçerli/eksik payda–maç başı kontrolü, 0 uyuşmazlık**.
- Üretim öncesi/sonrası bütün **32 canonical NBA tablosunun tam satır fingerprint'leri ve 14 view tanımı aynı**. Açık review'lar, box-score'lar, oyuncu/takım/sezon kaynakları değiştirilmedi. Migration geçmişine yalnız yeni exclusion migration'ı eklendi.

Maç daha sonra onaylanırsa yeni `prepare/capture` o maçı dahil edebilir; bu yeni input ve kart sürümüdür. Mevcut annual head'e geçiş açık `ExpectedHeadPublicationId` ile yapılır. Bugünkü 17 dışlama veya geçmiş yayınlar geriye dönük güncellenmez.

Toplam/payda denetimi tekrar çalıştırılabilen salt okunur [AnnualCardProductionAudit.sql](../../tests/NbaBetMotor.Scraping.Verification/Sql/AnnualCardProductionAudit.sql) dosyasında bulunur. Yalnız aktif full annual v3 yayınlarını okur; beklenen sonuç `mismatches=0`'dır. Toplam ve örnek sayıları birebir, decimal maç başı geri çarpımı 1e-20 toleransla karşılaştırılır.
