# İkinci yarı süre modeli için veri ön kontrolü

9 Kasım 2026’da 2023–24 normal sezonunun tamamı, yerel PostgreSQL’de salt okunur bağlantıyla denetlendi. Ön kontrol, sonraki adımda hangi maçların arşivden yeniden kurulabileceğini ve hangi verilerin ayrıca doğrulanması gerektiğini gösterir. Sonuçlar [maç bazında CSV](../verification/second-half-minutes-preflight-2023-24.csv) ve **Modeller → İkinci yarı süreleri** (`#/models/second-half-minutes`) ekranında yer alır. Ekranda tam sezon, 24–30 Ekim haftası ve Lakers–Nuggets kontrol maçı seçilebilir. Satır ayrıntısı iki takımın Q1–Q4 kapsamını, süreleri ve zaman kanıtını gösterir.

| Kontrol | Maç sayısı |
| --- | ---: |
| Tamamlanmış normal sezon maçları | 1.230 |
| İki takımda da Q1–Q4 kapsamı ve ham süre/katılım kontrolleri geçen | 1.224 |
| Arşiv verisiyle replay ön kontrolüne uygun | 1.221 |
| Açık inceleme ve sabit kart kaynağındaki dışlama | 6 |
| Q3/Q4 süre sapması eşiğini aşan | 3 |
| Tarihsel girdilerin devrede kullanılabilirliği doğrulanmış | 0 |

24–30 Ekim’deki 51 maç arşiv ön kontrolüne uygun. Kontrol maçı `1231` için sekiz takım-çeyrek kaydı mevcut ve Q3/Q4’te dört süre sapmasının tamamı sıfır. Açık inceleme bulunan altı maç aynı zamanda Q1–Q4 kapsamı eksik olan maçlar. Neden sayıları birbiriyle örtüşebilir.

| Süre sapması görülen maç | Takım ve çeyrek | 3.600 saniyeye göre fark |
| --- | --- | ---: |
| `1390` · 15 Kasım 2023 | SAC, Q4 | −33 sn |
| `2059` · 22 Şubat 2024 | NYK, Q4 | −42 sn |
| `2136` · 3 Mart 2024 | SAS, Q4 | −66 sn |

Sorgu her maç için ev/deplasman × Q1–Q4 olmak üzere sekiz beklenen kayıt oluşturur. Bir çeyreğin tümü eksikse ilgili yuva görünür kalır. `player_basic=available` ile oyuncu satırlarının ham geçerliliği ayrı kontrol edilir. Açık inceleme veya kart setinin sabit kaynağındaki dışlama varsa, maç kimliği ve kapsam görünür, oyunculardan hesaplanan sayılar gizlenir.

Maç detayı arşivdeki kadroyu her çeyrekte gösterir. «Aktif kadroda değil» maç düzeyindeki `inactive` kaydından, «Bu dönemde oynamadı» çeyreğe ait `participated_in_scope=false` değerinden gelir. Örneğin `1231` maçında Denver’ın üç `dnp` ve üç `inactive` oyuncusu arşiv kadrosunda bulunur. Bu altı oyuncu için çeyrek satırı saklanmamıştır. Adayları yalnız çeyrek satırı olan oyunculardan seçmek, maçta sonradan kimin oyuna girdiği bilgisini taşıyabilir. 04. görevde kadro üyeliği ve çeyrek katılımı ayrı işlenecek. [Maç detayı](../../../ui/src/components/GameDetails.jsx) · [Box-score ayrıştırıcısı](../../src/NbaBetMotor.Infrastructure/Scraping/Parsing/BoxScoreHtmlParser.cs).

**Basketball Reference eşiği.** Q3 ve Q4’te, kapsam kaydı ve oyuncu süreleri Basketball Reference’tan geldiğinde her takım-çeyrek için geçici ±10 saniye eşiği uygulanır. Bu eşik pilotta küçük farkları incelemeye ayırmak için kullanılır. Kaynağın yuvarlama biçimini kanıtlamaz. Sorgu ham toplamı değiştirmez ve takım ya da çeyrek farklarını birleştirmez. `missing_player_basic_coverage`, `invalid_raw_player_period`, `open_review`, `frozen_review_exclusion` ve `h2_team_quarter_time_deviation` ayrı neden kodlarıdır. Başka bir kaynak için eşik tanımlı değilse `unknown_h2_source_tolerance` kullanılır.

