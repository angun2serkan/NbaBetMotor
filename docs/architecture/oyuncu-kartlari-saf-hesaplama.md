# Oyuncu kartlarında saf hesaplama mantığı

Tarih: 28 Ekim 2026

Durum: Oyuncu kartları geliştirme planının 3. adımında eklenen saf C# hesaplama altyapısının teknik açıklaması. Girdiler, public hesap çağrıları ve davranışlar uygulama koduyla eşleştirilmiştir. Doğrulama kapsamı bölüm 13'tedir; bu belge veritabanında kart üretildiğini, API/cron kurulduğunu veya model başarısı ölçüldüğünü iddia etmez.

Dayanak: [Oyuncu kartları geliştirme planı](../plans/oyuncu-kartlari-gelistirme-plani.md).

Günlük yönetim teslimi (28 Ekim 2026): `daily-state-v2`, v1 sayısal kurallarını ve aynı tarih belirsizliği davranışını korur; kalıcı sonuçlara frozen dışlama/kapsam metadata'sı ekler. UI'dan kontrollü üretim, kaynak hazırlığı ve testler [günlük üretim yönetimi belgesindedir](oyuncu-kartlari-gunluk-uretim-yonetimi.md). Gerçek günlük kayıt üretilmedi.

5. adım güncellemesi: annual çıktı artık `season-card-v3`; review dışlama/kapsamı v2, aynı gün farklı roster gözlemlerinin yıllık toplamda desteklenmesi v3 ile sürümlendi. Formüller aynı kaldı; daily recency aynı gün sırası belirsiz çoklu gözlemi reddetmeye devam eder. Gün içi sıra bilinmeyen annual takım dönemleri açıklamalı boş bırakılır. Son test sayısı 97 saf kontroldür; gerçek üretim ve ek kurallar [sezon üretimi belgesindedir](oyuncu-kartlari-sezon-uretimi.md).

## 1. Bu aşamanın yaptığı iş

Hesaplama altyapısı, kendisine verilen oyuncu geçmişini H1/H2 profillerine dönüştürür. Önceki tamamlanmış sezon için sabit sezon kartı; hedef sezonun belirli bir gününden önceki maçlar için günlük durum hesaplar. Günlük durumda son 5/10/20 maçın ham ve ağırlıklı özetleri, aynı pencerelerde rol/form farkları ve önceki sezonun ham isabet oranıyla dengelenmiş ayrı bir isabet profili bulunur.

Temel sayımlar toplam ve maç başı değerlerle temsil edilir. Süre saniye olarak saklanır; dakika gösterimi saniyenin 60'a bölünmesidir. 36 dakika başına özellik, yaş, gizli güç puanı veya gelecekteki maça ait tahmin üretilmez.

Bu aşama bir veritabanı okuyucusu, iş kuyruğu veya yayın servisi değildir. Hesaplayıcıya aynı değerler ve aynı sözleşme verildiğinde aynı sonuç üretilmesi amaçlanır. Kaynakların indirilmesi, review kurallarına uygun verinin okunması, snapshot saklanması ve sonuçların yayınlanması sonraki adımların sorumluluğudur.

```mermaid
flowchart LR
    A[İzinli geçmiş gözlemler] --> B[Alan ve katılım doğrulaması]
    B --> C[Q1+Q2 → H1 / Q3+Q4 → H2]
    C --> D[Sabit sezon özeti]
    C --> E[Günlük hedef sezon geçmişi]
    E --> F[Son 5 / 10 / 20]
    F --> G[Ham ve ağırlıklı metrikler]
    D --> H[Aynı yarı ve atış türünde referans]
    G --> I[Günlük dengeleme ve pencere farkları]
    H --> I
```

## 2. Saf hesaplama sınırı

Saf hesap, kendisine verilen değerler üzerinde çalışır. Saat okumak, ağ isteği yapmak, EF üzerinden sorgu çalıştırmak, DI içinden repository bulmak veya bir sonucu kaydetmek hesap formülünün parçası değildir. Özellikle "bugün" kavramı hesaplayıcı içinde kendiliğinden belirlenmez: hedef sezon ve kaynak takvimindeki kesim günü çağrının açık girdileridir.

Bu ayrımın üç sonucu vardır:

1. Küçük, anlaşılır fixture'larla kurallar veritabanı kurulmadan doğrulanabilir.
2. Geçmiş tarih için aynı frozen girdiyle yeniden hesap yapılabilir.
3. Sonraki veri erişimi ve yayın katmanları hesap kurallarının ikinci bir kopyasını yazmak zorunda kalmaz.

Hesap sonucu, kaynak verinin tam olduğuna veya bütün sezonun kapandığına dair tek başına kanıt değildir. Bu kontrollerin kanıtı ileride capture ve yayın manifest'inde saklanacaktır. Hesaplayıcının kendi girdisini doğrulaması, bütün NBA kaynağının eksiksiz olduğunu doğrulaması anlamına gelmez.

