# H2 süre modeli — R02 veri envanteri

Tarih: 12 Kasım 2026. Bu adım, mevcut kaynakları dört sezon için ölçer ve değişmez bir veri envanteri raporu oluşturur. Öğrenici çalıştırma, korelasyon araştırması ve oyuncu-maç girdisi üretimi ayrı adımlardır.

## Kapsam ve sayım anlamları

Kaynak sezon kimliği esas alınır: 2022–2023, 2023–2024, 2024–2025 ve 2025–2026 normal sezonları. Skorlanacak dönem 1 Ocak 2023’te başlar. 2022’nin önceki maçları aynı sezonun geçmişidir; sonraki testin skor kapsamına girmez. Review dışlamaları mevcut kaynak politikasından okunur.

Envanterde **arşivde bulunma** ile **tarihsel girdide kullanılabilirlik** ayrı değerlendirilir. Örneğin kadro ve Q1/Q2 satırlarının mevcut olması, devre girdisini oluşturacak kaynağımızın bulunduğunu gösterir. Sonradan indirilmiş bir kaydın `created_at` değeri bu kadronun bilinmediği anlamına gelmez. Buna karşılık sezon sonu istatistikleri içeren depth chart’ı önceki bir maça doğrudan taşımak geleceği sızdırabilir.

Sayılar kendi birimleriyle gösterilir: maç, kaynak maç günü, oyuncu-maç kadro gözlemi, oyuncu-gün kartı, pencere/yarı satırı ve depth chart pozisyon satırı birbirine karıştırılmaz. Aynı oyuncunun farklı sürümleri veya birden fazla pozisyonu tekil oyuncu sayısı diye sunulmaz. Her ölçümün açıklaması raporda saklanır.

H1’de bilinen sıfır süre geçerli bir gözlemdir ve oyuncuyu dışlamaz. Eksik çeyrek, bilinmeyen katılım ve eksik istatistik sıfırla doldurulmaz. R02’deki kadro sayımı nihai tahmin aday snapshot’ı değildir; bu sözleşme R03’te uygulanır.

Mevcut `nba.v_player_period_boxscore` görünümü geniş maç kadrosunu çeyreklerle eşler ve ham box-score’a bağlar. Ham satır yoksa çeyrek değerleri null kalır. UI’daki bazı “Oynamadı” etiketleri maç geneli `participation_status` bilgisinden gelir; bağımsız bir ilk yarı sıfır ölçümü değildir. Maç sonunda hiç oynamamış bir oyuncu devrede aday olabileceğinden, final `played` durumu aday filtresine çevrilemez. Bu ayrım mevcut kadronun kayıp olduğu iddiası değildir.

## Altı sorunun kaynak eşlemesi

| Soru | Mevcut kaynak | Sonraki adımda üretilecek bilgi |
| --- | --- | --- |
| H01 — Normal H1/H2 | Kartların ayrı H1/H2 süre özetleri, oynama/kadro gözlemi ve geçerli örnek sayıları | Rol ve güvenilirlik özellikleri; gerekiyorsa ham geçmişten değişkenlik. |
| H02 — Trend ve kadro fırsatı | Sezon içi ve son 5/10/20 özetleri, takım dönemleri, maç kadroları, depth chart pozisyonları | Trend ve kadro eksikliği bağlamı; tarihsel öncelik doğrulaması ve ağırlıklandırma. |
| H03 — Güncel H1 sapması | O maçın Q1+Q2 süresi ve maçtan önceki kartın H1 özeti | Oyuncunun kendi normaline göre sapması. |
| H04 — H1 faulleri | Q1/Q2 `pf`, süre ve geçmiş faul özetleri | Süre/role koşullu faul özellikleri. |
| H05 — Bütün H1 performansı | Şut isabet/denemeleri, serbest atış, ribaund, asist, top çalma, blok, top kaybı, faul ve sayı; kartların aynı alanları | Süre/fırsata göre ve oyuncunun kendi normaline göre karşılaştırma. |
| H06 — Devre farkı × rol | Q1/Q2 takım sayıları; geçmiş oyuncu süre/rol göstergeleri | Devre farkı ile rolün ortak özellikleri. |

Bu eşleme ilişkilerin güçlü olduğunu veya bir özelliğin tahmin faydası sağladığını iddia etmez. Bunlar R04–R10 ve R12’de test edilir. Sakatlık nedenlerini araştırmak ve maç içi sakatlık modellemek bu kapsamda değildir; kadroda bulunmama bilgisi yeterlidir.

