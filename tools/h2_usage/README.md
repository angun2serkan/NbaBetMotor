# R14 arşiv incelemesi

Mevcut R04–R13 tahminleri, oyuncunun ilgili maçtan önceki aynı takım/sezon süre geçmişiyle eşleştirilir. Kaynak sayısı 276, maç adayı sayısı 110.942'dir. Geçmiş pencere ve takım sıralaması bütün kaynaklarda ortaktır.

H2 karşılaştırma Python ortamı ve proje PostgreSQL bağlantısıyla, bu dizinde komutlar aşağıdaki sırayla kullanılabilir.

```sh
../h2_comparison/.venv/bin/python prepare_inputs.py --workspace /tmp/h2-r14-inputs
../h2_comparison/.venv/bin/python run.py --workspace /tmp/h2-r14-inputs
../h2_comparison/.venv/bin/python -m unittest test_history
../h2_comparison/.venv/bin/python export_summary.py --run 2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f --proof /tmp/h2-r14-groups.json
```

Girdi hazırlığı arşivlenmiş snapshot ve özellik sürümlerinden dosyaları yeniden üretir. Dosyaların SHA-256 değerleri R13 yayınıyla eşleşmelidir. Yayın komutu kayıtlı tahminleri okur ve kaynak başına bir transaction ile inceleme deposuna aktarır. Kaynak sayıları, gerçek sayı hassasiyetindeki tahmin özetleri ve takım toplamları doğrulanır. Bir kesintiden sonra aynı komut tamamlanmış kaynakları tekrar kullanır.

İlk kaynak türlerini kontrol etmek için `--stop-after 3` kullanılabilir. Tam yayın bütün 276 kaynak hazır olduğunda görünür olur. `--proof /absolute/path/report.json` ile kapsam, geçmiş ve kaynak sürümlerinin özeti yazılır.

Geçmiş hesabı için son 5/10/20 **kadro kaydı** seçilir ve bu kayıtlardaki geçerli eşlenmiş H1+H2 süreleri ortalamaya girer. Geçerli sıfırlar gözlemdir. Geçmişi olmayan oyuncunun ortalaması ve sırası boştur. Aynı günün kayıtları geçmişe birlikte eklenir. Sıra eşitlikleri rasyonel ortalamalarla hesaplanır.

Veritabanına aktarımın ardından `ml.h2_usage_rows`, `ml.h2_usage_windows`, `ml.h2_usage_sources` ve `ml.h2_usage_forecasts` istatistikleri PostgreSQL `ANALYZE` ile güncellenir. Liste ve detay API'leri yalnız tamamlanmış yayına erişir.