Çağrı noktaları `NbaBetMotor.Application.PlayerCards` namespace'i içindedir:

```csharp
ScopeProjector.Project(CardGameInput game)

new SeasonCardCalculator().Calculate(
    long playerId,
    int seasonEndYear,
    IEnumerable<CardGameInput> games,
    bool isSeasonClosed)

new DailyStateCalculator().Calculate(
    long playerId,
    int targetSeasonEndYear,
    DateOnly asOfDateExclusive,
    IEnumerable<CardGameInput> games,
    SeasonCardResult? annualReference = null)

PlayerCardEvolution.Compare(IEnumerable<SeasonCardResult> cards)
```

Bunlar C# çağrılarıdır; HTTP endpoint'i değildir. Ortak iç mekanizma [CardCalculationEngine.cs](../../src/NbaBetMotor.Application/PlayerCards/CardCalculationEngine.cs) içindedir; hesap sıralaması, pencereler, eşleşen paydalar ve fark üretimi burada paylaşılır. Mevcut dashboard sorguları bu hesap için yeniden tanımlanmamıştır.

## 3. Gözlemin taşıdığı bilgi

Oyuncu geçmişinin anlamlı bir gözlemi en az oyuncu, maç, sezon, kaynak maç tarihi ve maçtaki takım/franchise bağlamını taşır. İstatistiklerin yanında katılım, ilk beş bilgisi, dönem kapsamı ve verinin kullanılabilirliği de gerekir. Yalnız sayımlardan oluşan bir dizi, gerçek sıfır ile eksik kaydı ayırmaya yetmez.

Kaynak sayımları nullable olmalıdır: `null`, bilinmeyen veya kullanılmasına izin verilmeyen değerdir. `0`, gözlenen gerçek sıfır veya açık katılmama kanıtından kurallı biçimde üretilen sıfırdır. Bu ayrım hesap sonuçlarının örnekleminde de korunur.

Girdide yaş/doğum tarihi bulunmasına ihtiyaç yoktur. Güncel depth chart pozisyonu, manuel kart yerleşimi veya bugünkü takım bilgisi geçmiş maçların rolünü tamamlayan bir kestirme değildir. Maçtaki takım ilişkisi o maçın kendi gözleminden gelir.

Uygulamanın açık girdi tipleri [PlayerCardInputs.cs](../../src/NbaBetMotor.Application/PlayerCards/PlayerCardInputs.cs) içindedir:

| Tip | Taşıdığı bilgi |
| --- | --- |
| `CardStats` | Saniye ve nullable temel sayımlar; iki sayılık alanlar projeksiyonda yeniden türetilir |
| `CardPeriodInput` | Kaynak scope numarası, `HasCompleteCoverage`, nullable `Participated`, oyuncu ve isteğe bağlı takım sayımları, kaynak sorunları |
| `CardGameInput` | Oyuncu/maç/sezon/tarih/franchise/takım kimliği, tam maç katılımı, nullable ilk beş, dönem listesi ve final/normal sezon bağlamı |
| `CardIssue` | Sorun kodu ve varsa metrik, maç, scope bilgisi |
| `ProjectedCardHalf` | H1/H2 sayımları, ayrı takım sayımları, yarı katılımı, kapsanan dönem ve türetilmiş sıfır sayısı, sorunlar |

Girdi koleksiyonları alınırken kopyalanıp salt okunur koleksiyona çevrilir. Çağıranın sonradan kendi `List` nesnesine satır eklemesi daha önce kurulmuş hesabın girdisini değiştirmez. Record değerleri ve sonuçların immutability sınırı kalıcı veritabanı snapshot'ı yerine geçmez; o kalıcılık daha sonraki adımdır.

Kaynak okuma adaptörü, review nedeniyle görünmeyen veriyi ve kullanılamayan alanları bu sözleşmeye doğru aktarmalıdır. `CardIssue` bir sorun açıklamasıdır; tek başına ham bir alanın hesaba alınmasını engelleyen DB filtresi değildir. Görünmez alanın sayısal değeriyle birlikte yalnız bir uyarı eklemek, görünürlük sözleşmesini uygulamış olmaz.

## 4. Kart kapsamı: yalnız H1 ve H2

| Çıktı | Kullanılan kaynak dönemleri | Süre kapsamı |
| --- | --- | --- |
| H1 | Q1 ve Q2 | 1.440 saha saati saniyesi |
| H2 | Q3 ve Q4 | 1.440 saha saati saniyesi |

Çeyrek kayıtları, yarıların üretim kaynağıdır. Scope 0 tam maç satırı ve uzatma satırları H1/H2 sayımlarına eklenmez. Q4'ün eksik alanı, tam maç değerinden diğer çeyrekleri çıkararak doldurulmaz. Kaynağın toplam ve periyot değerleri farklı kapsam veya farklı hata taşıyabileceği için bu çıkarım belirsizliği gizler.

