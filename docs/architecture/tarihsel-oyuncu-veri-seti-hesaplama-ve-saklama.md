# Tarihsel oyuncu veri seti: tek gün, kronolojik hesap ve atomik saklama

Tarih: 30 Ekim 2026

Durum: 6–8. görevler tamamlandı; 478 saf hesap ve 2.140 izole PostgreSQL kontrolü ile mevcut backend/API paketi geçti. Gerçek sezon üretimi yapılmadı.

Bu belge [tarihsel checklist'in](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) 6–8. görevlerinin uygulama mantığını açıklar. Temel kurallar [oyuncu-gün sözleşmesinde](tarihsel-oyuncu-veri-seti-sozlesmesi.md), ortak frozen kaynağın hazırlanması [kaynak hizmetleri belgesindedir](tarihsel-oyuncu-veri-seti-kaynak-hizmetleri.md). Gerçek sezon üretimi başlatılmaz; burada eklenen parçalar sonraki kuyruk/worker ve UI görevlerinin kullanacağı altyapıdır.

## 1. Bir kez okunacak bağımlılıklar

`IHistoricalCalculationInputReader.LoadAsync(sourceId, referencePublicationId)` iki sabit kimlikten bir `HistoricalCalculationInput` paketi kurar:

- Hedef sezonun sealed kaynak/snapshot kimliği, source hash'i ve maç/tarih/roster/dışlama kataloğu.
- Snapshot'a ait dahil edilmiş oyuncu-maç girdileri; her satırın hash ve kimlik doğrulaması.
- Önceki sezonun seçilmiş tam, yayımlanmış annual manifest'i ve oyuncu kartları; kişisel card ID ve sonuç hash'i.

Kaynak ve yayın değişmez olduğundan, kaynak metadata okuması ile sonraki salt okunur `REPEATABLE READ` transaction arasında kimlik kayması olmaz. Önceki yayın veya oyuncu kartı bugünkü latest ile değiştirilmez. Canonical box-score, güncel kadro veya güncel review durumu tekrar okunmaz. Eski kaynak, sonradan yapılan kaynak/review düzeltmelerinden etkilenmez.

Oyuncu kartları ve ham gözlemler toplu okunur; her oyuncu/gün için ayrı DB sorgusu yapılmaz. Bir sezonun hesabında paket bir kez yüklenip kronolojik işlemciye verilir. Bu ilk uygulama paketi belleğe alır; tam sezon bellek/performans ölçümü sonraki pilotların konusudur.

## 2. Görev 6: bağımsız tek gün hesabı

`HistoricalPlayerDayCalculator.Calculate(input, D)` yalnız frozen katalogda maç bulunan bir gün kabul eder. Oyuncu evreni önceki annual yayının oyuncuları ile katalogda `GameDate < D` tarihinde gözlenen oyunculardan oluşur. Dışlanan maçın roster kimlikleri evrene katılır; sayısal verileri katılmaz. İlk kez D günü görünen yeni oyuncu o günün önceden hazırlanmış durumunda bulunmaz.

Her oyuncunun dahil geçmişi `DailyStateCalculator` ile hesaplanır. Bu bağımsız yol, ilk gün veya sezon ortasında tek tarih inceleme ve kronolojik yolun doğrulama referansıdır. Her çağrı yüklü paketi doğruladığı ve geçmişi bağımsız özetlediği için toplu sezon üretiminde her güne bu yöntem çağrılmaz.

Sonuca prefix kapsamı eklenir: sezon/dahil/dışlanan maç sayıları yalnız D'den önceki katalog maçlarına aittir. Oyuncuya ait dışlanan maç kimlikleri ve review açıklamaları korunur. Hiç dahil geçmişi olmayıp yalnız dışlanan gözlemi bulunan oyuncu `no_usable_history` olur; gerçek boş sezon veya DNP ile karıştırılmaz. Önceki kişisel kartı bulunmayan yeni oyuncu geçerlidir; `annual_reference_missing` korunur.

## 3. Görev 7: kronolojik hesap

`HistoricalPlayerDayTimeline(input).AdvanceTo(D)` aynı frozen paketi ileri doğru işler. Başlangıç sezon ortası da olabilir; o güne kadar geçmiş bir kez tüketilir. Tarih atlandığında aradaki gözlemler kaybolmaz. Aynı gün tekrar istenirse son değişmez sonuç döndürülür; geriye gitmek için yeni timeline kurulur.

| Taşınan durum | Uygulama |
| --- | --- |
| Sezon sayımları ve eşleşen oran pay/payda toplamları | Yeni gözlem girince geçerli/eksik desteklerle birlikte biriktirilir |
| Son roster gözlemleri | En fazla 20 projected gözlem; katılım ve roster dakika bazıdır |
| Son oynanan maçlar | Ayrı en fazla 20 projected gözlem; üretim ve oynanan maç oranlarının bazıdır |
| 5/10/20 pencereleri | İki tamponun birleşiminden mevcut engine ile hesaplanır; her liste kendi sıra ve `2^(-r/N)` ağırlığını korur |
| Takım dönemleri, sorunlar ve sezon üyelik kimlikleri | Geçmiş boyunca taşınır; son 20 dışındaki takım dönemi veya kalite sorunu kaybolmaz |
| Değişmeyen oyuncu | Sayısal özet tekrar hesaplanmaz; yeni kesim ve gün farkları güncellenir |

Her dahil ham oyuncu-maç girdisi bir timeline içinde en fazla bir kez yarılara projekte edilir. Sezonun bütün ham prefix'i her oyuncu/gün için tekrar okunmaz veya projekte edilmez. Günlük kapsam doğrulaması frozen katalog metadata'sını kullanmaya devam eder; bu uygulama sıfır katalog taraması veya tam sezon için ölçülmüş süre kazancı iddia etmez.

### Decimal dakika toplamlarında hassasiyet

Mevcut hesaplayıcı her maçın saniyesini `decimal` dakika değerine çevirir ve en yeniden eskiye toplar. Kronolojik taşınan bir dakika toplamına yeni değer eklemek son ondalık basamakları değiştirebilir. Aynı profil altında toleranslı farklı sonuç kabul edilmez.

Bu nedenle yalnız `minutesPlayed` ve `rosterMinutesPlayed` için yarı başına kompakt dakika katkıları tutulur. Oyuncunun geçmişi değişince bunlar mevcut sırayla toplanır. Diğer sezon metrikleri ve eşleşen oran toplamları taşınır; eski raw box-score yeniden okunmaz. Yakın pencerelerin ağırlıkları eski ağırlıklı toplamı bir katsayıyla çarparak güncellenmez; mevcut engine'in rank bazlı hesabı kullanılır.

### Belirsizlik ve hata sınırı

Aynı oyuncu için aynı kaynak tarihinde birden fazla uygun maç varsa, o tarih `<D` kapsamına girdiğinde belirsizlik hatası oluşur. `GameId` ile gün içi sıra üretilmez; gelecekteki belirsiz bir tarih önceki gün hesabını bozmaz. Yeni tarih grubunun kontrolü ve projeksiyonu durum değişmeden önce yapılır. Beklenmeyen toplama/sonuç kurma hatasından sonra timeline yeniden kurulmalıdır; önceden döndürülmüş tamamlanmış sonuçlar korunur. Timeline bir çağıranın sıralı kullanımına yöneliktir; paylaşılan eşzamanlı mutable servis olarak kaydedilmez.

## 4. Görev 8: kalıcı gün yazımı

`IHistoricalPlayerDatasetStore.PrepareAsync(sourceId, referencePublicationId, fromDate, toDate)` mevcut kaynak, önceki yayın ve onaylı günlük profil için **building** bir veri seti zarfı hazırlar veya aynı hash'li zarfı kullanır. Önkoşullar ve profil hazırlığı aynı transaction'dadır. Beklenen maç günleri ve oyuncu-gün sayıları frozen katalogdan hesaplanır. Eksik günler bilgi çıktısında `pending` görünür; hazırlık her gün için peşinen satır oluşturmaz.

Bu minimum zarf, günlük sonuçların kalıcı anahtarıdır. Kalıcı üretim isteği, iş kuyruğu veya yayımlanmış veri seti değildir; bunlar 9–11. görevlerdir.

`WriteDayAsync(datasetId, calculatedDay)` şu sırayı tek transaction içinde tamamlar:

1. Dataset üzerinde ortak yazım kilidini alır; source/ref/profil/contract/range bağlarını doğrular.
2. Günün tam oyuncu evrenini, kişisel annual kimlik/hash bağlarını, prefix kapsamını ve pencere/tarih şekillerini doğrular.
3. Günü `building` olarak ekler; tüm oyuncu-gün satırlarını yazar.
4. Her oyuncu için 4 pencere (`0=season`, `5`, `10`, `20`) ve 8 yarı (`H1/H2`) satırı yazar.
5. DB guard'larının tam gün kontrolünden sonra günü `ready` yapar ve commit eder.

Herhangi bir aşama hata verir veya iptal edilirse bu çağrının bütün gün/oyuncu/pencere/yarı satırları geri alınır. Kısmi bir gün hazır görünmez. Aynı günün eşzamanlı yazımları sıraya girer. Hazır güne aynı içerikle tekrar yazım yeni kayıt oluşturmaz; gelen içeriğin ve DB'deki tipli sonuçların hash'i kontrol edilir. Farklı içerik mevcut hazır günü değiştiremez. Daha önceden bırakılmış kısmi bir günün üstüne yazılmaz; kalıcı kurtarma protokolü 10. görevde bağlanacaktır.

### Saklanan değerler ve hash anlamı

- Sayısal alanlar mevcut 20 metrik, 3 atış grubu ve yardımcı oranların tipli `numeric` kolonlarına birebir aktarılır. Ölçek daraltma veya float dönüşümü uygulanmaz.
- Oyuncu-günde durum, kalite, kişisel annual bağı, gün farkları, sorunlar ve takım dönemleri saklanır.
- Yakın pencerelerin sınırlı maç ID listeleri tutulur; sezonun sınırsız üyelik listeleri her güne tekrar yazılmaz.
- Tam `DailyStateResult`, raw input/provenance veya form farkları JSON olarak kopyalanmaz. Form farkları daha sonra hazır pencerelerden türetilebilir.
- `InputHash`, kaynak/snapshot, annual yayın/kişisel bağımlılık, profil/hesaplayıcı, tarih ve oyuncuyu bağlar. `ResultHash`, kalıcı tipli projeksiyonun içeriğini doğrular; hesap zamanı ve üretilen satır kimlikleri normalize edilerek dışarıda tutulur. Tüm `DailyStateResult` JSON hash'iyle aynı olduğu ileri sürülmez.

Yazım sırasında raw oyuncu geçmişi veya saf matematik tekrar okunup hesaplanmaz. Sayısal doğruluk iç hesaplayıcıların eşitlik testleriyle, zaman/soy bağı ve tamlık DB guard'larıyla doğrulanır. Bu port gelecekte dış API'den serbest sayısal sonuç yükleme sözleşmesi değildir.

## 5. Kullanım sırası ve kapsam

```text
LoadAsync(sourceId, previousPublicationId) → tek frozen input paketi
PrepareAsync(sourceId, previousPublicationId, from, to) → building dataset
new HistoricalPlayerDayTimeline(input)
  her seçili maç günü D için:
    AdvanceTo(D) → HistoricalCalculatedDay
    WriteDayAsync(datasetId, day) → atomik ready gün
```

Bu akışın kullanıcı isteğine bağlı kalıcı job/worker ile yürütülmesi sonraki görevdir. Bu geliştirme gerçek veritabanında kaynak, dataset, oyuncu-gün veya job üretmez. API/UI düğmesi, otomatik cron, sezon yayın manifest'i ve model eğitimi eklenmez. Yeni migration veya hesap profili sürümü gerekmez; mevcut tarihsel tablolar ve `daily-state-v2`/`player-cards-calculator-v1` korunur.

## 6. Doğrulama kaydı

30 Ekim 2026'da aşağıdaki doğrulamalar tamamlandı:

| Kontrol | Sonuç |
| --- | --- |
| Solution build | 0 uyarı, 0 hata |
| EF model/migration uyumu | Model son migration ile aynı; yeni migration yok |
| `HistoricalTimelineVerification` | 478 saf kontrol; 128 günlük karma durum dizisi ve 75 günlük kesirli dakika dizisinde bağımsız yol ile birebir JSON eşitliği |
| Tek tüketim ve zaman sınırı | Her başarılı ileri adımda tüketilen gözlem sayısı tam `<D` sayısına eşit; aynı gün cache, orta sezondan başlangıç, tarih atlama ve geriye gitme reddi doğrulandı |
| Rol/form ve takım dönemleri | Roster/Played 20'yi aşan geçmişte ayrı pencereler; unknown/çelişkili katılım, eski sorunlar, transfer dönemleri ve annual atış öncülleri korundu |
| `HistoricalPlayerDayVerification` | 2.140 izole PostgreSQL kontrolü; frozen okuma, prefix, tüm tipli metrik/oran/atış alanlarında decimal/null eşitliği |
| Frozen okuma | Canonical maç tarihi ve review durumu değiştirildikten sonra yüklenen aynı kaynak paketi ve hesabı değişmedi; okuma/hesap DB'ye yazmadı |
| Dataset zarfı | Eşzamanlı iki prepare aynı ID'ye bağlandı. Beş günlük evren 2/3/3/3/4 oyuncu, toplam 15 oyuncu-gün; prepare gün/job/sonuç oluşturmadı |
| Tekrar ve çelişki | Eşzamanlı aynı gün tek sonuç kümesi; özdeş replay veri yazmadı. Eksik oyuncu, farklı annual manifest ve çelişkili tipli sonuç reddedildi |
| Atomiklik ve iptal | Yarı satırı insert hatası ile devam eden yarı yazımının iptali bütün kısmi günü geri aldı; ardından aynı gün temiz biçimde yazılabildi |
| Saklama sınırı | Her oyuncuda 4 pencere/8 yarı; sezon maç ID listeleri null, yakın listeler sınırlı. Tam result/input/provenance JSON kolonu yok; set `building` kaldı ve yazılmayan gün hazır gösterilmedi |
| Mevcut testler | 97 saf kart, 77 annual üretim, 103 günlük üretim, 153 persistence, 55 tarihsel saklama, 41 kaynak, 64 günlük yönetim, 22 worker ve 49 annual yönetim kontrolüyle birlikte bütün backend/API paketi geçti |
| Gerçek verinin korunması | 32 NBA ve 22 ML tablosunun bütün satır fingerprint'leri ve EF migration geçmişi aynı; gerçek günlük durum sayısı 0. Test DB'leri kaldırıldı; gerçek tarihsel kaynak/set/oyuncu-gün üretimi yok |

İzole fixture, gerçek reader'ın kullandığı canonical görünümden dört çeyreğin kullanılabilirliğini, bilinen sıfırı ve eksik alanı hesap öncesinde doğrular. Maçın bilinen uzatma sayısı ve coverage kanıtı açıkça tanımlanır; view'de görünmeyen istatistikler hesapta sıfıra dönüştürülmez.

Çalıştırılan ana komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet ef migrations has-pending-model-changes --project src/NbaBetMotor.Infrastructure --startup-project src/NbaBetMotor.Infrastructure --no-build
python3 tests/NbaBetMotor.Scraping.Verification/run_postgres_checks.py
```

Yeni PostgreSQL grubu ayrıca test-only `--historical-player-days-only` seçeneğiyle boş bir geçici parent DB'den çalıştırıldı. Bu yol `NBA_SCRAPE_TEST_CONNECTION_STRING` ister ve yalnız `nba_scrape_workflow_test_` önekli DB kabul eder; kendi fixture DB'sini oluşturup temizler. Bütünleşik komut aynı grubu normal backend paketi içinde de çalıştırır.

Uygulama dosyaları: [girdi okuyucu](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalCalculationInputReader.cs), [tek gün hesabı](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalPlayerDayCalculator.cs), [timeline](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalPlayerDayTimeline.cs), [sezon biriktiricisi](../../src/NbaBetMotor.Application/PlayerCards/Historical/HistoricalPlayerDayAccumulator.cs), [atomik saklama](../../src/NbaBetMotor.Infrastructure/PlayerCards/HistoricalPlayerDatasetStore.cs).

18–19. görevlerin performans/depolama pilotları bu teslimle tamamlanmış sayılmaz; gerçek tam sezon hız/bellek/depolama sonucu ölçülmedi. 31 Ekim'de 9. görevin [kalıcı istek/kuyruk katmanı](tarihsel-oyuncu-veri-seti-kalici-kuyruk.md), 10. görevin [worker/kurtarma yapısı](tarihsel-oyuncu-veri-seti-worker-ve-kurtarma.md), 11. görevin [atomik dataset yayını](tarihsel-oyuncu-veri-seti-atomik-yayin.md) ve 12. görevin [toplu model okuması](tarihsel-oyuncu-veri-seti-toplu-model-okuma.md) tamamlandı. Güncel sıradaki görev [checklist'te](../plans/tarihsel-oyuncu-veri-seti-gelistirme-checklist.md) izlenir.
