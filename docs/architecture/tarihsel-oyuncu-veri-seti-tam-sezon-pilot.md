# Kullanıcı kontrollü tam sezon pilotu — ön kontrol

Tarih: 1 Kasım 2026

Durum: **Tam dışlama düzeltmesi tamamlandı; 20. görev gerçek kullanıcı başlangıcını/yayını bekliyor.** İlk ön kontroldeki boş review kadrosu engeli kullanıcı onaylı v2 politikasıyla giderildi. Üç gerçek sezon önizlemesi hazır; üretim işi/veri seti yok. [Tam dışlama geliştirmesi ve doğrulaması](tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md), [güncel JSON kanıtı](../verification/historical-full-review-exclusion.json). Aşağıdaki ilk ön kontrol kaydı tarihçe olarak korunur; [ilk engelli JSON kanıtı](../verification/historical-full-season-pilot.json) değiştirilmedi.

## Kontrol edilen kapsam

Backend kapalıydı; annual/daily/historical kuyruklarında iş olmadığı salt okunur doğrulandıktan sonra yerel API açıldı. `/health/database` yanıtı `Healthy`; UI backend bağlantısını gösterdi.

UI'da **Oyuncu kartları → 3. Tarihsel veri setleri** seçildi. Ön kontrol için ilk önceki-sezon referansı bulunan hedef sezon hazırlandı:

| Alan | Değer |
| --- | --- |
| Hedef sezon | 2023–24 (`SeasonEndYear=2024`) |
| Tarih seçimi | 2023-10-01 – 2024-09-30; sezonun bütün normal sezon maç günlerini kapsar |
| Önceki sabit yayın | 2022–23, yayın `#1`, 554 oyuncu, `season-card-v3` |
| Referans manifest'i | `bd49a7ed184bbbe819b82cf6fd74148cd7b517fc505815c3d9f50621ae95f9e0` |
| Kaynak/veri seti/üretim işi | Henüz oluşmadı |

Bu seçim önerilen ön kontrol kapsamıdır; kullanıcı tarafından başlatılmış bir pilotun sezon seçimi olarak kaydedilmez. UI'da sezon ve sabit yayın seçilip **Kapsamı kontrol et** çalıştırılınca **Tarihsel veri seti üretimi** alanı ve **Üretimi başlat** düğmesi görünür. İlk sonuçta düğme devre dışıydı; v2 düzeltmeden sonra etkinleşti. Sayfa yükleme veya yalnız bu GET eylemi üretim başlatmaz.

## İlk ön kontrol sonucu — eski politika

Üç referanslı geçmiş sezonun tam aralıkları, mevcut önceki sabit yayınlarıyla `GET /api/player-cards/historical-jobs/preview` üzerinden kontrol edildi. Üçü de şu sonucu verdi:

```text
status = waiting_source
canCapture = false
coverage = null
errorCode = historical_source_catalogue_changed
Kaynak takvimi ile yakalanan maç/kadro kapsamı eşleşmiyor. Önizlemeyi yenileyin.
```

SQL incelemesi, eksik olanın maç takvimi değil bazı maçların canonical oyuncu kadroları olduğunu gösterdi. Aşağıdaki sayılar `nba` verisinin salt okunur tanılamasıdır; frozen dataset kapsamı veya üretim sonucu değildir.

| Sezon | Final normal sezon maçı | Farklı maç günü | İlk / son maç günü | Kadrosu boş maç | Önizleme |
| --- | ---: | ---: | --- | ---: | --- |
| 2022–23 | 1.230 | 164 | 2022-10-18 / 2023-04-09 | 1 | Önceki sezon yayını yok; pilot adayı değil |
| 2023–24 | 1.230 | 160 | 2023-10-24 / 2024-04-14 | 6 | Engelli |
| 2024–25 | 1.230 | 163 | 2024-10-22 / 2025-04-13 | 3 | Engelli |
| 2025–26 | 1.230 | 164 | 2025-10-21 / 2026-04-12 | 7 | Engelli |