**Zaman kanıtı.** Sabit `#1` kart setinde her maç günü hazır. Kart yayını tarihsel maçlardan sonra oluşturuldu. Kart girdilerinin o tarihlerdeki erişilebilirliği ayrı kanıt gerektiriyor. Bu sezonda maça bağlı devre snapshot’ı bulunmadı. Depth chart’lar iki takım için de sezon özeti ve yerelde maç öncesi aktif kadroyu doğrulayan kaynak yok. Arşiv ön kontrolünden geçen 1.221 maç için aday kadro kurulumu 04. görevde yapılacak.

`GET /api/models/second-half-minutes/preflight` varsayılan olarak 2023–24 pilotunu döndürür. `?seasonEndYear=2025` sabit 2024–25 doğrulama setini açar. API ve PostgreSQL denetimi aynı [SQL sorgusunu](../../tools/second-half-minutes-preflight.sql) çalıştırır. SQL’i pilot için yeniden çalıştırmak üzere salt okunur bir bağlantıyla `server` dizininden aşağıdaki komut kullanılabilir. Ayrıntılı çeyrek denetimi sorgu çıktısındaki `periods` alanındadır. Depodaki CSV, her maçın kapsamını, Q3/Q4 farklarını ve neden kodlarını düz sütunlarda saklar.

```sh
PGOPTIONS='-c default_transaction_read_only=on -c timezone=UTC' \
  psql -X --csv -v ON_ERROR_STOP=1 -f tools/second-half-minutes-preflight.sql
```

Doğrulamada yerel API, worker’ları başlatmayan geçici bir sunucuda `200` ve `no-store` döndürdü. 1.230 maçın durumları, neden kodları ve 9.840 takım-çeyreğin kapsamı CSV ile karşılaştırıldı. Açık incelemelerde ham sürelerin gizlendiği doğrulandı. .NET çözümü ve Vite derlendi, 197 UI testi geçti. Sentetik veriyle tarayıcıda kapsam değişimi, sayfalama, maç ayrıntısı, hata sonrası tekrar ve mobil menü kontrol edildi.

## Maç öncesi oyuncu kartını bağlama

Maç ayrıntısındaki **Maç öncesi oyuncu kartı** alanı, verilen oyuncu kimliklerini pilotun hazır tarihsel seti `#1` ve önceki sezonun sabit 2022–23 yayını `#1` ile eşleştirir. `GET /api/models/second-half-minutes/games/{gameId}/cards`, tekrarlanabilir `playerIds` parametresi ve ön kontrolde gösterilen `expectedManifestHash` ile çağrılır. Tarih, veri setinin sabit maç kataloğundan alınır. Güncel maç tarihi katalogdan sapmışsa okuma durur. Açık inceleme, sabit sette dışlama, yayımlanmamış set, hazır olmayan gün ve uyuşmayan manifest ayrı gerekçelerle reddedilir.

Okuyucu yalnız `[D, D]` kart kesimini açar. Kart pencerelerindeki maçların kaynak günü `D`’den küçüktür. H2 süre alanları bu geçmiş maçların ikinci yarı ortalamalarıdır. Sezon, 5, 10 ve 20 maç pencerelerinde kadro gözlemi ve oynanan maç paydaları ayrı gösterilir. Yanıtta sezon içi geçmişi boş olan hazır kart ile o gün kart kaydı bulunmayan oyuncu ayrı durumlar alır. 2022–23 projenin ilk kaynak sezonu olduğu için 2021–22 referansı bulunmaz. Tamamlanmış 2022–23 kartları 2023–24 için referans olarak kullanılır. [Tarihsel model okuyucusu](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md).