Yarı toplamı alan bazında tamlık ister. Örneğin Q3 sayısı biliniyor, Q4 sayısı bilinmiyorsa H2 sayısı bilinmez. Aynı iki çeyreğin süreleri biliniyorsa H2 süresi yine hesaplanabilir. Bir alanın eksiği bütün diğer alanları geçersiz yapmaz.

2P deneme ve isabetleri ilgili kapsamda `2PA=FGA−3PA`, `2PM=FGM−3PM` olarak türetilir. Çıkarmanın iki tarafı da bilinmelidir. Bilinmeyen FGA, sıfır FGA değildir. Negatif türetilmiş sayım veya isabetin denemeyi aşması geçerli istatistik sayılmaz.

[ScopeProjector.Project(CardGameInput)](../../src/NbaBetMotor.Application/PlayerCards/ScopeProjector.cs), iki sayılık alanları önce her çeyreğin aynı doğrulanmış FG/3P alanlarından üretir, sonra yarıları toplar. Dışarıdan verilmiş `Fg2m/Fg2a`, kaynak FG/3P hesabının yerine geçirilmez. Kaynakla uyuşmayan türetilmiş giriş için sorun kaydı oluşur.

Projeksiyon, aynı maçta aynı scope'un iki kez verilmesini reddeder. Negatif sayımı, bilinen isabetin denemeyi aşmasını ve çeyrekte oyuncu için 720 saniyeyi, takım toplamı için 3.600 oyuncu-saniyesini aşan süreyi ilgili alanlarda bilinmeyene çevirip sorun olarak kaydeder. Alan bazlı yarı toplamı taşarsa sessiz sayı sarması yerine o alan bilinmeyen olur. Diğer geçerli alanlar korunur.

## 5. Katılım ve sıfırın anlamı

| Gözlem | Hesabın yorumu |
| --- | --- |
| Oynadı, süre veya sayım gerçekten 0 | Geçerli gözlem; sırf süre 0 diye maç geçmişten atılmaz |
| Dönemde oynamadığı açıkça doğrulandı | Gerekli kapsam/kullanılabilirlik kanıtı varsa o döneme türetilmiş sıfır katkı verilebilir |
| Geçmiş maçta doğrulanmış DNP/DND/inactive | Gözlenen roster ve katılım geçmişinde anlamlıdır; oynanan maç penceresinin elemanı değildir |
| Katılım bilinmiyor veya dönem satırı yok | Otomatik sıfır üretilmez |
| Review nedeniyle kullanılamayan istatistik | Ham değer elde bulunsa bile izinli sayım gibi hesaba alınmaz |

Projeksiyonda `HasCompleteCoverage=false` olan çeyrek, içerisine sayılar yazılmış olsa bile izinli tam dönem kabul edilmez. Oyuncu alanları ve varsa takım alanları bilinmeyen kalır. Geçerli coverage ve `Participated=false` birlikteyse oyuncu sayımlarının türetilmiş sıfır olması mümkündür; ancak aynı kaynakta pozitif süre veya temel sayım varsa `nonappearance_conflict` oluşur ve oyuncu döneminin tamamı bilinmeyen olur. Dışarıdan girilmiş `Fg2m/Fg2a` zaten yeniden türetildiği için tek başına bu katılmama çatışmasının kanıtı sayılmaz. Takım verisinin kendi geçerliliği ayrı değerlendirilir. Girdi nesnesindeki ham null'lar bu işlem sırasında değiştirilmez.

İki pencere bazını ayırmak gerekir. `played_game`, kaynakta tam maç katılımı doğrulanmış maçları seçer. Bir oyuncu maçta oynamış, H1'de oynamamışsa doğrulanmış H1 sıfırı bu bazdaki H1 ortalamasına katılabilir. Yalnız H1'de oynanan maçları seçmek farklı, koşullu bir ortalama olur.

Roster penceresi son N kaynak roster gözlemini seçer; bilinmeyen katılım da seçilmiş pencereyi tüketir. Daha eski bilinen bir gözlem, bilinmeyenin yerine pencereye eklenmez. Katılım oranının pay/paydasına yalnız durumu bilinen gözlemler katılır. `GamesObserved`, `GamesParticipationKnown` ve `GamesPlayed` bu nedenle ayrı sayılardır. Bu payda takımın bütün maçlarının veya oyuncunun gerçekten kullanılabilir olduğu bütün maçların sayısı değildir. Kaynakta görülmeyen günlere sakatlık veya aktiflik açıklaması atanmaz.

Tam maç katılımı `Unknown` ise gözlem roster içinde kalabilir, oynanan maç sayılmaz. Doğrulanmış oynamama ile pozitif yarı sayımları çelişiyorsa katılım oranında bilinen bir "hayır" olarak kullanılmaz; `game_participation_conflict` kaydı oluşur. İlk beş bilgisi `null` ise ilk beş oranına gerçek "yedek başladı" gibi eklenmez.

