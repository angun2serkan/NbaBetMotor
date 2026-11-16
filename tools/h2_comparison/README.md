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