2023–24 `daily-state-v2` ve 2024–25 `daily-state-v3` kartları aynı pencereler, saniye birimi ve geçerli maç paydalarıyla okunur. Yanıtta profil sürümü korunur. V3’ün eşdeğer aynı gün inactive kayıtlarını kabul etmesi, bazı geçmiş gözlem sayılarında fark yaratabilir. [V3 davranışı](gunluk-ve-tarihsel-ayni-gun-inactive.md).

Yerel salt okunur HTTP doğrulamasında ilk kontrol maçı `1231`, Jokić `501` için 2022–23 kartı `987` ve boş sezon içi geçmiş döndürdü. Pickett `2146` için o gün kart bulunamadı. `1232`, UTC tarihi farklı olsa da aynı kaynak gününde aynı oyuncu kartlarını döndürdü. `1233`’te önceki kaynak günü geçmişe girdi. Yanlış manifest, boş oyuncu seçimi, açık inceleme ve bilinmeyen maç için HTTP retleri doğrulandı. 2024–25’te ortak okuyucu aynı pencere biçimini döndürdü. Valančiūnas örneği 51 kadro gözlemi ile 49 oynanan maçı ayrı korudu. İzole PostgreSQL model okuma paketinde 1.937 kontrol, UI’da 200 test ve sentetik tarayıcı kontrolü geçti.

## Devre girdisi ve aday kadro

Maç ayrıntısındaki **Devre girdisi ve aday kadro** paneli, `GET /api/models/second-half-minutes/games/{gameId}/halftime-input` ile pilot setinin beklenen manifestini gönderir. İstek, kart sorgusuyla aynı maç, tarih, manifest ve inceleme doğrulamasını kullanır. PostgreSQL’de salt okunur tek bir görünümde iki takımın Q1 ve Q2 skorları ile oyuncu katılımı okunur. Aday listesi oluşunca adayların hazır maç öncesi kartları bağlanır.

Devre skoru Q1 ve Q2 skorlarının toplamıdır. Oyuncu için yalnız kaynağın sahaya çıktığını gösterdiği Q1/Q2 satırları okunur. Katılımı doğrulanmış `0:00` oynama olarak kalır. Kapsam mevcutsa, en az beş oyuncunun geçerli süreleri toplamı 3.600 saniyeye uyuyorsa ve oyuncu o çeyrekte görünmediyse süre, sayı ve faul için sıfır kullanılır. Basketball Reference için bu kontrolde ±10 saniye eşik uygulanır. Eksik kapsamda görünmeyen oyuncunun ilgili değerleri bilinmiyor kalır. İlk beş ancak arşivde işaretli beş oyuncunun tamamı Q1’de göründüğünde doğrulanır.

Arşiv oyuncu kimlikleri sabit katalogla eşleştiğinde, iki takımın Basketball Reference maç kadrosu kapsamı mevcut olduğunda ve Q1/Q2 katılımı arşivdeki takım eşleşmesiyle çelişmediğinde adaylar arşiv kadrosundan seçilir. `Inactive`, `Did Not Dress`, `Not With Team` ve `Suspended` açık arşiv gerekçeleridir. Bu oyuncular aday dışı gösterilir. H1’de görünmeyen diğer kadro üyeleri aday kalır ve aktiflikleri belirsiz olarak taşınır. Finaldeki `played`/DNP ayrımı adaylığa ve H1 değerlerine girmez. Arşiv eşleşmesi kurulamazsa ilk yarı katılımı ve her takımın `D`’den önceki son uygun sabit kadrosu kullanılır. Takım çıkarımı çelişirse H1 katılımı olan oyuncunun gözlenen takımı esas alınır, diğer çelişkili kayıtlar ayrı gerekçeyle atlanır.

2023–24’te zaman damgalı aktif liste bulunmadığından panel bu veriyi arşivden kurulan devre olarak gösterir. H2 süre sapmaları 05. adımın etiket kalitesine aittir. H1 kaynakları geçerliyse devre girdisi okunabilir.

