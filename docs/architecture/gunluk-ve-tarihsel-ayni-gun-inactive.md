# Günlük ve tarihsel hesapta aynı gün inactive kadro kayıtları

2 Kasım 2026 düzeltmesi: yeni hesaplar `daily-state-v3` kullanır. `daily-state-v2` profilleri, sonuçları, yayınları ve tarihsel veri setleri kendi kimlikleriyle korunur. Annual hesap profili, sayısal formüller ve frozen ham kaynak kimliği değişmez; migration gerekmez.

## Gerçek hata

2024–25 tarihsel veri seti 2 için işler 2, 3 ve 4, 102 hazır günün ardından aynı noktada durdu. Son hazır kesim 5 Şubat 2025, başarısız sonraki kesim 6 Şubat idi. Frozen kaynak 2 / snapshot 6 içinde Jonas Valančiūnas (oyuncu 170), 5 Şubat'ta Washington (maç 3199) ve Sacramento (maç 3206) kadrolarında `Inactive` olarak bulunuyor. Her iki kaydın oyuncu dönem istatistikleri eksik. Kaynak tarihinin kendisi kesime dahil olmadığından bu çift kayıt ancak 6 Şubat hesabına giriyordu.

V2, aynı oyuncu/tarih grubunu kayıtsız şartsız reddediyordu. Retry aynı frozen kaynak ve profili kullandığı için aynı hata tekrarlandı. Tarihsel worker yalnız exception türünü loglayıp genel `historical_failed` mesajı sakladığından asıl neden ekranda görünmüyordu.

## V3 politikası

- Aynı tarihteki kayıtların tamamı `Inactive` olmalı; starter veya oynama kanıtı, sıfırdan farklı ham oyuncu istatistiği bulunmamalı. Eksik dönem kapsamı çelişkili ham veriyi gizleyemez.
- Katılım bilgisi bilinir olmalı; projekte H1/H2 kadro dakika katkıları grup içinde eşit olmalı. Eksik değer ile doğrulanmış sıfır eşdeğer değildir.
- Her ham maç kaydı ve roster gözlem sayısı korunur. Inactive kayıtlar played pencerelerine girmez. Birbirinin yerine geçtiğinde aynı sayısal katkıyı verdikleri için 5/10/20 maç sınırları ve sıra ağırlıkları korunur.
- Maç ID sırası yalnız kararlı üyelik/serileştirme temsilidir; gerçek gün içi kronoloji olarak yorumlanmaz. `same_date_inactive_rosters_equivalent` ve `same_date_roster_order_ambiguous` kayıt kimlikleriyle saklanır. `TeamStints` boş, `team_stints_unavailable_same_date` açıklaması kalıcıdır.
- Mixed played/unknown, eşdeğer olmayan veya çelişkili gruplar reddedilmeye devam eder. Tekrarlanan aynı oyuncu/maç kimliği kabul edilmez.

Bağımsız günlük hesap ile kronolojik tarihsel hesap aynı politikayı kullanır. Timeline yeni grupların tamamını state değişmeden doğrular; reddedilen ileri adım önceki başarılı sonucu bozmaz. Tamponlardan düşen bir eşit-tarih grubunun denetim açıklaması sezon boyunca korunur.

## Sürümler ve işletim

Profil hash'i yeni inactive, kimlik sırası ve takım dönemi kurallarını açıkça içerir. Yeni tarihsel başlangıç aynı sealed kaynak ve annual referansını kullanabilir; profil hash'i nedeniyle ayrı dataset kimliği oluşturur. V3 sonucu V2 dataset'e yazılamaz. Eski tarihsel iş yeniden denenirse worker o işin sabit V2 profilini kullanır ve eski katı davranışı korur.

