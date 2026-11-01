# Tarihsel oyuncu-gün veri sözleşmesi

Tarih: 29 Ekim 2026

Durum: [Tarihsel veri seti checklist'inin](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 1. görevinin sözleşmesi. Hesap kuralları mevcut saf hesaplayıcıyla eşleştirilmiştir. Bu belge yeni bir hesaplayıcı, üretim servisi, API veya UI eklemez. Sayısal saklama eşlemesi ve veritabanı altyapısı [2–3. görevlerin şema belgesinde](tarihsel-oyuncu-veri-seti-veritabani.md) açıklanır.

Dayanak: [saf hesaplama](oyuncu-kartlari-saf-hesaplama.md), [günlük üretim](oyuncu-kartlari-gunluk-uretim-yonetimi.md), [oyuncu kartları planı](../plans/oyuncu-kartlari-gelistirme-plani.md).

## 1. Kayıt birimi ve kullanım

Bir kayıt, **belirli veri seti sürümündeki bir oyuncunun belirli maç günü başlamadan önceki hedef sezon geçmişidir**. Mantıksal benzersizlik anahtarı `(DataSetId, PlayerId, AsOfDateExclusive)` olur. Aynı gün iki farklı maçın ihtiyacı olan aynı oyuncu durumu bir kez saklanır. Maç/oyuncu model örneği sonradan bu kayda kimlikle bağlanabilir.

Örneğin hedef sezon `SeasonEndYear=2024` ise 2023–2024 sezonundan söz edilir. Veri seti, 2022–2023'ün (`SeasonEndYear=2023`) seçilmiş **tam yayımlanmış annual manifest'ine** bağlanır. Bu yayın sonradan başka bir yayınla değiştirilmez. Önceki sezon kartı ortak referanstır; günlere kopyalanmaz ve hedef sezonun gerçek sayımlarına eklenmez.

Günler NBA kaynak takvimindeki doğrulanmış normal sezon maç günleridir. Lig genelinde maç olmayan takvim günleri için aynı verinin yeni kopyası üretilmez. Bir oyuncunun o gün maçı olması gerekmez: o günün oyuncu evrenindeyse kaydı hazırlanır. Review dışlaması maç gününü takvimden kaldırmaz.

Bu katman maç öncesi geçmişi hazırlar. Analiz edilen maçın H1 gözlemleri gelecekteki model örneğinin ayrı girdisidir; aynı maçın H2 gerçekleşen değerleri ayrı hedefidir. Hedef maçın bu iki bölümü de geçmiş oyuncu-gün sayımlarına katılmaz.

## 2. Zaman ve bilgi sınırı

Bir `D=AsOfDateExclusive` için sayısal geçmişin koşulu şudur:

```text
g.PlayerId == PlayerId
g.SeasonEndYear == TargetSeasonEndYear
g.IsFinal
g.CountsTowardRegularSeason
g.GameType == "regular_season"
g.GameDate < D
g review politikasınca sayısal kullanıma açık
```

`GameDate`, kaynağın tarihidir; UTC veya Türkiye gününe dönüştürülmüş maç bitiş saati değildir. `D` gününün bütün maçları aynı gün başı geçmişini kullanır. Gün içindeki ilk maçın sonucu o günün sonraki maçının oyuncu kartına eklenmez. `GameId`, bilinmeyen maç bitiş sırasının yerine kullanılamaz.

Tam sezonun ortak frozen kaynağı gelecekteki maçları içerebilir. Bu kaynak mevcut tamamlanmış sezon `CardInputSnapshot` ham girdisini yeniden kullanabilir; **hedef sezonun annual hesap sonucunu** erken günün kartına veya prior'ına dönüştürmez. Hedef sezonun raw snapshot'ı ile önceki sezonun annual kartı iki farklı bağımlılıktır. Kaynak okuma/adaptör katmanı hem maçları hem oyuncu evrenini **aynı sıkı tarih sınırıyla** seçmelidir. Gelecek maçlar günün örneklem sayısı, son gözlem tarihi, takım dönemi, form penceresi veya kalite/dışlama sayımlarında görünemez.

Tarihsel kaynak bugün yakalandığında `SourceCapturedAt` ve annual `PublishedAt` bugünkü teknik zaman olabilir. Bu veri seti, belirtilen tarih kesimiyle **bugün yeniden kurulmuş geçmiş durumudur**; çıktının o tarihte gerçekten yayımlandığının veya kaynak düzeltmelerinin o tarihte bilindiğinin kanıtı değildir. Kaynak/review sürümü açık tutulur; elde bulunmayan eski yayın zamanı uydurulmaz. Tarihsel veri düzeltmelerinin etkisi yeni kaynak/veri seti sürümüyle incelenebilir.

## 3. Günün oyuncu evreni

Günün evreni iki kümenin birleşimidir:

```text
U(D) = seçilmiş önceki annual yayındaki oyuncular
       ∪ hedef sezonda GameDate < D olan canonical roster gözlemlerinin oyuncuları
```

**1 Kasım 2026 güncel karar — v2:** Roster kimliği gözlemi yalnız dahil maçlardaki `Played`, `DidNotPlay`, `DidNotDress`, `Inactive`, `Unknown` durumlarını kapsar. Review maçlarının istatistikleri ve kadro kimlikleri tamamen dışlanır; bu maçta ilk kez görülen kimlik geçmiş evrenine eklenmez. Maç/tarih/dışlama kanıtı denetim için saklanır. Eski `historical-player-day-v1` kaynaklarında dışlanan roster kimliklerinin korunması sürer; eski kayıtlar yeniden yorumlanmaz. [Tam dışlama politikası ve uygulaması](tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md).

Sezonun bütün oyuncularının veya bugünkü takım/depth chart listesinin erken günlere eklenmesi yasaktır. Örneğin önceki annual yayında olmayan ve hedef sezonda ilk kez `D` gününde görülen oyuncu, o günün önceden hazırlanmış evreninde bulunmaz. Gelecekte hedef maç H1 girdisinde ortaya çıkarsa model örneği bu durumu açıkça **geçmiş oyuncu-gün kaydı yok** olarak ele alır; sonraki maçlarından geriye istatistik taşınmaz. Oyuncu sonraki maç günlerinin evrenine girebilir.

Annual yayında bulunan fakat hedef sezonda henüz gözlenmeyen oyuncu için kayıt vardır ve hedef sezon geçmişi boştur. Annual manifest'in tamlığı her yeni oyuncu için annual kart bulunmasını gerektirmez; yayın tamken kişisel referansın eksik olması geçerli bir durumdur.

## 4. Ortak sürüm ve oyuncu-gün alanları

Aşağıdaki adlar kavramsal veri sözleşmesidir; fiziksel tablo/kolon adları şema belgesinde belirlenir. Bir alanın oyuncu-gün çıktısında bulunması aynı değerin her satıra fiziksel kopyalanmasını gerektirmez. Ortak metadata set/kaynak kaydından birleştirilebilir.

| Alan | Tip | Anlamı / mevcut eşleme |
| --- | --- | --- |
| `DataSetId` | `long` | Seçilen değişmez tarihsel set sürümü; kayıtlar ve model okuması bu kimliğe bağlanır |
| `PlayerDayId` | `long` | Tek oyuncu-gün kaydının kalıcı kimliği |
| `SeasonSourceId` | `long` | Bütün günlerin ortak kullandığı dondurulmuş sezon kaynak sürümü |
| `PlayerId` | `long` | Canonical oyuncu kimliği; ad değişikliği anahtarı değiştirmez |
| `TargetSeasonEndYear` | `int` | `DailyStateResult.TargetSeasonEndYear` |
| `AsOfDateExclusive` | `DateOnly` | `DailyStateResult.AsOfDateExclusive`; yalnız daha eski maçlar |
| `ReferencePublicationId` | `long` | Hedef yılın tam olarak bir önceki sezonundan seçilen full annual yayın; set içinde sabit |
| `AnnualCardId` | `long?` | Oyuncunun bu yayındaki kartı; oyuncu yayında yoksa `null` |
| `ReferenceSeasonEndYear` | `int?` | `DailyStateResult.ReferenceSeasonEndYear`; kişisel kart yoksa `null` |
| `ReferenceStatus` | `string` | `available` veya `annual_reference_missing`; yayın varlığıyla kişisel kart/oran varlığı ayrılır |
| `ProfileId`, `ProfileVersion` | `long`, `string` | Sürüm kaydına bağ ve hesap anlamı; mevcut günlük profil `daily-state-v2` |
| `CalculatorVersion` | `string` | Mevcut `player-cards-calculator-v1`; farklı sayısal kural yeni sürümdür |
| Kaynak/set/sonuç hash bağları | `string` | Kaynak sürümü, gün/oyuncu hesap bağımlılığı ve sonuç için kararlı doğrulama bağları; fiziksel `SourceHash`/`DatasetHash`/`ResultHash` alanları şemada eşlenir, hepsi aynı şey değildir |
| `CalculatedAt` | `DateTimeOffset` | Teknik hesaplama zamanı; geçmiş bilginin erişilebilirlik zamanı değildir |
| `Status` | `string` | Aşağıdaki hesap/veri durumlarından biri |
| `DaysSinceLastObservation` | `int?` | Son dahil edilmiş hedef sezon roster gözleminden `D` gününe takvim gün farkı |
| `DaysSinceLastParticipation` | `int?` | Son dahil edilmiş oynanan maçtan `D` gününe takvim gün farkı |
| `SeasonToDate` | `CardWindowSummary` | Hedef sezon prefix'inin tamamı; annual sayımlar eklenmez |
| `Windows` | `5/10/20 → CardWindowSummary` | Üç ayrı yakın geçmiş penceresi |
| `Differences` | `CardWindowDifference[]` | Aynı günün 5–10, 10–20, 5–20 karşılaştırmaları |
| `TeamStints` | `CardTeamStint[]` | Yalnız geçmiş gözlemlerden kurulan takım dönemleri |
| `Issues` | `CardIssue[]` | Kod ve varsa metrik/maç/scope bilgisi |
| `Coverage` | `CardSeasonCoverage` | O günün prefix'ine ait dahil/dışlanmış kapsam ve politika |

Annual kartın **kimliği ve sonuç hash'i** hesap bağımlılığıdır. Bugünkü latest annual kartının okunması veya yalnız oyuncu/yıl eşleşmesi yeterli değildir. Kişisel annual eksikliği de ayrı dependency olarak temsil edilir. Yayın, profil, kaynak veya kurallar değişirse mevcut set sessizce güncellenmez.

## 5. Pencere ve yarı sözleşmesi

Her oyuncu-gün için dört özet vardır: `SeasonToDate`, `Windows[5]`, `Windows[10]`, `Windows[20]`. Her özet H1 ve H2 taşır. H1=Q1+Q2, H2=Q3+Q4; uzatma ve scope-0 tam maç satırı yarılara eklenmez.

| `CardWindowSummary` alanları | Anlamı |
| --- | --- |
| `WindowSize`, `HalfLife` | Sezon özetinde `null/null`; yakın pencerelerde `5/5`, `10/10`, `20/20` |
| `GamesObserved`, `RosterGameIds` | Sezon/pencere içindeki dahil edilmiş roster gözlemleri; pencerede en çok N |
| `GamesPlayed`, `PlayedGameIds` | Oynadığı doğrulanmış maçlar; ayrı listede en çok N |
| `GamesParticipationKnown` | Roster listesinde katılımı kullanılabilir gözlem sayısı |
| `FirstObservedDate`, `LatestObservedDate`, `LatestPlayedDate` | İlgili listenin tarih desteği; boş liste için `null` |
| `Participation` | Bilinen roster katılımında oynanan/kadrosu gözlenen oranı; DNP bilinen hayırdır, unknown bilinmeyendir |
| `StarterFrequency` | Oynanan maçlarda ilk beş bilgisi bilinenler içindeki ilk beş oranı |
| `Halves[H1]`, `Halves[H2]` | Ayrı `Metrics`, `Shooting`, `Ratios`, `Issues` |
| `H2TimeShare` | Eşleşen bilinen sürelerden H2 saniye / (H1+H2 saniye); uzatma hariç |

Oynanan maç ve roster listeleri aynı liste değildir. Örneğin 5 roster gözleminin üçü DNP olabilir; son 5 oynanan maç daha eski tarihlere uzanabilir. Her liste kendi sıra ve ağırlıklarını kullanır. Bir metriği eksik maçın yerine pencere dışında kalan daha eski maç eklenmez.

Pencerede en yeni gözlemin sırası `r=0` için `w(r)=2^(-r/N)` olur; N pencere uzunluğuna eşittir. Sezon özetinde bütün ağırlıklar 1'dir. Eksik metrik sıraları yeniden numaralandırmaz. Takvim arası ağırlığı kendiliğinden değiştirmez; gün farkı ayrı metadata'dır. Aynı oyuncu için aynı kaynak tarihinde birden fazla uygun gözlem varsa mevcut günlük hesap gibi belirsizlik hatası oluşur; `GameId` sırasıyla sonuç uydurulmaz.

## 6. Sayısal alan envanteri

Alan anahtarları mevcut [CardCalculationEngine](../../src/NbaBetMotor.Application/PlayerCards/CardCalculationEngine.cs) ile aynıdır. Aynı metrik her yarı ve her pencere için aynı anlama sahiptir. Kullanıcı gösterimi toplam ve maç başıdır; per-36 ve yaş eklenmez.

### 6.1 Temel sayımlar — `CardMetricSummary`

| Anahtar | Anlam / birim |
| --- | --- |
| `secondsPlayed` | Oynanan maç bazında saha süresi, saniye |
| `minutesPlayed` | Aynı sürenin dakika projeksiyonu: saniye / 60 |
| `fgm`, `fga` | Saha içi isabet/deneme |
| `fg2m`, `fg2a` | 2P isabet/deneme; aynı kaynak çeyrekte FG−3P olarak türetilir |
| `fg3m`, `fg3a` | 3P isabet/deneme |
| `ftm`, `fta` | FT isabet/deneme |
| `orb`, `drb`, `trb` | Hücum, savunma, toplam ribaund |
| `ast`, `stl`, `blk` | Asist, top çalma, blok |
| `tov`, `pf`, `pts` | Top kaybı, kişisel faul, sayı |
| `rosterMinutesPlayed` | Ayrı roster örnekleminde bilinen katılıma ait dakika; doğrulanmış oynamama sıfır katkı verebilir |

Her metrik şu alanları taşır: `Total`, `PerGame`, `ValidGames`, `MissingGames`, `WeightedTotal`, `WeightedPerGame`, `WeightSum`, `EffectiveGames`. `PerGame`, yalnız o metriğin geçerli gözlem sayısına bölünür. `EffectiveGames=(Σw)²/Σ(w²)` ağırlıklı desteği açıklar; gerçek maç sayısının yerine geçmez.

### 6.2 Atış oranları — `CardShootingSummary`

Anahtarlar `ft`, `fg2`, `fg3` olur. Her biri `Raw: CardRatioSummary`, `SmoothedValue`, `AnnualReference`, `AnnualOnly`, `MissingReason`, `PriorAttempts` taşır. Oranlar 0–1 ölçeğinde saklanır; UI'da yüzde gösterimi 100 ile çarpılır.

```text
Raw.Value = Σeşleşen_isabet / Σeşleşen_deneme
Raw.WeightedValue = Σ(w × isabet) / Σ(w × deneme)
SmoothedValue = (Σ(w × isabet) + 20 × AnnualReference)
                / (Σ(w × deneme) + 20)
```

Referans aynı oyuncu, aynı yarı, aynı atış türünün önceki annual **ham** oranıdır. `PriorAttempts=20`; bu 20 deneme gerçek güncel toplama eklenmez. Annual kartın varlığı her yarı/türün oranının varlığını garanti etmez. Referans yoksa `SmoothedValue=null`, `MissingReason=annual_reference_unavailable`; güncel ham oran korunur. Oynanan gözlem olduğu halde hiçbir kullanılabilir isabet/deneme çifti yoksa veya yalnız bilinmeyen katılım varsa `current_shooting_unavailable` ile bilinmeyen korunur. Geçmiş boş veya yalnız doğrulanmış oynamama ise geçerli annual oranı `AnnualOnly=true` sağlayabilir. `0/0`, ham %0 değildir; ham oran `null` kalır.

### 6.3 Yardımcı oranlar — `CardRatioSummary`

| Anahtar | Pay / payda |
| --- | --- |
| `fg2AttemptShare` | 2PA / FGA; 2PA, 3PA, FGA aynı maskede bilinir |
| `fg3AttemptShare` | 3PA / FGA; aynı ortak maske |
| `ftAttemptRatio` | FTA / FGA; 1'i aşabilir |
| `efg` | (FGM + 0,5×3PM) / FGA; 1'i aşabilir |
| `astTov` | AST / TOV; payda sıfırsa oran `null` |
| `courtTimeShare` | Oyuncu yarı saniyesi / 1.440 |
| `teamFgaShare`, `teamFtaShare`, `teamFg3aShare` | Oyuncu / aynı maç ve yarıdaki takım denemesi; USG% değildir |

`Participation`, `StarterFrequency`, `H2TimeShare` da aynı oran tipini kullanır. Her oran `Value`, `WeightedValue`, `Numerator`, `Denominator`, `WeightedNumerator`, `WeightedDenominator`, `ValidGames`, `MissingGames` taşır. Pay ve payda aynı geçerli gözlemlerden gelir; maç yüzdelerinin aritmetik ortalaması alınmaz. Eksik takım paydası temel oyuncu metriklerini geçersiz kılmaz. Oyuncu denemesi takım denemesini aşıyorsa ilgili oran maskelenir ve sorun saklanır.

## 7. Rol, form, takım ve kalite

`Differences` içinde kısa/uzun çiftler `(5,10)`, `(10,20)`, `(5,20)` olur. `Scope=null` katılım/ilk beş/H2 süre payını, `H1/H2` ilgili yarının metriklerini ifade eder. Temel metrikler `perGame/weightedPerGame`, atışlar `ratio/weightedRatio/smoothedRatio`, diğer oranlar `ratio/weightedRatio` ile karşılaştırılır. `ShortValue`, `LongValue`, `Difference`, `RelativeDifference` ve destek durumu taşınır. Uzun değer 0 veya bilinmeyense göreli fark `null` olur.

Fark durumları öncelikle `insufficient_evidence`, sonra `partial_window`, sonra `partial_coverage`, aksi halde `available` olur. Bunlar otomatik gelişim/gerileme kararı veya model tahmini değildir. Dakika değişimi ve üretim değişimi ayrı okunabilir; toplam sayının artması tek başına yeteneğin arttığını kanıtlamaz.

Takım dönemleri `Sequence`, `FranchiseId`, `TeamSeasonIds`, `FirstObservedDate`, `LastObservedDate`, `GamesObserved`, `GamesPlayed` alanlarını korur. Yalnız prefix'teki geçmişten kurulur. Transfer eski istatistiği silmez; oyuncunun canonical kimliği değişmez. Güncel kadro geçmiş takım ilişkisini doldurmaz.

| Durum / kanıt | Yorumu |
| --- | --- |
| `Status=empty_current_season` | Oyuncunun dahil edilmiş hedef sezon gözlemi yok; geçmişten 0 performans uydurulmaz |
| `Status=no_played_games` | Dahil roster gözlemi var, oynadığı doğrulanmış maç yok |
| `Status=ready` | Oynanan geçmişten özet kurulabildi; bütün metriklerin eksiksiz olduğu anlamına gelmez |
| `Status=no_usable_history` | Yalnız review dışlamaları nedeniyle kullanılabilir gözlem kalmamış; boş sezonla aynı neden değildir |
| `ReferenceStatus=annual_reference_missing` | Setin annual yayını vardır; oyuncunun o yayında kişisel kartı yoktur |
| `Coverage.Status=complete` | Günün kaynak prefix'inde review dışlaması yok |
| `Coverage.Status=review_games_excluded` | Günün prefix'inde dışlanan maç var; oyuncuda kalmış geçmiş olabilir |
| `Coverage.Status=all_observed_games_excluded` | Oyuncunun gözlenen geçmişinin tamamı review nedeniyle dışlanmış |

`Coverage` alanları: `ReviewPolicy`, `SeasonGameCount`, `IncludedSeasonGameCount`, `ExcludedSeasonGameCount`, `IncludedPlayerGames`, `ExcludedPlayerGames`, `ExcludedPlayerGameIds`, `Status`. Burada “Season” sayımları bütün frozen sezonun sonuna kadar değil **o günün prefix'ine** aittir. `IncludedPlayerGames` dahil roster gözlemi sayısıdır; yalnız oynanan maç sayısı değildir. V2 hesap zarfındaki politika `exclude_review_games_v2` olur; hiçbir dışlanan roster kişiye atfedilmediği için dahili atıf sayısı 0 ve ID listesi boştur. Model/liste API'si geçmiş dışlama bulunan v2 gününde oyuncu dışlama sayısını **null/bilinmiyor** sunar; 0'ı kesin yokluk kanıtı saymaz. V1'in `exclude_pending_reviews_v1` ve kesin kişisel sayımları korunur. `KeepsApprovedData=true` olması pending/draft maçını her iki politikada da sayısal kullanıma açmaz.

Eksik değer `null`, gözlenen gerçek sıfır `0`, kurallı DNP sıfırı kanıtlı 0, review dışlaması ise örnekleme hiç katılmayan gözlemdir. Bunlar tek bir “eksik” veya “0” alanına sıkıştırılmaz. `CardIssue(Code, MetricKey?, GameId?, ScopeNo?)` açıklamayı taşır. `ready` hesap durumu, işin tamamlanması veya setin yayımlanması demek değildir; yayın kabulü daha sonraki görevdir.

## 8. Ne saklanır, ne türetilir?

| Bilgi | Sözleşmedeki yaklaşım |
| --- | --- |
| Sezonun ham sayımları, katılım/roster, kaynak/hash/review kanıtı | Ortak frozen kaynak sürümünde bir kez; her güne bütün geçmiş kopyalanmaz |
| Sabit annual manifest, profil ve kaynak bağımlılığı | Set düzeyinde sabit bağlar; kişisel annual kart kimliği oyuncu-günde nullable bağ |
| Sezon/5/10/20 H1/H2 metrik, ham/ağırlıklı/dengelenmiş oran ve destek | Hazır sayısal sonuç olarak kalıcı; model okurken pencere yeniden hesaplanmaz |
| Katılım/ilk beş/H2 süre payı, tarihler, gün farkları, durumlar | Hazır durum ve örneklem desteği olarak kalıcı |
| Yakın pencerelerin maç ID listeleri | Her listede en çok 5/10/20 ID; açık örneklem kanıtı olarak saklanır |
| Sezon özetinin bütün `PlayedGameIds`/`RosterGameIds` listeleri | Her oyuncu-günde tekrar saklanmaz; gerekirse ortak kaynaktan aynı oyuncu/`<D`/dışlama koşuluyla açıklama için okunur |
| Takım dönemleri, sorunlar ve kapsam açıklaması | Sınırlı açıklama metadata'sı; ortak kaynak satırlarını tekrar içermez |
| Pencere farkları | Hazır kaydedilmiş kısa/uzun değerlerden aritmetik okuma projeksiyonu; ham maç/pencere hesabı yeniden yapılmaz |
| Dakika özetleri | Mevcut hesaplayıcının `minutesPlayed` sonucu saniye özetiyle birlikte saklanır; aşağıdaki hassasiyet gerekçesi geçerlidir |
| UI dakika/yüzde biçimlendirmesi | Hazır dakika/0–1 oranının gösterimidir; saklanan sonucu değiştirmez |
| Temel sayımlardaki `PerGame` ve oran `Value` | Formülle yeniden kurulabilir olsalar da toplu okuma için hazır sonuç projeksiyonunda sunulur; orijinal pay/payda/destek de korunur |
| Oyuncu adı, takım adı, UI etiketi | Canonical kimlikten sunum; sayısal hesap bağımlılığı değildir |
| Hedef maçın ilk yarısı ve ikinci yarı hedefi | Oyuncu-gün durumunun dışında; sonraki model veri seti/bağlantı görevlerinde |

Saklama eşlemesinde bütün `DailyStateResult` JSON kopyası yazılmaz. Oyuncu-gün metadata'sı, `0=season` ve `5/10/20` pencereleri, her pencerenin H1/H2 tipli sayısal satırları kullanılır. Metrik/oran/isabet grupları toplu okumaya uygun kolonlarla saklanır; `IssuesJson` ve `TeamStintsJson` açıklama metadata'sıdır. `secondsPlayed`, `minutesPlayed` ve ayrı roster metriği `rosterMinutesPlayed` dahil envanterdeki 20 metrik korunur. Kavramsal `CardWindowSummary` liste alanlarının sunulabilmesi, sezonun bütün maç ID listesinin her güne kopyalanması gerekliliği doğurmaz.

Tipli sayısal projeksiyonlar aynı sürümlü hesap sonucundan üretilmelidir; ikinci bir formül ailesi geliştirilmez. Kaynak hash'i paylaşılırken oyuncu-gün `ResultHash`'i kendi sonucunu doğrular. Mevcut hesaplayıcı her gözlemin saniyesini `decimal` dakika değerine çevirip sonra özetlediği için, hazır saniye özetini sonradan 60'a bölmekle son basamaklarda farklılaşabilir. **Bu nedenle `minutesPlayed` özeti küçük ve bilinçli bir sayısal tekrar olarak ayrıca saklanır; mevcut sonucu birebir korur.** PostgreSQL `numeric` alanlarına daraltan ölçek/hassasiyet sınırı konmaz. Profil/formül değiştirilmez, sapma toleransıyla farklı sonuç kabul edilmez. Ham maç girdisi yine yalnız ortak kaynakta bir kez bulunur.

## 9. Somut kabul örnekleri

Aşağıdaki kimlikler ve maç sayımları sentetik açıklama örnekleridir. `A23` seçilmiş 2022–2023 full annual yayını; `S24` 2023–2024 frozen kaynağını kullanan set sürümüdür. Gerçek veri üretimi yapılmasını ifade etmez.

### 9.1 Hedef sezonun ilk günü

Oyuncu P1 `A23` içinde, `D=2023-10-24`; hedef sezonda `GameDate<D` gözlemi yok:

```text
DataSetId=S24, PlayerId=P1, TargetSeasonEndYear=2024, AsOfDateExclusive=2023-10-24
ReferencePublicationId=A23, AnnualCardId=P1'in A23 kartı
Status=empty_current_season, ReferenceStatus=available
SeasonToDate.GamesObserved=0, GamesPlayed=0
Windows[5/10/20].GamesObserved=0, GamesPlayed=0
Temel toplam/maç başı=null; ValidGames=0; maç listeleri=[]
Ham atış oranı=null; annual oran varsa SmoothedValue=annual oran, AnnualOnly=true
DaysSinceLastObservation=null; DaysSinceLastParticipation=null
```

Annual sezonun 70 maçını güncel sezona taşımak veya ilk gün sayı toplamını 0 diye performans etiketi yapmak yanlıştır. P1'in `D` gününde oynadığı maç bu kayda eklenmez.

### 9.2 Yeni oyuncu ve ilk gözlem

P2 `A23` içinde yok ve `2023-10-24` öncesinde hedef sezon roster gözlemi yok. İlk kez o gün H1'de görülüyor: `S24/P2/2023-10-24` önceden hazırlanmış kayıt olarak yoktur. İlgili model örneğinin geçmiş bağı eksik kalır; o günün veya geleceğin tam maç sonucu üzerinden geçmiş oluşturulmaz.

`D=2023-10-25` bir maç günü ve P2'nin önceki günkü final normal sezon roster gözlemi artık prefix'teyse P2 evrene girer. P2 oynadıysa `ready`, DNP ise `no_played_games` olur. Her iki durumda `ReferenceStatus=annual_reference_missing`, `AnnualCardId=null`; oynadıysa güncel ham değerleri kullanılabilir, annual dengelemesi `null` kalır.

### 9.3 Doğrulanmış DNP ve oynanan/roster farkı

P3'ün kesimden önce üç uygun gözlemi var: en yeni DNP, önceki iki maç Played. Yeterli sıfır/kapsam kanıtı bulunan DNP varsayımıyla:

```text
Status=ready
Windows[5].GamesObserved=3; Windows[5].GamesPlayed=2
RosterGameIds=[DNP, Played2, Played1]; PlayedGameIds=[Played2, Played1]
Participation.Value=2/3
Oynanan maç istatistikleri yalnız Played2/Played1'i kullanır
rosterMinutesPlayed DNP sıfırını kendi üç gözlem bazında değerlendirebilir
```

Yalnız bir DNP varsa `GamesObserved=1`, `GamesPlayed=0`, `Status=no_played_games`; oynanan maç metrikleri boş kalır. DNP kaydı `Unknown` ise bilinen oynamama gibi participation paydasına eklenmez ve kanıtsız sıfır üretilmez.

### 9.4 Az geçmiş ve alan eksiği

P4 hedef sezonda üç maç oynadı. Son 5/10/20'nin hepsinde aynı üç maç vardır; annual maçlar pencereyi tamamlamaz. Ağırlıklar N=5/10/20 için farklıdır; ham toplamlar aynı olabilirken ağırlıklı değerler farklı olabilir. Fark durumları veri varsa `partial_window` olur.

H1 `pts` iki maçta biliniyor, birinde eksikse `ValidGames=2`, `MissingGames=1`, `PerGame=bilinen_sayı_toplamı/2` olur. H1 süresi üç maçta da biliniyorsa sürenin desteği 3'tür. İsabeti bilinen ama denemesi eksik maç isabet oranının payına tek başına eklenmez. Bu örnek `ready` durumunun bütün alanlar tam demek olmadığını gösterir.

### 9.5 Sezon ortası ve geleceği dışlama

P5'in `D=2024-01-15` öncesinde 40 oynanan, 43 roster gözlemi var. `SeasonToDate` bu 43/40 desteği taşır. `Windows[5/10/20]` ayrı oynanan ve roster listelerinde son N'i seçer. `S24` kaynağında 15 Ocak ve sonrasındaki bütün sezon mevcut olsa da hiçbiri 15 Ocak kaydını etkilemez. `D` gününün sonuçları ilk sonraki maç gününün prefix'ine katılabilir.

### 9.6 Review nedeniyle kullanılabilir geçmiş kalmaması

P6'nın `D` öncesindeki tek roster gözlemi pending-review maçındadır. **V2'de** bu kimlik gözlemi kullanılmaz. P6 önceki sabit yayında yoksa o günün oyuncu evreninde bulunmaz; varsa `empty_current_season` olarak yalnız referansı vardır. Oyuncu bazındaki dışlama sayısı bu prefix'te API'de `null`, UI'da `Bilinmiyor` olur; sıfır/DNP veya doğrulanmış `no_usable_history` sayılmaz. İlk dahil maçından sonraki kesimde güncel geçmişi görünür. **V1'de** eski `no_usable_history / ExcludedPlayerGames=1 / all_observed_games_excluded` davranışı korunur. Her iki sürümde aynı gün ve gelecek review maçı erken günün kalite bilgisine eklenmez.

## 10. Uygulama koduyla eşleme ve kapanış sınırı

| Mevcut tip/kod | Bu sözleşmedeki karşılığı |
| --- | --- |
| [PlayerCardInputs.cs](../../src/NbaBetMotor.Application/PlayerCards/PlayerCardInputs.cs) | Canonical oyuncu-maç, katılım ve dönem girdileri; null/sıfır ayrımı |
| [PlayerCardResults.cs](../../src/NbaBetMotor.Application/PlayerCards/PlayerCardResults.cs) | `DailyStateResult`, özetler, farklar, kapsam, sürüm parametreleri |
| [DailyStateCalculator.cs](../../src/NbaBetMotor.Application/PlayerCards/DailyStateCalculator.cs) | Oyuncu, sezon, `<D` filtresi, kişisel annual uyumu, pencere ve gün farkları |
| [CardCalculationEngine.cs](../../src/NbaBetMotor.Application/PlayerCards/CardCalculationEngine.cs) | Kesin metrik adları, ayrı pencereler, ağırlıklar, eşleşen pay/payda, dengeleme ve farklar |
| [CardPersistenceStore.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/CardPersistenceStore.cs) | Mevcut günlük sonuca review coverage/issue ve `no_usable_history` eklenmesi |
| [DailyCardManifestBuilder.cs](../../src/NbaBetMotor.Infrastructure/PlayerCards/DailyCardManifestBuilder.cs) | Annual + yalnız gözlenmiş prefix oyuncu evreni; kaynak/katalog önkoşulları |

Görev 1'in çıktısı alanlar, tarih/evren sınırı, hesap ve kalite anlamı ile ilk gün/yeni oyuncu/DNP/az veri/orta sezon/review kabul örnekleridir. Yeni toplu hesaplama bu sözleşmeye ileride uyar; bu belge mevcut günlük snapshot kurallarını gevşetmez veya günlük üretimi tarihsel toplu üretim tamamlanmış gibi göstermez.