Salt okunur HTTP doğrulamasında `1231` maçı Lakers 54, Denver 63 ve iki doğrulanmış ilk beş döndürdü. H1’de görünmeyen sekiz aday aynı kuralla sıfır süre aldı. `1390` maçında ikinci yarı süre sapmasına rağmen H1 girdisi okunabildi. İzole PostgreSQL paketinde 1.948 kontrol geçti. Q3/Q4, final skor, final katılımı ve geç depth chart değişiklikleri devre girdisini değiştirmedi. UI’da 201 test, Vite derlemesi ve sentetik tarayıcı kontrolü geçti.

## Gerçekleşen ikinci yarı süreleri

Maç ayrıntısındaki **Gerçekleşen ikinci yarı süreleri** paneli `GET /api/models/second-half-minutes/games/{gameId}/actuals` üzerinden beklenen pilot manifestiyle açılır. Okuyucu mevcut `game_scopes`, `box_score_coverage`, `player_box_scores` ve `game_players` verisini salt okunur olarak kullanır. Aday üyeliği aynı DB görünümünde, maç öncesi kartları yüklemeden ve Q3/Q4 verisine erişmeden önce hesaplanır. Sonuç ayrı bir API yanıtıdır. Koşu sonuçlarının kalıcı kaydı 08. adımdadır.

Hedef oyuncu başına Q3+Q4 saniyesidir. Tam maç toplamı ve uzatma çeyrekleri hesaplamaya girmez. Doğrulanmış oynamama sıfırdır. Süresi `0:00` kaydedilmiş bir katılım ayrı durum olarak korunur. Eksik veya süre kontrolünü geçemeyen çeyreğin oyuncu süreleri ve etkilenen oyuncuların toplamı `null` kalır. Varsa diğer çeyreğin geçerli değeri gösterilir. Ham takım toplamındaki sapma korunur. Basketball Reference için eşik ±10 saniyedir. Kaynak ve oyuncu kayıtları da tutarlı olmalıdır. Güncel ya da sabit yayındaki inceleme dışlamasında API durum ve neden döndürür, takım ve oyuncu sürelerini gizler.

UI’da takım ve oyuncu süreleri dakika:saniye olarak gösterilir. Aday olup olmadığı aynı maçın 04. adım kadrosuna göre belirlenir. Aday dışında doğrulanmış katılım ayrı listelenir. İki çeyrek de geçerliyse ve aday karşılaştırması yapılabildiyse, takım bazında bu oyuncuların sayısı ve toplam saniyesi gösterilir.

Yerel salt okunur HTTP kontrolünde `1231` maçında Jokić 1.108 saniye, Pickett 43 saniye ve Jordan doğrulanmış sıfır döndürdü. Uzatmalı `1249` maçında DeRozan’ın hedefi 1.145 saniyeydi. Uzatmadaki 300 saniyesi toplama girmedi. `2396` maçında Kevin Love’ın ikinci yarısı `0:00` katılımı olarak kaldı. `1390` maçında Sacramento Q4 sapması −33 saniye olarak raporlandı ve ilgili hedefler boş kaldı. `1375` maçında inceleme dışlaması takım ve oyuncu verisini gizledi. API 2023–24 normal sezonunun 1.230 maçının tamamında bağımsız SQL kontrolüyle eşleşti. 1.221 maç Q3/Q4 kontrolünü geçti, 3 maç süre eşiğini aştı ve 6 maç inceleme nedeniyle dışlandı.

## Tek maç replay’i

`GET /api/models/second-half-minutes/games/{gameId}/replay/prediction` pilot manifestiyle çağrıldığında devre girdisini, aday listesini ve sabit kontrol tahminini JSON olarak verir. `GET /api/models/second-half-minutes/games/{gameId}/replay` önce aynı tahmin kaydını oluşturur, ardından gerçekleşen Q3/Q4 sürelerini okuyup oyuncu başına hatayı hesaplar. Kontrol kuralı aday oyuncunun H1 saniyesini kopyalar. H1 süresi bilinmiyorsa tahmin boş kalır. Bu kural tek maçlık akışı sınamak için kullanılır. Koşuların kalıcı kaydı 08. adımda, UI’dan başlatma 09. adımdadır.

