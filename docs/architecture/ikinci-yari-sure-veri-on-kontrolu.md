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

API’de `GET /api/models/second-half-minutes/preflight` yalnız 2023–24 pilotunu döndürür. API ve PostgreSQL denetimi aynı [SQL sorgusunu](../../tools/second-half-minutes-preflight.sql) çalıştırır. SQL’i yeniden çalıştırmak için salt okunur bir bağlantıyla `server` dizininden aşağıdaki komut kullanılabilir. Ayrıntılı çeyrek denetimi sorgu çıktısındaki `periods` alanındadır. Depodaki CSV, her maçın kapsamını, Q3/Q4 farklarını ve neden kodlarını düz sütunlarda saklar.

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