## 6. Sabit sezon kartı ve günlük kesim

Sabit kart, tek tamamlanmış sezonun izinli gözlemlerinden oluşur. 2025–26 kartı, 2026–27 maçlarıyla güncellenmez. Oyuncunun sezon içinde takım değiştirmesi geçmişini silmez; o sezonun farklı takım dönemleri aynı kimlik altında ayrı bağlamlarla korunur.

Günlük durumun sayımları yalnız hedef sezonun geçmişinden gelir:

```text
gözlem.sezonu = hedef sezon
gözlem.kaynakMaçTarihi < asOfDateExclusive
```

`asOfDateExclusive=2026-10-27`, NBA kaynak takvimindeki 27 Ekim gününü dışarıda bırakır. Aynı kaynak gününün erken biten maçı o günün geç maçına geçmiş olarak eklenmez. Kaynak takvim tarihi UTC veya Türkiye gece yarısına göre yeniden yorumlanmaz.

Sezon başında hedef sezon gözlemi bulunmaması geçerli bir durumdur. Güncel sezon sayımları boş olabilir; önceki sezon referansı ayrı kalır. Referans kartı bulunmayan oyuncu otomatik yeni başlayan veya sıfır yetenek sayılmaz.

[SeasonCardCalculator](../../src/NbaBetMotor.Application/PlayerCards/SeasonCardCalculator.cs), `isSeasonClosed=false` çağrısını reddeder. `true`, çağıranın sezon kapanışının doğrulandığını bildirmesidir; hesaplayıcı bu beyanı doğrulamak için DB'ye gitmez. Sezon kapanışı ve kaynak tamamlığı sonraki input capture/readiness katmanında kanıtlanacaktır. Tarihsel yeniden hesap da kullanılan verilerin o eski tarihte gerçekten yayımlanmış olduğunu kanıtlamaz; güncel kaynaklarla geçmiş kesimi yeniden kurar.

[DailyStateCalculator](../../src/NbaBetMotor.Application/PlayerCards/DailyStateCalculator.cs), referans kart verilmişse aynı oyuncuya, hedef sezonun hemen önceki sezonuna, kapanmış sezona ve uyumlu profil/hesaplayıcı sürümüne ait olmasını doğrular. Referansın son gözlem tarihi kesim gününe ulaşamaz. Hedef sezonun yıl sonu kartı o sezonun geçmiş günü için referans olamaz.

Seçim oyuncu ve sezonu eşleştirir; final olmayan, normal sezon sayılmayan ve günlük kesimden sonraki kayıtlar dışarıda kalır. V1 tarih doğrulaması sezonu önceki yılın 1 Ekim günü dahil, bitiş yılının 1 Ekim günü hariç aralıkta kabul eder; günlük kesim bitiş sınırına eşit olabilir. Pozitif canonical kimlikler beklenir.

Girdi dizisindeki `null` maç nesnesi sessizce atlanmaz; `ArgumentException` ile reddedilir. Seçilmiş uygun gözlemlerde aynı oyuncu/maç iki kez verilirse de hata oluşur. Aynı oyuncunun aynı kaynak gününde iki farklı maçı varsa daha yeni maç `GameId` üzerinden seçilmez; belirsiz maç sırası reddedilir. Bu durum, farklı oyuncuların aynı gün oynamasını veya farklı oyuncuların aynı toplu girdide bulunmasını yasaklamaz. Hesap yalnız seçilen oyuncunun izinli geçmişini kullanır.

Günlük sonuç iki düzey taşır: `SeasonToDate` bütün hedef sezon geçmişinin özeti; `Windows[5]`, `Windows[10]`, `Windows[20]` sınırlı yakın maç özetleridir. Sezon toplamı özetinde recency yarı ömrü yoktur, gözlem ağırlıkları 1'dir. Bu özetteki günlük isabet dengelemesi de ayrı alanda aynı annual referansla yapılır; bütün sezonun gerçek sayımları değiştirilmez.

| Sonuç alanı/durumu | Bu saf adımda anlamı |
| --- | --- |
| Annual `no_history` | Seçilen sezon/oyuncu için izinli gözlem yok |
| Daily `empty_current_season` | Kesimden önce hedef sezon gözlemi yok |
| `no_played_games` | Roster gözlemi var, oynadığı doğrulanmış maç yok |
| `ready` | Oynanan gözlemlerden hesap sonucu kurulabildi; bütün alanların tam olduğu anlamına gelmez |
| `ReferenceStatus=available` | Uyumlu annual kart verildi; her yarı/türün oranının kullanılabilir olduğu anlamına gelmez |

`ready` veya `available`, kaynak coverage'ının complete olması ya da yayın manifest'inin published olması değildir. Teknik hesap durumu ile kaynak/yayın kabulü farklı katmanlardır.

## 7. Alan bazlı toplam ve maç başı değer