Kaynak maç günü geçmiş için dışlayıcı sınırdır. Planlanan başlangıç ayrıca saklanır. Gerçek başlangıç kanıtı yoksa maç öncesi zaman sınırı kaynak gününün başıdır. Devre girdisinin sınırı Q2 sonudur. Kesin Q2 bitiş saati arşivde bilinmiyorsa `null` kalır. Varsa devre gözleminin saati ayrı taşınır. `1231` maçının kaynak günü 24 Ekim 2023, planlanan başlangıcı `23:30 UTC`. Gerçek başlangıç ve Q2 bitiş saati doğrulanamadı. Bu koşu arşivden yeniden kurma modundadır.

Tahmin kaydı, kart seti ve özellik sözleşmesi sürümlerini, sıralı devre özelliklerini, adayları ve tahminleri içerir. SHA-256 girdi özeti, model girdileri ve adaylardan hesaplanır. Gösterim adları ile kanıt saatleri özete girmez. Gerçekleşen süre okuyucusu bu kayıttaki aday ve H1 katılım bilgilerini kullanır. Oyuncu hatası iki süre de biliniyorsa hesaplanır. Maç ortalaması yalnız tüm adaylar geçerli süreyle skorlandığında gösterilir. Aday dışında oynayanlar gerçekleşen süre bölümünde ayrı raporlanır.

Yerel salt okunur HTTP kontrolünde `1231` maçının tekrarlanan replay yanıtları ve ayrı tahmin kaydı birebir eşleşti. 27 aday için toplam mutlak hata 2.340 saniye, oyuncu başına ortalama 86,67 saniyeydi. Jokić’in 1.068 saniye tahmini ve 1.108 saniye gerçekleşen süresi 40 saniye hata verdi. `1390` için geçerli oyuncuların satır hataları görüldü ve eksik H2 nedeniyle maç ortalaması boş kaldı. İzole PostgreSQL’de 1.971 kontrol geçti. Q3/Q4, maç sonu katılımı ve sonraki maç değiştiğinde tahmin kaydı aynı kaldı. H1 değiştiğinde girdi özeti değişti.

## Takım dakika dağıtımı ve referans tahminleri

`GET /api/models/second-half-minutes/games/{gameId}/baselines` beklenen pilot manifestiyle çalışır. Tek devre girdisi ve aday kadroyla üç referans üretir. Ham ve dağıtılmış süreler, kullanılan kaynak, geçmiş gözlem sayısı ve varsa tahmin yapılamama nedeni oyuncu ve takım düzeyinde görünür. Gerçekleşen süreler, üç tahmin de hesaplandıktan sonra aynı aday listesiyle bir kez okunur.

- **B0** H1 saniyesiyle başlar. H1 süresi sıfır olan, ilk beşte görünmeyen bir aday için geçmişte pozitif H2 süresi veya kayıtta `0:00` H1 katılımı varsa 120 saniye başlangıç değeri kullanılır.
- **B1** sabit sezon kaynağı ve ona bağlı önceki yıllık yayının kaynağından, kaynak maç gününden önceki son 10 uygun kadro gözlemini alır. Kapsamı doğrulanmış DNP sıfır olarak girer. Eksik süreler paydadan çıkar. En az beş geçerli gözlemde oyuncu ortalaması kullanılır. Daha az gözlemde geçmiş ilk beş sıklığından belirlenen benzer rolün önce takım, sonra lig ortalamasına yaklaşılır. Rol veya yeterli karşılaştırma verisi bulunamazsa B0 değeri `insufficient_history_b0` koduyla kullanılır.
- **B2** ham H1 ve ham B1 sürelerini birleştirir. Varsayılan H1 ağırlığı `0.5`, geçerli aralık `0–1`. Ağırlık `b2FirstHalfWeight` parametresinden okunur ve `exploratory_fixed` olarak işaretlenir. Kronolojik doğrulamayla ağırlık seçimi referans karşılaştırması aşamasına aittir. B1 geçmiş desteği yoksa B0, H1 bilinmiyorsa ve karışım geçmişe ağırlık veriyorsa mevcut B1 kullanılır. Geri dönüşler yanıttaki `source` alanında görünür.