Günlük eski sonuç/yayın okumaları korunur. Yeni sürümün aynı kapsamdaki yayını yoksa eski günlük head okunabilir. Eski günlük işe bağlı run/yayın bulunduğunda retry yeni profile geçirilemez; sırada kalmış böyle bir işin yalnız tamamlanmamış günleri `daily_profile_changed` açıklamasıyla kapanır. Başarılı günleri değişmez.

2024–25 düzeltmesini kullanmak için backend yeni kodla başlatıldıktan sonra tarihsel ekrandan aynı sezon, annual referansı ve aralık için **yeni üretim** başlatılır. Eski işteki **yeniden dene**, profil yükseltme yolu değildir. Kaynak kayıt veya eski sonuç silinmez.

Desteklenmeyen eşit-tarih hatası günlük akışta `daily_same_date_roster_ambiguous`, tarihsel akışta `historical_same_date_roster_ambiguous` olarak sınıflanır. Kontrollü kullanıcı mesajı oyuncu, kaynak tarihi ve maç kimliklerini içerir; SQL veya ham exception içeriği gösterilmez.

## Doğrulama

Saf kontroller gerçek vakaya uygun eksik/null çift inactive girdisini, sıfır/null farkını, 5/10/20 pencere sınırlarını, kimlik/girdi sırasından bağımsız sayıları, çift/üçlü grupları, çelişkili kayıtları ve legacy reddini kapsar. Uzun timeline kontrolü 102/103 sınırını ve grubun tamponlardan düştüğü daha sonraki günleri bağımsız hesapla karşılaştırır.

`SameDateRosterPersistenceVerification`, yalnız geçici PostgreSQL veritabanında eski profil/ready gün parmak izini, sürümler arası yazım reddini, gerçek günlük/tarihsel worker ve yayın yollarını sınar. Gerçek backend veya gerçek üretim işi başlatılmaz; test HTTP host’ları yalnız izole veritabanlarını kullanır.

Sonuçlar: çözüm 0 uyarı / 0 hata ile derlendi. 424 saf kart, 2.912 timeline ve 104 günlük üretim kontrolü; 22 yeni PostgreSQL kontrolü dahil tam backend/API paketinin 48 doğrulama grubu geçti. Yeni PostgreSQL fixture'ı, EF'in süreç genelindeki servis sağlayıcı önbelleğini diğer testlerle paylaşmamak için genel pakette ayrı süreçte çalışır. UI'da 161 test ve Node 24.11.1 ile üretim derlemesi geçti.

Gerçek kaynak 2, PostgreSQL seviyesinde `default_transaction_read_only=on` bağlantısıyla yeniden hesaplandı: **163 gün / 113.751 oyuncu-gün** tamamlandı. Eski 102 günün **70.402 input/result hash'i**, eski profil altında projekte edilerek kayıtlı sonuçlarla birebir eşleşti. V2 aynı kaynakta 103. kesimde reddedilirken V3 sezonun son kesimi olan 13 Nisan 2025'e ulaştı. Bu doğrulama yeni gerçek dataset/job veya yayın oluşturmadı.

Testlerden önce/sonra **54 tablonun tüm sütunları ve satırları**, sıralı tam satır hash'leriyle karşılaştırıldı; **14 view ve 18 migration kaydı** da aynı kaldı. Gerçek backend başlatılmadı; geçici test veritabanları kaldırıldı.

Odaklı komutlar:

```sh
dotnet build NbaBetMotor.sln --no-restore --disable-build-servers -m:1 -p:BuildInParallel=false
dotnet tests/NbaBetMotor.Scraping.Verification/bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll --inactive-roster-only
# NBA_SCRAPE_TEST_CONNECTION_STRING yalnız nba_scrape_workflow_test_ önekli izole DB'yi göstermelidir:
dotnet tests/NbaBetMotor.Scraping.Verification/bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll --inactive-roster-persistence-only
```

Nihai test sayıları ve gerçek kaynağın salt okunur yeniden hesap kanıtı `docs/verification/daily-historical-inactive-v3.json` dosyasında tutulur.