Her metrik kendi geçerli gözlem kümesini kullanır. Örneğin beş maçlık pencerenin birinde sayı eksik, süre tam olabilir. Sayı/maç için bilinen dört sayı gözlemi; süre/maç için beş geçerli süre gözlemi kullanılabilir. Sonuçla birlikte kullanılan ve eksik gözlem desteği taşınır. Bilinen altkümenin özeti eksiksiz beş maç ortalaması diye adlandırılmaz. Hiç geçerli alan yoksa toplam/ortalama `null`, geçerli destek 0 ve eksik destek seçilmiş gözlem sayısıdır; boş liste toplamı matematikte 0 diye kişisel istatistik 0 üretilmez.

Pay ve paydanın birden fazla kaynak alanına bağlı olduğu oranlarda ortak geçerlilik maskesi gerekir. İsabeti bilinen ama denemesi bilinmeyen maçın isabeti oranın payına eklenemez. Maç yüzdelerini aritmetik olarak ortalamak yerine eşleşen isabet ve denemeler toplanır:

```text
ham isabet oranı = eşleşen isabet toplamı / eşleşen deneme toplamı
```

Sıfır denemede ham yüzde `null` kalır. `0/0`, %0 isabet değildir. İlk beş sıklığında bilinmeyen ilk beş alanı; katılım sıklığında bilinmeyen katılım paydaya gerçek hayır gibi eklenmez.

Takım içi atış payı hesaplanıyorsa oyuncu ve takım değerleri aynı maç, yarı ve metrikte eşleşmelidir. Eksik takım paydası oyuncunun süre veya sayı özetini silmez; ilgili takım oranı bilinmeyen kalır. Takım deneme payı USG% olarak adlandırılmaz.

`fg2AttemptShare` ve `fg3AttemptShare`, FGA/2PA/3PA alanlarının üçünün de bilindiği aynı gözlem maskesini kullanır. Böylece paylar farklı maç altkümelerine dayanmaz; pozitif FGA toplamında iki payın toplamı 1 olur. Eksik alan nedeniyle yalnız bir tarafın örneklemini genişletmek yapılmaz.

Takım payında oyuncunun sayımı aynı yarıdaki takım sayımını aşarsa o gözlem yalnız ilgili oran için maskelenir ve `player_count_exceeds_team_count` sorunu kaydedilir. Oyuncunun kendi geçerli temel sayımı silinmez. Bütün oranları genel olarak 0–1'e kırpmak uygulanmaz: eFG veya FTA/FGA tanımı gereği 1'i aşabilir. Takım payı için bu özel tutarlılık kontrolü, oran türlerinin anlamını değiştiren bir clamp değildir.

[PlayerCardResults.cs](../../src/NbaBetMotor.Application/PlayerCards/PlayerCardResults.cs) bu destek bilgisini açık sonuç tipleriyle taşır:

| Tip | Hesabın açıklanabilmesi için taşıdığı alanlar |
| --- | --- |
| `CardMetricSummary` | `Total`, `PerGame`, `ValidGames`, `MissingGames`; ayrı `WeightedTotal`, `WeightedPerGame`, `WeightSum`, `EffectiveGames` |
| `CardRatioSummary` | Aynı maskeye ait ham/ağırlıklı pay ve payda, oranlar, geçerli/eksik gözlem sayıları |
| `CardShootingSummary` | Ham oran, ayrı `SmoothedValue`, annual referans, `AnnualOnly`, eksik referans nedeni ve `PriorAttempts` |
| `CardWindowSummary` | Pencere/yarı ömür, seçilmiş oynanan/roster maç ID'leri, tarihler, gözlem/katılım sayıları, H1/H2 özetleri |
| `CardWindowDifference` | Kısa/uzun pencere, karşılaştırılan metrik ve değer türü, mutlak/göreli fark ve destek durumu |

Bu yapı "12 sayı" sonucunun hangi maçlardan ve hangi paydadan geldiğini açıklamaya yarar. JSON veya UI'da yalnız sayıyı göstermek mümkün olsa da eksik destek bilgisini atmak farklı kapsamlı değerleri karşılaştırmayı yanıltıcı hale getirir.

## 8. Son 5/10/20 ve ağırlıklar

Günlük pencereler yalnız hedef sezonun geçmişindeki son N oynanmış maçı seçer. N, 5, 10 veya 20'dir. Sezonun üç maçı varsa son 5 penceresi üç maç içerir; önceki sezondan iki maçla tamamlanmaz. Seçilmiş bir maçın metriği eksik diye daha eski bir maç pencereye alınmaz.

V1'de her pencerenin yarı ömrü kendi N değeriyle eşleşir:

```text
halfLife = N
en yeni maçın sırası r = 0
w(r) = 2 ^ (-r / N)

ağırlıklı maç başı sayım = Σ(w * sayım) / Σ(w)
ağırlıklı maç başı süre  = Σ(w * saniye) / Σ(w)
ağırlıklı isabet oranı  = Σ(w * isabet) / Σ(w * deneme)
```