Dağıtım her takımda toplamı 7.200 saniyeye, oyuncu değerlerini 0–1.440 saniyeye sınırlar. Ham sürelerden kareli sapması en düşük dağıtımı bulur ve tam saniyelere çevirirken toplamı korur. Eşit kesirlerde oyuncu kimliği sıra belirler. Aday olmayan oyuncular sabit sıfır alır. Beşten az aday varsa veya bir adayın ham süresi belirlenemiyorsa takım için tahmin ve toplam boş kalır. Geçerli takım sonuçları ayrı okunabilir.

`1231` ve `1403` maçlarında API üç referans için de iki takımın bütçesini tam doldurdu. `1231` maçında Jordan’ın ham B0 tahmini 120 saniyeydi. `1403` öncesi ham B1 tahmini, son 10 uygun kadro gözlemindeki dokuz DNP sıfırını dahil ederek 30,7 saniye oldu. B2 ağırlığı değiştiğinde yalnız B2 sonucu değişti. İzole PostgreSQL’de 1.990 kontrol ve bağımsız dağıtım testinde 416 kontrol geçti.

## Model koşusu ve iş takibi

`POST /api/models/second-half-minutes/runs` 2023–24 pilotunun veya 2024–25 doğrulamasının sabit veri setiyle bir tarih aralığı ya da o aralıktaki tek maç için koşu açar. Başlangıçta maç envanteri, kaynak ve kart manifestleri, hesaplama sürümleri, replay modu ve B2 ağırlığı koşuyla kaydedilir. Aynı istek anahtarı ve aynı seçimler aynı koşuyu döndürür. Ayar değişince yeni istek anahtarı kullanılır. Arşivden yeniden kurma modu desteklenir. Zamanı doğrulanmış modu isteyen istek veri eksiği nedeniyle reddedilir.

Worker maçları kaynak günü ve maç kimliği sırasıyla işler. Devre girdisi, adaylar ve üç referans tahmini ayrı bir veritabanı işleminde kaydedildikten sonra gerçekleşen süreler okunur. Tahmin kaydı tamamlanmışsa kesinti sonrası iş doğrudan skor aşamasından devam eder. İki dakikalık iş sahipliği maçın kayıt noktalarında yenilenir. İş başka bir worker’a geçtiğinde eski worker sonuç yazamaz. İptal tamamlanmış maçları ve kaydedilmiş tahminleri korur. Yeniden deneme aynı koşu ve ayarlarla devam eder. İnceleme gibi nedenlerle atlanan maçlar koşu listesinde kalır.

Koşu ve maç listeleri sayfalanır. Maç ayrıntısında son skor veya `scoreRevision` ile önceki bir sürüm okunabilir. `POST /api/models/second-half-minutes/runs/{runId}/games/{gameId}/rescore` kaydedilmiş tahmini kullanır. Q3/Q4 hedefi, kapsamı ya da inceleme durumu değiştiyse yeni skor sürümü ekler. Aynı gerçekleşen veri için istek tekrarlanırsa son sürümü döndürür.

`20261110192931_AddSecondHalfMinutesRuns` migration’ı `ml` şemasına koşu, maç ve skor sürümü tablolarını ekler. Yerel geliştirme veritabanına uygulandı ve üç tablonun boş olduğu doğrulandı. Worker normal API başlatmasında çalışır. Gerekirse `SecondHalfMinutes:WorkerEnabled=false` ile kapatılabilir. UI akışı 09. adımdadır.

İzole PostgreSQL’de 2.007 kontrol geçti. Bunlar eşzamanlı koşu açma, etiket okunmadan tahminin kaydedilmesi, iş sahipliği süresi dolduğunda devralma, eski worker’ın yazamaması, iptal, aynı koşuyla yeniden deneme ve skor revizyonu senaryolarını kapsadı. Ayrı HTTP denetiminde 37 kontrol geçti.

