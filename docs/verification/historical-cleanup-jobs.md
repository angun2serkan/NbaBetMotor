# Kalıcı tarihsel temizleme doğrulaması

4 Kasım 2026 tarihinde DB migration’ı, kalıcı iş API’si ve bağımsız temizleme worker’ı yalnızca yeni oluşturulmuş `nba_scrape_workflow_test_…` veritabanlarında doğrulandı. Gerçek NBA/ML kayıtları test verisi olarak okunmadı, kopyalanmadı veya silinmedi. Geçici veritabanları test sonunda kaldırıldı.

Makine tarafından üretilen ölçümler: [historical-cleanup-jobs.json](historical-cleanup-jobs.json).

## Doğruluk ve kesinti testleri

117 kontrol geçti. Kontroller; `202` kabulü, aynı anahtarla eşzamanlı kabul/yeniden bulma, kapsam değişmezliği, silme öncesi iptal, kısmi silme sonrası iptal yasağı, duraklatma/devam etme, transaction rollback’i, lease devri ve eski epoch reddi, lease süresi dolan sahibin hata kaydı, eski üretim anahtarlarının yeniden kullanımının engellenmesi ve doğrudan SQL/sahte GUC ile silme girişimlerini kapsıyor.

Gerçek `HistoricalCleanupWorker` ayrı bir test sunucusunda çalıştırıldı; üretim leader kilidi tutulurken kendi lease’iyle işi tamamladı. Silinmekte olan veri setinin gün/oyuncu/model sayısal okumaları `409` döndü. Yayımlanmış kardeş veri setinin ve ham kaynak/yıllık referans/kanonik kayıtların fingerprint’leri değişmedi.

Son backend hata eşleme düzeltmesinden sonra hacim testi tekrarlanmadan 112 yaşam döngüsü kontrolü yeniden geçti. Buna, temizleme kuyruğundayken veri setine bağlı ve henüz veri setine bağlanmamış üretim işleri için retry çağrısının API’nin `409` olarak eşlediği `DailyCardJobConflictException` üretmesi de dahildir. Sonuç: [historical-cleanup-final-lifecycle.json](historical-cleanup-final-lifecycle.json).

EF doğrulaması ile birlikte 4.689 sayılı kontrol içeren ilgili regresyon grupları da geçti: oyuncu kartı kalıcılığı 153, depolama 55, kaynak 57, oyuncu/gün 1.841, kuyruk 78, runtime 48, tarihsel worker 16, yayın 60, model okuma 1.929, okuma API’si 241, üretim API’si 140, günlük worker 22, yıllık yönetim 49. EF ayrıca 32 NBA + 24 ML tablo/14 view, snapshot ve migration down/up işlemlerini doğruladı. Sonuç: [historical-cleanup-regressions.json](historical-cleanup-regressions.json).

## Hacim ölçümü

Sentetik kapsam, incelenen gerçek yarım veri setinin tablo sayılarına göre oluşturuldu:

| Tablo kapsamı | Kayıt |
| --- | ---: |
| Üretim işleri | 4 |
| Veri seti | 1 |
| Gün | 102 |
| Oyuncu-gün | 70.402 |
| Pencere | 281.608 |
| Devre | 563.216 |
| Toplam | 915.333 |

Gerçek writer çıktısındaki tipli ondalık/null alanlar klonlandı. Hızlı sentetik kurulum sırasında yalnızca INSERT doğrulama/üretim sahipliği trigger’ları geçici olarak devre dışı bırakıldı; temizleme başlamadan yeniden açıldı. CHECK constraint’leri, FK’ler, indeksler ve yeni DELETE korumaları ölçüm boyunca aktifti. Normal üretimin doğruluğu ayrı küçük fixture’larda gerçek writer ile sınandı.

| Ölçüm | Sonuç |
| --- | ---: |
| Kalıcı iş kabulü | 725,80 ms |
| Silme döngüsü | 38,52 saniye |
| Parti büyüklüğü / parti sayısı | 5.000 / 191 |
| Parti p95 / maksimum | 508,97 / 858,76 ms |
| Üretimin ortak admission kilidi p95 / maksimum beklemesi | 0,39 / 89,54 ms |
| Eşzamanlı gerçek üretim ve yayın | 418,51 ms |
| Küme WAL artışı, eşzamanlı üretim dahil | 2.419.742.688 bayt |

Devre, pencere ve oyuncu-gün aşamaları sırasıyla yaklaşık 14,38, 18,95 ve 4,48 saniye sürdü. Ölçüm worker’ın partiler arası 100 ms beklemesini içermez; worker dışından aynı DB batch fonksiyonu çağrıldı. Gerçek worker’ın bağımsız çalışması ayrı entegrasyon testiyle doğrulandı.

Bu sonuç tek yerel çalıştırmadır. Toplam test süresi 101,22 saniye olup fixture kurulumunu ve doğrulamaları da içerir. Eski senkron yol için tam hacimde ölçüm alınmadığından hızlanma oranı, üretim p95/SLO’su veya gerçek kullanıcı temizliğinin bitiş süresi çıkarılmamıştır. WAL değeri veritabanına özel olmayıp ölçüm aralığındaki küme artışıdır.

## Tekrar çalıştırma

Önce verification projesi derlenir, ardından `server` dizininden:

```sh
python3 tests/NbaBetMotor.Scraping.Verification/run_durable_cleanup_checks.py
python3 tests/NbaBetMotor.Scraping.Verification/run_durable_cleanup_checks.py --regressions
```

Runner bağlantı bilgisini yerel konfigürasyondan içeride okur; kimlik bilgilerini yazdırmaz. İlk komut kendi boş geçici veritabanını ve sentetik fixture’ını kurar. İkinci komut EF, tarihsel depolama/kaynak, üretim kuyruğu/runtime/worker/yayın, sayısal okuma/API ve günlük/yıllık worker regresyonlarını geçici veritabanlarında çalıştırır.