## Kart pencereleri ve tarih sınırı

Mevcut günlük kart üretimi sezon içi (`0`), son 5, son 10 ve son 20 pencerelerini birlikte saklar. R02 bu kartları yeniden hesaplamaz. Formdaki tek pencere seçimi, sonraki deneyin hangi özeti kullanacağını belirtir; dört ayrı kart üretim işi değildir.

**Son N oynanmış maç** ile **son N kadro gözlemi** farklı tabanlardır. Son N oynanmış maç, son N kadro kaydıyla sınırlandırılmış bir alt küme olarak yorumlanmaz. İstatistik ortalamalarının geçerli/eksik ve ağırlıklı gözlem sayıları ayrıca bulunur; eksik sayı sıfır değildir.

Hedef maçın kaynak günü `D` ise kartın kesimi `as_of_date_exclusive = D`, gözlem tarihleri ise `< D` olmalıdır. Tarihsel veri setinin yayınlanmış olması, pencere/yarı şekli, kesim tarihleri ve mevcut review dışlamaları ayrı denetlenir. Bugünkü kalite değişikliklerinin eski bir kartın üyeliğine etkisi görülürse rapor bunu açık bir uyarlama ihtiyacı olarak kaydeder; kaynak kart değiştirilmez.

Önceki sezonun annual kartı, mevcut sezonun maç öncesi günlük kartıyla aynı kayıt değildir. Aynı sezonun sezon sonu annual kartını önceki bir maçta kullanmak uygun değildir. İlk sezon için önceki yıllık kart bulunmaması, eldeki ham maçların kayıp olduğu anlamına gelmez.

## API, kalıcılık ve UI

| İşlem | Davranış |
| --- | --- |
| `GET /api/models/h2-minutes/data-inventory` | Son kaydedilmiş envanter snapshot’ını döndürür; henüz yoksa 404. Sayfa açılışı yeni inceleme üretmez. |
| `POST /api/models/h2-minutes/data-inventory` | `idempotencyKey` ile mevcut kaynakları tutarlı bir veritabanı görünümünde okur ve gerçek envanter raporunu kaydeder. Aynı anahtar tekrarında aynı rapor gelir. |
| `GET /api/reports` | Envanter ve model sonuç raporlarını ortak, sayfalı kimlik/başlık listesinde sunar. |
| `GET /api/reports/{id}` | İstenen raporun saklanmış ayrıntısını döndürür; envanter türü `data_inventory`dir. |

Envanterin tamamlanmış olması, bütün verinin modele hazır olduğu anlamına gelmez. Kaynak kontrolleri ayrı `ready`, `derivable`, `attention`, `unavailable` durumları taşır. Envanter raporu sahte bir test tanımına bağlanmaz; MAE/RMSE veya eğitim sonucu içermez. Kaynak okuması ham maç/kart/depth chart tablolarını değiştirmez. Yenileme yeni bir arşiv snapshot’ı oluşturur; eski rapor değişmez.

H2 süre modeli sayfasındaki **R02 — Veri envanteri** bölümü yalnız kendi Aç/Kapat butonuyla açılır. Son kaydedilmiş rapor zamanı, sezon kapsamı, sayısal sonuçlar ve kontrol gerekçeleri burada görülür. Ayrıntılı kaynak sözlüğü daraltılabilir. Reports listesinde yalnız başlıklar bulunur; **Detayları göster** ile aynı rapor modalda açılır.

Repo checklist’i kabul kanıtına göre güncellenir. UI checklist’inin kullanıcının tarayıcısında tuttuğu elle yönetilen tikler otomatik değiştirilmez.

## Yerel veri sonucu

12 Kasım 2026 yerel kaynak sayımı:

| Ölçüm | 2022–2023 | 2023–2024 | 2024–2025 | 2025–2026 |
| --- | ---: | ---: | ---: | ---: |
| Normal sezon kataloğu | 1.230 | 1.230 | 1.230 | 1.230 |
| 01.01.2023 sonrası review dışı maç | 684 | 1.224 | 1.227 | 1.223 |
| Test kapsamındaki maç günü | 92 | 160 | 163 | 164 |
| Dışlanan review maçı | 0 | 6 | 3 | 7 |
| H1 ham çeyrek gözlemi bulunan oyuncu-maç | 14.268 | 26.264 | 26.233 | 26.495 |
| Her iki H1 çeyrek süresi 0–720 sn sınırında bilinen | 14.268 | 26.264 | 26.233 | 26.488 |
| Her iki H2 hedef çeyrek süresi 0–720 sn sınırında bilinen | 14.268 | 26.264 | 26.233 | 26.490 |
| Bilinen H1=0 ham gözlemi | 1.215 | 2.988 | 2.767 | 2.559 |
| Yayınlanmış günlük kart oyuncu-gün kaydı | 0 | 104.743 | 113.751 | 111.672 |
| Geniş kadro arşivinde aynı gün kart eşleşmesi | 0 / 22.728 | 43.066 / 43.189 | 43.160 / 43.282 | 42.899 / 43.022 |
| Depth chart bulunan takım | 30 / 30 | 30 / 30 | 30 / 30 | 30 / 30 |