## Referans koşularının UI akışı

**Modeller → İkinci yarı süreleri → Referans koşuları** ekranı, 2023–24 pilotunu ve ön kontrolden gelen yayımlanmış kart setini kullanır. Tek maç, açılış haftası ve özel aralık seçilebilir. Ön kontrol maç ayrıntısındaki **Bu maç için koşu hazırla** düğmesi formu o maçla açar. Zamanı doğrulanmış mod seçildiğinde, seçili kapsamda doğrulanmış maç sayısı ve eksik devre veya kadro kanıtı görünür. Arşivden yeniden kurma ayrı mod olarak seçilebilir.

Seçili koşu ve maç URL’de kalır. Koşu durumu aktifken otomatik yenilenir. Koşu geçmişi önceki çalışmaları açar ve maç listesi sonuçlanmamış ya da atlanan maçları da gösterir. Kullanıcı aktif koşuyu iptal edebilir veya iptal edilmiş ya da başarısız koşuyu yeniden deneyebilir. Maç ayrıntısı, tahmin kaydını ve gerçekleşen süre durumunu ayrı gösterir. B0, B1 ve B2 tahminleri, Q3+Q4 toplamı ve kaydedilmiş mutlak hatalar dakika:saniye olarak yan yana okunur. Aday dışı oyuncular ve varsa önceki skor sürümleri aynı ayrıntıdan açılabilir.

204 UI testi ve üretim derlemesi geçti. Chromium’da sentetik API ile tek maç ve haftalık koşu, ön kontrolden maç seçimi, otomatik ilerleme, yenileme sonrası aynı sonuç, atlama ve eksik etiket nedenleri, yeniden deneme ve doğrulanmış modun engellenmesi doğrulandı. Ayrı sonuç bileşeni denetiminde skor sürümleri ve kayıtlı sıfır ile eksik süre ayrımı da doğrulandı.

## Referans karşılaştırması ve kabul eşikleri

**Modeller → İkinci yarı süreleri → Referans raporu** ekranı kayıtlı açılış haftasını, 2023–24 pilotunu, 2024–25 doğrulamasını ve kabul eşiklerini gösterir. `GET /api/models/second-half-minutes/reference-report?version=reference-v1` uygulamayla yayımlanan sabit raporu döndürür. `GET /api/models/second-half-minutes/runs/{runId}/reference-report` tamamlanmış tek koşuyu, varsa son skor revizyonuyla özetler. Raporun önizlemesi ve ağırlık taraması kayıtlı koşuları salt okunur işlemlerle karşılaştırır. Sabit rapor ilk skor revizyonunu kullanır. Kapsam kimliği maç listesini, durumları, kullanılan skor revizyonunu, gerçekleşen veri ve tahmin girdisi özetlerini bağlar. Koşu kimlikleri ve manifestler raporda saklanır. [Sürüm kaydı](../verification/second-half-minutes-reference-v1.json).

İlk rapor 24–30 Ekim 2023’teki 51 maçlık `ee224989-f77f-4466-8f8b-54e09b55b2d9` koşusuyla başladı. Oyuncu başına MAE B0’da 160,18, B1’de 215,34 ve %50 H1 ağırlıklı B2’de 167,71 saniye çıktı. Üç yöntem 51 maçın tamamında aynı 1.422 oyuncu-maç kaydında karşılaştırıldı. Ardından %50 H1 ağırlığı korunarak 2023–24 pilotunun 1.230 maçlık envanteri tamamlandı. Altı inceleme ve üç geçersiz H2 etiketi dışında 1.221 maçta 31.478 oyuncu-maç ortak skora girdi.