Pencere kaç maça bakıldığını; yarı ömür eski gözlemin ağırlığının ne hızda azaldığını belirler. Bunlar iki farklı kavramdır. Ağırlık, seçilen maçların sırasına bağlıdır; metrik eksiği nedeniyle sıralar yeniden numaralanmaz. Böylece eski ama verisi dolu bir maç, aradaki eksik gözlemler silinerek yeniymiş gibi ağırlık alamaz.

Her formüldeki pay ve payda aynı geçerli gözlemlerden oluşur. Sonuçlar gerçek kaynak toplamlarını değiştirmez: ağırlıklı özet ayrı bir alandır. Uzun takvim arası oyuncunun profilini otomatik sıfıra indirmez; son gözlem tarihi ve takvim boşluğu ayrı bağlamdır.

Roster bazlı 5/10/20 gözlem pencereleri aynı uzunlukları kullanır, ancak kendi roster sıralaması ve paydasıyla ifade edilir. Oynanan maç ve roster gözlemi bazlarının sonuçları aynı örneklem gibi birleştirilmez. `rosterMinutesPlayed` bu ayrı bazın dakika özetidir. Bilinmeyen katılım roster penceresinde kalır, geçerli süre veya katılım paydasına bilinmeyen olarak yansır.

## 9. İsabet dengelemesi: aynı yarı, aynı atış türü, kappa 20

Annual karttaki ham isabet oranı sabit referanstır. H1 üçlüğü H1 üçlük referansıyla; H2 serbest atışı H2 serbest atış referansıyla eşleşir. H1/H2, FT/2P/3P ve geçerlilik maskeleri birbirine karıştırılmaz.

Günlük pencerenin eşleşen ağırlıklı sayımlarıyla ayrı profil üretilir:

```text
kappa = 20
p_profile = (weighted_makes + 20 * p_annual)
            / (weighted_attempts + 20)
```

Örneğin önceki sezonun ilgili yarıdaki üçlük oranı %40; güncel seçili örnek ağırlıksız olarak 2/4 olsun. Ham güncel oran %50 kalır. Referansın 20 denemelik etkisiyle yardımcı oran `(2 + 20×0,40)/(4+20) = %41,67` olur. Bu 20 deneme gerçek kaynağa eklenmez; 20 maç veya önceki sezonun bütün denemeleri değildir.

| Durum | Ham günlük oran | Dengelenmiş alan |
| --- | --- | --- |
| Güncel isabet/deneme ve annual referans geçerli | Güncel eşleşen sayımların oranı | Formülle hesaplanır |
| Güncel geçerli deneme 0, annual referans geçerli | `null` | Yalnız referans etkisi; kişisel güncel destek 0 olarak açıklanır |
| Annual kart veya ilgili yarı/türün oranı yok | Varsa ham güncel oran korunur | `null`; referans yokluğu açıklanır |
| Oynanan gözlem var ama seçili yarı/tür için hiçbir geçerli isabet/deneme çifti yok | `null` | `null`, `current_shooting_unavailable`; bilinmeyen veri sıfır deneme sayılmaz |

Hedef sezon geçmişi boşsa veya yalnız doğrulanmış oynamama gözlemleri varsa geçerli annual oranı referans-only profil sağlayabilir. Katılımı bilinmeyen gözlem varken hiç geçerli kişisel atış çifti yoksa bu kestirme kullanılmaz. Annual kart verilmiş olsa bile ilgili H1/H2 ve atış türünün ham oranı yoksa `annual_reference_unavailable` döner.

V1, annual karta lig veya diğer oyuncular üzerinden ayrıca smoothing uygulamaz. Eksik referans, daha eski sezon veya lig oranıyla sessizce tamamlanmaz. Bu profil gelecekteki belirli bir maçın ikinci yarı isabet tahmini değildir.

## 10. Rol/form farkları

Rol ve form için ayrı bir son 5/önceki 15 kuralı yoktur. Aynı 5/10/20 pencerelerindeki H1/H2 süre, katılım/ilk beş, deneme/isabet ve katkı değerleri birlikte okunur. Karşılaştırmalar `son5−son10`, `son10−son20` ve `son5−son20` biçimindedir.

Farklar aynı metrik, yarı, pencere bazı ve ağırlık yöntemi arasında hesaplanmalıdır. Temel değer bilinmiyorsa fark bilinmez; temel değer 0 ise göreli fark tanımsızdır. Pencereler örtüştüğü için bu farklar bağımsız örneklem testi veya istatistiksel anlamlılık sonucu değildir.

V1 sayısal fark ve veri desteği sunar. Otomatik `up/down/stable` rol değişimi rozeti, teyit eşiği veya "şut yeteneği arttı" kararı üretmez. Dakika/maç ve sayı/maç birlikte artmış olabilir; bu iki sayı tek başına süre başına üretkenliğin veya nedensel yeteneğin arttığını kanıtlamaz.

