# H2 model karşılaştırma çalıştırıcısı

API, Model Karşılaştırma sayfasından başlatılan koşuyu PostgreSQL kuyruğundan alır. Python işlemi, API'nin kullandığı veritabanı bağlantısını alt süreç ortamında alır. Girdi, aynı kaynak koşusuna bağlı dört sezonluk R03–R08 arşivleridir.

Python 3.12 ile bu dizinde bir kez ortamı hazırlayın.

```sh
python3.12 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
.venv/bin/python -m unittest test_models
```

API varsayılan olarak bu dizindeki ortamı kullanır. Farklı bir kurulumda .NET ayarları `H2Comparison:WorkerDirectory` ve `H2Comparison:Python` betiğin ve Python çalıştırılabilir dosyasının yolunu belirler. Windows sanal ortamında çalıştırılabilir dosya `.venv/Scripts/python.exe` konumundadır.

Her araştırmanın tüm sürümleri aynı sezondaki aynı tamamlanmış geçmiş oyuncu-maçlarla eğitilir. Günlük eğitim için en az 30 eksiksiz satır gerekir. Geçmişi yetersiz bir oyuncu kadroda tutulur, kullanılamayan tahmini boş kaydedilir. Model ve seçili özellikler için gerçek bütün tahminler 0–1.440 saniye aralığında saklanır. Rastgele tohum 42'dir. Başlangıç ayarları ve izin verilen model parametreleri `models.py` içinde, bir koşuda kullanılan değerler ve kütüphane sürümleri koşunun kayıtlı ayarlarındadır.

Aynı makinede varsayılan olarak en fazla altı bağımsız sezon/araştırma/model işi paralel yürütülür. Her iş tahminleri önce maç günü için kalıcı yazar. Ardından arşivi gerçekleşen sürelerle eşleştirir ve günlük kontrol noktasını kaydeder. Kaydedilen günlük işlem süresi model eğitimi, tahmin ve tahminlerin arşive yazılmasını içerir. Süreç yeniden başlatıldığında tamamlanan günleri atlar. Arşivlenmiş fakat henüz puanlanmamış günleri aynı tahminlerle tamamlar. Reports yayını dört sezonun karşılaştırmaları hazır olduğunda yapılır.

Kesinti sonrasında arşivdeki tahminlerin korunmasını ve maç günü sınırını kontrol etmek için geçici veritabanı oluşturma yetkisi bulunan bir bağlantıyla `.venv/bin/python verify_recovery.py` çalıştırılabilir. Test kendisine özel bir veritabanı oluşturur ve tamamlandığında kaldırır.

Bir yöneticinin kuyruktaki mevcut koşuyu doğrudan çalıştırması gerektiğinde bağlantı `PGDATABASE`, `PGHOST`, `PGPORT`, `PGUSER` ve ilgili libpq ayarlarından okunur.

```sh
.venv/bin/python worker.py --run-id <koşunun-UUID-değeri> --workers 4
```

## R09 devre farkı ve geçmiş Q4

API bütün koşuları `worker.py` üzerinden başlatır. Bu komut kaydın `requested_settings.scope` alanına göre R09 veya R04–R08 motorunu seçer. Kapsamı bulunmayan eski kayıtlar R04–R08 çalıştırıcısına gider. Eğitim ve özellik kaynakları `training/` dizinindedir. Yönlendirme CLI’ı eğitimden ayrı sürümlenir, böylece arşivdeki iki araştırmanın yazılım imzası yeniden doğrulanabilir. Kesintide mevcut ayar denetimi ve günlük kontrol noktaları kullanılır.

| Sürüm | Bir önceki sürüme eklenen girdiler |
| --- | --- |
| `base` | R08 ham H1 girdi kümesi. Bu girdiler R09’un ortak geçmiş kayıtlarıyla yeniden eğitilir. |
| `margin` | Oyuncunun takımı açısından imzalı devre farkı, mutlak fark ve skorun eksik olup olmadığı. |
| `role_margin` | İlk beş, H1 süresi sıfır olan yedek ve rolü bilinmeyen oyuncular için her iki fark sütunuyla ayrı etkileşim. Referans grup H1’de oynayan yedeklerdir. Ağaçlar ve EBM önceki sürümde de etkileşim öğrenebilir. Bu karşılaştırma bunları ayrıca birer sütun olarak vermenin katkısını ölçer. |
| `q4` | Aynı sezon ve takımdaki son dört kadro kaydında bilinen Q4 sayısı, Q4’te oynama oranı ve ortalama Q4 saniyesi. |

Q4 ortalamasının ve katılım oranının paydası, dört kayıt içinde geçerli Q4 süresi olan maç sayısıdır. Gerçekleşmiş 0:00 bu hesaba girer. Eksik değer payda dışında kalır. Bilinen gözlem sayısı sıfırsa ayrıca tutulan destek sayısı bunu gösterir. Günün maçlarının tamamı için girdiler oluşturulduktan sonra o günün Q4 gözlemleri geçmişe eklenir. Takım veya sezon değişiminde pencere baştan başlar. 18+ dakika alt grubunda gerçekleşen H2 en az 1.080 saniye, büyük eksik tahminde gerçekleşen eksi tahmin en az 180 saniyedir.

`.venv/bin/python -m unittest test_r09` kronoloji, transfer, geçmiş maç penceresi, kadro sıfırları ve kademeli özellik kümelerini denetler.