17 boş kadrolu maçın tamamında güncel, onaylanmamış review kaydı var: ilk sezonda bir `draft`, diğerlerinde 16 `pending`; hepsinde `KeepsApprovedData=false`. Oyuncu satırı bulunan maçlarda `TeamSeasons` join'i nedeniyle kaybolan kadro bulunmadı. Seçilen 2023–24 kapsamındaki altı kayıt:

| Tarih | Game ID | Basketball Reference kimliği | Review ID |
| --- | ---: | --- | ---: |
| 2023-11-13 | 1375 | `202311130MIL` | 2 |
| 2023-12-02 | 1517 | `202312020MIA` | 3 |
| 2023-12-11 | 1564 | `202312110SAC` | 4 |
| 2023-12-18 | 1614 | `202312180MIA` | 5 |
| 2023-12-27 | 1675 | `202312270BRK` | 6 |
| 2024-03-13 | 2211 | `202403130ORL` | 7 |

Tüm sezonların maç/review/source snapshot kimlikleri JSON kanıtında bulunur. UI da kapsamın üretime hazır olmadığını gösterdi; **Üretimi başlat** etkinleşmedi. [Ekran kanıtı](../verification/historical-full-season-preflight.jpg).

## İstatistikleri dışlamak neden yeterli olmadı?

İlk ön kontrolde pending/draft maçların yalnız sayısal istatistikleri dışlanıyordu. Eski tarihsel kaynak sözleşmesi dışlanan maçın tarihini ve **oyuncu kimliklerini** saklıyordu. Günün oyuncu evreni önceki sabit yayın ile yalnız `<D` tarihlerinde görülen kimliklerin birleşimidir. Kadro bilinmiyorsa, o maçta ilk kez görülen oyuncu ve oyuncuya ait dışlanan maç sayısı da bilinmez.

Eski [şema tasarımında](tarihsel-oyuncu-veri-seti-veritabani.md) legacy roster dizilerinin dolu olması gerekiyordu. Kaynak servisi, tablo CHECK'i, source guard trigger'ı ve saf hesaplayıcı bu kuralı birlikte uyguluyordu. Yeni v2 düzeltme tüm bu katmanları uyumlu değiştirdi; dahil maçların dolu kadro zorunluluğu korunurken dışlanan maçların kadrosu kullanılmıyor.

Eski annual/raw exclusion yolu boş kadroyu kabul edebildiğinden sabit sezon kartlarının yayımlanmış olması tarihsel kaynağın hazır olduğu anlamına gelmiyor. Önizlemeyi tekrar çalıştırmak veya tarih aralığını daraltmak bu veri eksikliğini çözmez: ortak kaynak her durumda bütün sezonu doğrular. Sezon sonu takım listesiyle kadro doldurmak geçmişe gelecek oyuncu kimliği taşıyabilir.

## Onaylanan çözüm ve güncel durum

Kullanıcı, inceleme bekleyen maçların istatistiklerini **ve kadro kimliklerini** tamamen dışlamayı onayladı. `exclude_review_games_v2` kaynak ve `historical-player-day-v2` dataset sözleşmesi uygulandı; DB, hesaplayıcı, saklama, model/API okuma ve UI birlikte güncellendi. Eksik kadro tamamlanmadı veya review onaylanmadı. Ayrıntılı mantık ve test kanıtı [tam dışlama belgesindedir](tarihsel-oyuncu-veri-seti-tam-review-dislamasi.md).

Yerel migration veriler korunarak kuruldu. Gerçek önizlemeler artık `ready/canCapture=true`: 2023–24 **1.224 dahil / 6 dışlanan maç, 160 gün, 104.743 beklenen oyuncu-gün**; 2024–25 **1.227/3, 163 gün, 113.751**; 2025–26 **1.223/7, 164 gün, 111.672**. Bunlar üretim sonuçları değil önizleme hedefleridir. UI'da 2023–24 / yayın #1 için **Üretimi başlat** düğmesi etkinleşti; [güncel ekran](../verification/historical-full-review-exclusion-ready.jpg).