Ortak `Values` projeksiyonu farklar için şu değer türlerini açar:

| Alan grubu | Karşılaştırılan değer türleri |
| --- | --- |
| H1/H2 temel metrikler | `perGame`, `weightedPerGame` |
| FT/2P/3P | `ratio`, `weightedRatio`, günlükte ayrı `smoothedRatio` |
| Yardımcı oranlar | Ham `ratio` ve `weightedRatio` |
| Yarıdan bağımsız rol bağlamı | Katılım, ilk beş sıklığı ve H2 süre payı |

Fark sonucunun `Status` alanı bir yön etiketi değildir. Öncelik sırası şöyledir:

1. Kısa veya uzun karşılaştırma değeri yoksa `insufficient_evidence`.
2. Değerler var ancak ilgili roster/oynanan maç bazındaki kısa veya uzun pencere N gözleme ulaşmadıysa `partial_window`.
3. İki pencere uzunluğu da tamam, fakat karşılaştırılan metrik veya ham oran kanalının gözlem eksiği varsa `partial_coverage`.
4. Diğer durumda `available`.

Bu destek denetimi temel metriklerin yanında katılım, ilk beş, H2 süre payı, şutlar ve yardımcı oranlar için kendi `MissingGames` alanını kullanır. Dengelenmiş şutun desteği de ham isabet/deneme kanalından değerlendirilir. `available`, istatistiksel anlamlılık veya bütün kaynağın eksiksizliği iddiası değildir; hesap kapsamında karşılaştırılabilir değer ve tamamlanmış pencere/alan desteğini bildirir.

[PlayerCardEvolution.Compare](../../src/NbaBetMotor.Application/PlayerCards/PlayerCardEvolution.cs), aynı oyuncunun uyumlu kapanmış sezon kartlarını yıl sırasına koyar ve verilen kartların kronolojik komşularını karşılaştırır. Aynı sezon iki kez veya farklı oyuncuların kartları birlikte verilirse istek reddedilir. Annual karşılaştırmasında ağırlıklı ve dengelenmiş günlük değer türleri dışarıda kalır; yıllık gözlenen ortalama/oranlar karşılaştırılır. Eksik bir ara sezonun kartı uydurulmaz; `FromSeasonEndYear/ToSeasonEndYear` gerçek aralığı gösterir.

## 11. Gözlenen takım dönemleri

Dönem, oyuncunun kronolojik kaynak maçlarında ardışık gözlendiği franchise bağlamıdır. Aynı franchise'ın yeni sezon `TeamSeasonId` değeri otomatik takas sayılmaz. A → B → A dizisinde iki A dönemi birleştirilmez; üç ayrı gözlem dönemi vardır.

İlk gözlenen maç resmî takas veya sözleşme başlangıcı değildir. Aynı takımda uzun ara vermek de ayrılık veya sakatlık olarak etiketlenmez. Kaynakta bulunmayan işlem tarihi ve neden üretilmez.

Oyuncunun kimliği ve eski katkı geçmişi takasla kaybolmaz. Annual referans tarihsel sezonu temsil etmeyi sürdürür; yeni sezonun yeni takım rolü kendi gözlemleriyle açıklanır. Az yeni takım gözlemi eski rolün kesin olarak devam ettiği anlamına gelmez.

## 12. Determinizm ve sürüm sınırı

Kesim, profil ve hesaplama parametreleri açık girdilerdir. Kaynak sıralamasının, makine kültürünün veya duvar saatinin sonucu değiştirmemesi gerekir. Sayısal sonuçlar erken sunum yuvarlamasına uğramaz; kullanılan yöntem ve sayısal sözleşme sürümlenir.

Uygulama seçimden sonra tarih sırasını kendisi kurar. Sorun kayıtları da maç/scope/metrik/kod sırasına konur; aynı sorunlar tekilleştirilir. Çıktı listeleri salt okunur kopyalar; dictionary'ler `ReadOnlyDictionary` sarmalayıcısıyla döner. Çağıran, paylaşılan dictionary'yi değiştirerek aynı hesap nesnesinin anlamını değiştiremez.

Ağırlık `Math.Pow` ile hesaplanıp `decimal` değere çevrilir; toplam ve oran kanalları decimal aritmetik kullanır. Dolayısıyla sayısal yöntem de v1 uygulama sözleşmesinin parçasıdır. Farklı bir sayısal yöntem veya sürüm aynı profil adına sessizce geçirilmez. Bu adım kalıcı içerik hash'i üretmez.

`CardCalculationProfile` v1 sözleşmesini `season-card-v1`, `daily-state-v1`, `player-cards-calculator-v1`, 5/10/20 pencere uzunlukları ve `ShotPriorAttempts=20m` sabitleriyle tanımlar. Parametreyi değiştirip aynı sürüm adı altında farklı anlama sahip sonuç üretmek kabul edilmez.