2024–25 için yayımlanmış kart seti `#3` ve 2023–24 yıllık referans yayını `#2` kullanıldı. 22 Ekim 2024–15 Ocak 2025 ağırlık seçimine ayrıldı. 597 maçın 593’ü ortak skora girdi. H1 ağırlığı `%0`, `%25`, `%50`, `%75` ve `%100` olduğunda B2 MAE sırasıyla 206,80, 188,94, 176,67, 170,70 ve 171,71 saniye oldu. En düşük oyuncu MAE’si %75’te görüldü. Eşitlikte %50’ye en yakın, yakınlık da eşitse düşük ağırlık öncelikli. %75 H1 ve %25 geçmiş karışımı sabitlendikten sonra 16 Ocak–13 Nisan 2025 karşılaştırma koşuları açıldı. Rapor doğrulama aralığının tamamını sabit maç kataloğuyla eşleştirir ve geç koşuların seçilen ayarla açıldığını denetler.

Oyuncu MAE her aday satırına eşit ağırlık verir. Maç MAE önce maç içindeki aday hatasını ortalar, sonra maçlara eşit ağırlık verir. ±2 dakika oranı mutlak hatası en fazla 120 saniye olan satırların payıdır. Yanlılık, tahmin eksi gerçekleşen sürenin ortalamasıdır. P90, aday mutlak hatasının 90. yüzdeliğidir. Aday dışında kalan gerçekleşen Q3+Q4 saniyeleri, oyuncu ve maç kapsamıyla birlikte ayrıca sayılır. Haftalık dilimler kaynak tarihinin pazartesi başlangıcını kullanır. Oyuncu dilimlerinde ilk beş, yedek, ilk beş bilgisi bilinmeyen, H1 süresi sıfır ve beşten az geçerli geçmiş gözlemi olan oyuncular yer alır.

| Dönem | Ortak maç / envanter | Oyuncu-maç | B0 MAE (sn) | B1 MAE (sn) | B2 MAE (sn) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Pilot açılış haftası, %50 H1 | 51 / 51 | 1.422 | 160,18 | 215,34 | 167,71 |
| Pilot sezon, %50 H1 | 1.221 / 1.230 | 31.478 | 183,07 | 210,26 | 180,35 |
| Doğrulama geç bölüm, %75 H1 | 630 / 633 | 15.831 | 180,93 | 207,88 | 174,04 |

Geç bölümde B2 en düşük oyuncu MAE’sini verdi. B0’a göre fark 6,89 saniye ve göreli iyileşme %3,81. ±2 dakika oranı B0’da %49,42, B1’de %37,46 ve B2’de %48,41. Geç bölümde üç maçın H2 etiketi süre eşiğini aştı. 630 ortak maçta aday dışında doğrulanmış H2 süresi sıfır. Erken ve geç bölüm birlikte 1.223/1.230 arşiv ön kontrolüne uygun maç verdi. Zamanı doğrulanmış replay kapsamı 0/1.230.

`reference-v1` için yeni model en güçlü referans B2’ye göre ortak oyuncu MAE’sini en az %5 düşürmeli ve maç günü bazında eşleştirilmiş blok bootstrap’ında %95 güven aralığı bütünüyle iyileşme yönünde kalmalı. Envanterin en az %98’i skora girmeli ve ölçülebilen Q3+Q4 saniyelerinin en az %99’u aday kadroda kapsanmalı. Bu iki alt sınır geç bölümün gözlenen oranları tam yüzdeye aşağı yuvarlanıp bir yüzde puan pay bırakılarak belirlendi. En az 100 oyuncu-maç içeren ilk beş, yedek, H1 süresi sıfır ve az geçmiş dilimlerinin her birinde MAE artışı en fazla 15 saniye olabilir. P10–P90 aralığı hedefi %80 gerçekleşen kapsama, tolerans ±5 yüzde puanı. Bütün geçerli tahminler oyuncu ve takım süre sınırlarına uymalı ve sızıntı denetimlerinden geçmeli. Eşikler yeni modeli değerlendirmek için kaydedildi.

2025–26 sezonu bağımsız son test için kapalı tutuldu. Bu adımda ek migration gerekmiyor. Arşiv rekonstrüksiyonunda B1 geçmişi sabit kaynak ve snapshot kimlikleriyle bellekte artımlı okunur. Aynı tarih veya daha eski bir tarih tekrar istendiğinde yalnız hedef maç gününden önceki en fazla on gözlem döndürülür.