Kullanıcı seçili sezonu UI'dan başlatınca oluşan iş/dataset kimliğiyle aşağıdaki kabul kontrollerine devam edilir. Ajan gerçek üretim başlatmadı; sekiz tarihsel tablo boş. 20. görev tamamlanmış sayılmaz.

## Yayın sonrası tamamlanma ölçütleri

- [x] Gerçek UI/API bağlantısı ve önceki sabit yayın seçeneği doğrulandı.
- [x] Tam sezon önizlemesi çalıştırıldı; engelin maç/review kimlikleri kaydedildi.
- [x] Ön kontrolün üretim kaydı oluşturmadığı doğrulandı.
- [x] Onaylı tam dışlama politikası DB/backend/UI'da uygulandı; izole backend/API ve 161 UI testi geçti.
- [x] Üç gerçek sezonun kaynak önizlemesi `ready/canCapture=true`; UI başlatma düğmesi etkin.
- [ ] Kullanıcı seçili sezonu UI'dan başlattı; gerçek iş/dataset kimliği kaydedildi.
- [ ] Frozen ilk–son maç tarihleri ile bütün maç günleri saklanan günlerle birebir eşleşti.
- [ ] İş `succeeded`, dataset `published`; exact sahibi, manifest ve yayın zamanı doğrulandı. `prepared` tek başına yeterli değil.
- [ ] `D` gün ve `N` gerçek oyuncu-gün için `4N` pencere, `8N` H1/H2 satırı; her günün beklenen/gerçek oyuncu sayısı eşleşti. API ilerleme toplamı ayrıca bağımsız SQL COUNT'uyla karşılaştırıldı.
- [ ] Kaynak/snapshot/hash, önceki annual yayın/kişisel kart ve profil/sürüm bağları doğrulandı; manifest mevcut salt okunur publication doğrulayıcısıyla yeniden doğrulandı.
- [ ] Her günün oyuncu evreni ve 5/10/20 pencere üyelikleri `<D` sınırını korudu; dışlanan maçlar sayısal oynanan/roster pencerelerine girmedi.
- [ ] Kaynak dahil/dışlanan maçları, oyuncu-gün durum/kalite dağılımları ve eksik annual desteği raporlandı.
- [ ] İlk/orta/son gün ve bir oyuncunun H1/H2 × sezon/5/10/20 sonuçları aynı dataset/manifest üzerinden UI'da incelendi.
- [ ] Gerçek süre ve sonuç sayıları kaydedilip 20. görev kapatıldı.

## İlk ön kontrolün veri ve doğrulama sınırı

İlk ön kontrolde PostgreSQL tanılama `REPEATABLE READ / READ ONLY` transaction'ında çalıştı. UI/API tarafında yalnız GET ve form seçimi kullanıldı. Üretim POST'u, review değişikliği, migration, hesaplama kuralı veya üretim kodu değişikliği yapılmadı. Kanıt anında annual/daily iş ve günlük durum sayıları 0; sekiz tarihsel tablonun tamamı boş. Envanter 32 NBA + 22 ML tablo ve 14 view gösterdi.

İlk önizlemelerde `coverage=null` olduğundan beklenen oyuncu-gün sayısı, yayımlanan dataset/manifest kimliği, üretim süresi veya gerçek tam sezon performansı raporlanamaz. 18–19. görevlerin sentetik ölçümleri bu eksik sonuçların yerine kullanılmaz. Yeni kod testi/derlemesi bu doküman tesliminin doğrulaması değildir; JSON tutarlılığı, 17 review kaydı, belge bağlantıları, açık 20/21 kutuları ve diff/whitespace kontrolleri geçti. Model eğitimi ve cron ayrı aşamalarda kalır.