Toplam 4.920 normal sezon maçından 4.374’ü tarih sınırında; 16 review dışlamasıyla sonraki model deneylerinin kapsamı **4.358 maçtır**. Bu envanter sayısıdır; tamamlanmış model testi veya başarı ölçümü değildir.

R03 girişinde ele alınacak bulgular:

- **2022–2023 günlük seti:** Tarihsel günlük veri seti yayınlanmamış. Aynı sezon için 1.106 yıllık kart sürümü / 554 oyuncu var, fakat bu sezon sonu kartları Ocak 2023 girdisinin yerine geçemez. Ham maç arşivi mevcut; eksik olan günlük tarihsel okuma/üretim bağlantısıdır. Önceki sezon referansı olmadan aynı sezon geçmişinin kullanılabilmesi ayrıca bağlanmalıdır.
- **Yeni oyuncunun ilk sezon görünümü:** Sonraki üç sezondaki 123 / 122 / 123 geniş kadro kart eşleşme farkının tamamı, aynı sezonda daha eski review dışı kadro gözlemi bulunmayan ilk görünümlerdir. Bütün arşivi yeniden üretme gerekçesi değildir. Önceki yıllık kartın mevcut olduğu ve olmadığı durumlar R03 kaynak seçiminde açık ayrılmalıdır.
- **Geçerli/eksik örnek:** 2025–2026’da 1.231 H1 ve 814 H2 kart alt satırında en az bir eksik süre örneği işareti var. Pencere/yarı yapısı tamam olsa da her metrikte örnek desteği aynı kabul edilemez. Bunlar benzersiz oyuncu veya eksik maç sayıları değildir.
- **Çeyrek süre sınırı:** Review dışı 2025–2026 kapsamında 12 ham oyuncu-çeyrek satırında `seconds_played > 720` bulundu. 18 Aralık 2025 tarihli `game_id=4073` maçının Q1’inde yedi satır (830–1.208 sn), 17 Ocak 2026 tarihli `game_id=4300` maçının Q3’ünde beş satır (1.059–1.198 sn). Eksik satır veya bilinmeyen katılım değildir; çeyrek sınırıyla çelişen kaynak değerleridir. H1/H2 geçerli süre kapsamındaki farkı açıklar. Bu maçların kaynak düzeltme/dışlama kararı R03 öncesinde ele alınır; R02 değerleri değiştirmez veya kendiliğinden review kaydı açmaz.
- **Depth chart:** Her sezondaki 30 chart da `season_summary` türünde. Pozisyon satırı sayısı 609 / 657 / 654 / 661. İçerik sürümlerinin toplanma tarihi 21–22 Ekim 2026; geçmiş maç için etkinlik tarihi alanı bulunmuyor. Arşiv mevcut, fakat sezon sonu istatistikleri/sırası geçmiş maç öncesi öncelik yerine otomatik kullanılmayacak. R03/R05 kaynağın tarihsel kullanımını ayıracak; dakika dağıtım ağırlığı bu adımda belirlenmedi.

R02 bu bulguları gizlemek için kartları yeniden üretmez veya model eğitimi başlatmaz. Araştırma kapsamı sakatlık nedeni arşivi toplamaya genişletilmez.

## Kabul ve doğrulama

R02 tamamlandı. Son gerçek rapor: **`896bdfee-f684-4e9d-9469-3ec43f45f549`**, başlık **R02 · Veri envanteri · 2022–2026 · 2026-11-12 12:08 UTC**. Her sezon için 59 ölçüm, altı soru için alan/kaynak sözlüğü, sezon kontrolleri ve gerekçeli bulgular içerir. Reports’ta bu başlığın **Detayları göster** butonuyla açılır; H2 sayfasındaki son kayıt da aynı rapordur.