Bu adımın saf tekrar üretilebilirliği ile ilerideki kalıcı snapshot/hash/yayın tekrar üretilebilirliği ayrıdır. Aynı girdiyle aynı hesap sonucunu almak, veritabanı girdisinin sonradan değiştirilmesini engellemez. 4. adım ve sonrasında değerlerin dondurulması, içerik hash'i, sürüm FK'leri ve immutable yayın nesneleri eklenecektir.

## 13. Doğrulama yaklaşımı

Saf fixture'lar için kabul alanları şunlardır:

- H1/H2 türetme; eksik çeyrek alanı ve uzatmanın dışarıda kalması.
- Gerçek sıfır, doğrulanmış dönem katılmama, DNP, bilinmeyen ve played `0:00` ayrımı.
- Annual sezon ve günlük kaynak günü kesimi; aynı gün ve gelecek günün geçmişe eklenmemesi.
- Alan bazlı örneklem; aynı geçerli gözlemlerden pay/payda üretimi.
- Tam pencere ile eksik alan desteğinin ayrılması; `partial_window` ve `partial_coverage` önceliği.
- Ortak 2P/3P deneme payı maskesi ve oyuncu sayımı takım sayımını aştığında yalnız takım oranının maskelenmesi.
- Son 5/10/20 seçimi ve aynı N yarı ömür; eksik maçın pencereyi veya sıra ağırlığını değiştirmemesi.
- Aynı yarı/tür annual referansı, kappa 20, sıfır güncel deneme ve eksik referans davranışı.
- Sayısal pencere farkları ve A → B → A takım dönemleri.
- Girdi sırasından ve kültürden bağımsız deterministik sonuç.

Doğrulama fixture'ları [PlayerCardsVerification.cs](../../tests/NbaBetMotor.Scraping.Verification/PlayerCardsVerification.cs) içindedir. Ağırlıklı ortalamalar ve yüzdeler için üretim helper'ını tekrar çağıran beklentiler yerine bağımsız sabit referans değerleri kullanılır. Kaynak örneği gibi görünen sayımlar sentetik fixture'dır; üretim NBA verisinden alınmış başarı sonucu değildir.

### 28 Ekim 2026 doğrulama sonucu

Çalışma dizini `server` olacak şekilde aşağıdaki build çalıştırıldı:

```bash
DOTNET_CLI_USE_MSBUILD_SERVER=0 \
MSBUILDDISABLENODEREUSE=1 \
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
```

Build çıkış kodu 0; uyarı sayısı 0, hata sayısı 0 oldu. Ardından veritabanı entegrasyon değişkeni süreçten kaldırılarak mevcut doğrulama programı çalıştırıldı:

```bash
env -u NBA_SCRAPE_TEST_CONNECTION_STRING \
dotnet run --project tests/NbaBetMotor.Scraping.Verification --no-build --no-restore
```

Program çıkış kodu 0 oldu. `PlayerCardsVerification` içindeki **85 çevrimdışı kontrol** ve programın mevcut çevrimdışı doğrulama paketi geçti.

Bu çalıştırmada PostgreSQL entegrasyon kontrolleri çalıştırılmadı; `NBA_SCRAPE_TEST_CONNECTION_STRING` süreçte bulunmuyordu. Saf hesap adımı DB erişimi gerektirmediğinden bu sonuç, gerçek veri capture'ı, migration, kalıcı yayın, HTTP API, cron veya UI doğrulaması olarak sunulmaz. Bunlar sonraki checklist adımlarında kendi kabul kontrollerini gerektirir.

## 14. Sonraki adımların sorumluluğu

| Sonraki iş | Bu saf hesap adımında sağlanmayan taraf |
| --- | --- |
| `ml` migration ve kalıcılık | Tablo, FK/index, snapshot/hash ve immutable sonuç depolama |
| Canonical input reader | Review-aware okuma, provenance ve exact kaynak/oyuncu evreni |
| Annual/daily üretim | Kaynak tamamlığı ve sezon kapanışı kanıtı, bütün hedef oyuncuların üretilmesi |
| Worker/cron | Liderlik, idempotency, retry, iptal/restart ve kaynak hazır olmasını bekleme |
| Publication | Manifest, full/subset ayrımı, atomik head ve eski yayını koruma |
| API/UI | Sürüme sabit sorgu, H1/H2 görünümü, liste/kanıt/eğri ve erişilebilirlik |
| Modeller | Gelecek süre/atış/skor tahmini, eğitim ve prediction/truth/metric akışı |

Hesap altyapısının tamamlanması bu işlerin tamamlandığı anlamına gelmez. Kullanıcının onayladığı geliştirme sırası [ana plandaki checklist](../plans/oyuncu-kartlari-gelistirme-plani.md#16-geliştirme-adımları-ve-bağımlılıklar) üzerinden izlenir.