Repo arşivi: [gerçek envanter JSON’u](../verification/h2-r02-data-inventory-2026-11-12.json), [kabul ve kaynak sayımı kanıtı](../verification/h2-r02-verification-2026-11-12.json). JSON arşivinin SHA-256 değeri `96e231b1822c8a78dd02d53605dbc292f3196c79c6e6be92450d82ce15abe62e`; bu dosyanın hash’idir, DB’de farklı JSON biçiminde saklanan payload’ın hash’iyle karıştırılmaz.

| Kontrol | Sonuç |
| --- | --- |
| Son backend solution build | 0 hata, 0 uyarı |
| İzole gerçek HTTP/PostgreSQL kontrolleri | 190 geçti; yeni migration iki kez uygulanabilir, runtime modelle uyumlu |
| Çevrimdışı backend kontrolleri | 3.935 sayılı kontrol ve ek depth chart/turnover kontrolleri geçti |
| UI testleri | 208/208 geçti |
| Production UI build | Başarılı, 97 modül |
| Gerçek API/DB ile Chromium | 26 API çağrısı; 1440px masaüstü ve 390px mobil, JS hatası yok |
| Kaynak değişmezliği | 68 mevcut tablo sayımı karşılaştırıldı; 65 kaynak/kart tablosu ve iki R01 tablosu değişmedi |
| Migration / gerçek rapor | Migration geçmişi 28 → 29; yalnız `ml.h2_data_inventory_reports` eklendi, iki gerçek envanter snapshot’ı korundu |

Testler yalnız boş kaynak durumunu denetlemez. Dolu tarihsel kart fixture’ında son yayın sürümünün seçimi, dört pencere/sekiz yarı, eksik metrik desteği, tam gün eşleşmesi, ilk sezon görünümü, aynı gün/gelecek üye, değişen review ve eski raporun değişmemesi doğrulandı. Açık H1=0, eksik/bilinmeyen çeyrek, oynamadı/pozitif istatistik çelişkisi ve gerçek katılımla 721 saniye olan çeyrek ayrı sınandı. Kaynak veriler fixture senaryoları için yalnız izole görev DB’lerinde oluşturuldu; bu DB’ler sonunda kaldırıldı.

Gerçek tarayıcı akışında rapor sunucuda kaydedildikten sonra ilk yanıtın istemciye ulaşmadığı senaryo uygulandı. Sayfa yenilenip aynı istek anahtarı tekrar gönderildi; ek rapor oluşmadı. POST sürerken R02’yi kapatıp açmak eski GET sonucunun yeni raporu ezmesine yol açmadı. Son kayıt yenilendiğinde önceki POST hatası kaybolmadı; başarılı tekrar sonrası temizlendi. Reports yalnız başlık/buton listesi sundu; modalın doğrudan bağlantısı, yeniden yüklenmesi, klavye odağı, Esc ve mobil görünümü doğrulandı.

İlk gerçek sorgu denemesi, tam geçmiş üzerindeki büyük ara sonuçların geçici disk ihtiyacı nedeniyle tamamlanmadı; bu denemeden rapor kaydı oluşmadı. Son uygulama pencere/yarı metriklerini ve üye maç tarihlerini gün indeksinden dar satırlarla okur, bellekte yalnız küçük maç sözlüğünü ve işlenen satırı tutar. Bütün okumalar aynı salt okunur `repeatable read` snapshot’ındadır. Son gerçek rapor POST’u **27,859 sn**, aynı anahtarın tekrarı **4 ms** sürdü; bu yerel gözlemdir, başka ortamlar için süre garantisi değildir. Kullanıcı dosyaları ve kaynak tabloları temizlenmedi/değiştirilmedi.

İlk başarılı envanter snapshot’ı ile süre sınırı bulgusunu açık sayaç/gerekçeyle sunan son snapshot arşivde ayrı durur. Her ikisi gerçek kaynak denetimidir; örnek model sonucu veya öğrenici tahmini değildir. Kaynak kalitesi nedeniyle inceleme gerektiren bulgular R03’e açıkça aktarılır. **Sıradaki adım R03 — ortak devre girdisi ve aday oyuncu snapshot’ı.**

Yerel backend’in yeni controller/servisleri yüklemesi için yeniden başlatılması gerekir. Kullanıcının çalışan backend süreci doğrulama amacıyla sonlandırılmadı; kontrol için arka plan işi başlatmayan ayrı, göreve ait geçici API host’u kullanıldı ve sonunda kapatıldı. UI checklist’inin elle yönetilen tikleri korunur.
