# R14 rol ve iki aşamalı süre deneyleri

Bu çalışma, mevcut R13 çekirdek tahminlerini değişmez referans olarak kullanır. Dört ailede onar yöntem aynı 110.942 oyuncu-maç üzerinde karşılaştırılır. Öğrenme ve kalibrasyon aynı sezonun önceki NBA günleriyle yapılır. 2022–2023 sezonunda 1 Ocak 2023 öncesi maçlar ilk eğitim geçmişidir. Belirlenen dört sezon araştırma kapsamındadır; 2025–2026 da geliştirme verisidir.

## Çalıştırma

Önce uygulamanın EF migration'larını uygulayın. PostgreSQL bağlantısı standart `PGHOST`, `PGPORT`, `PGUSER`, `PGPASSWORD`, `PGDATABASE` değişkenlerinden alınır. Python bağımlılıkları `../h2_comparison/requirements.txt` ile ortaktır. Parolaları komut satırı argümanına veya arşiv raporuna yazmayın.

```sh
python tools/h2_hurdle/train.py --workspace /private/tmp/h2-r14b-publication --workers 8
python tools/h2_hurdle/training/export_training_metadata.py --workspace /private/tmp/h2-r14b-publication
python tools/h2_hurdle/publish.py --workspace /private/tmp/h2-r14b-publication \
  --run-id 26c22ff7-e446-56c0-a588-8db54d96e694 --proof /private/tmp/r14b-publication.json
```

`train.py` kaynak R13 girdilerini yeniden oluşturabilir. Daha önce doğrulanmış paketlerle çalışmak için `--cached-inputs /private/tmp/h2-r13-publication/inputs` eklenebilir. Kaynak, ayar ve kod özetleri deney kimliğine girer. Günlük tahmin paketlerinde güncel H2 sonucu bulunmaz. [Eğitim ayrıntıları](training/README.md).

## Kontrollü karşılaştırmalar

| Yöntem | Soru |
| --- | --- |
| `single_core` | Aynen korunan R13 çekirdek referansı ne yapıyor? |
| `single_role` | Göreli süre sırası, kadro içi pay ve geçmiş desteği katkı sağlıyor mu? |
| `group_corrected` | Önceki günlerde üretilmiş tahmin hatalarından öğrenilen düzeltme faydalı mı? |
| `hurdle_core_both` | Aynı çekirdek girdilerle oynama ve pozitif süreyi ayırmak faydalı mı? |
| `hurdle_role_none` | Rol bilgili iki aşamada devre farkı çıkarıldığında ne oluyor? |
| `hurdle_role_probability` | Devre farkı yalnız oynama aşamasında ne sağlıyor? |
| `hurdle_role_duration` | Devre farkı yalnız süre aşamasında ne sağlıyor? |
| `hurdle_role_both` | Devre farkı iki aşamada birlikte ne sağlıyor? |
| `joint_core`, `joint_role` | Aynı iki aşamalı modellerin ortak takım dağılımı ne sağlıyor? |

Ham iki aşamalı beklenti `p × μ` olarak tanımlıdır. Burada `p=P(H2>0|X)`, `μ=E(H2|H2>0,X)` olur. Operasyonel nokta tahmini, R11'in 0–24 dakika sınırları ve 120 takım dakikasıyla dağıtılır. Bu işlem ham olasılığı değiştirmez; ham yardımcı çıktılar ayrıca etiketlenir.

Grup düzeltmesi, geçmiş doğrudan tek-aşamalı rol tahminlerindeki `gerçekleşen − ham tahmin` medyanını kullanır. Küçük gruplar küçültülür. Süre dilimi ve düzeltme gücü önceki günlerin **120 dakika dağıtımından sonraki** mutlak hatalarıyla seçilir. Sıfır düzeltme de adaydır.

## Ortak takım senaryoları

Takım-maç başına 256 tekrar kullanılır. Önceki günlerin örneklem dışı olasılıklarıyla isotonic kalibrasyon yapılır. En az beş katılım koşulu, Bernoulli dağılımına tam koşullama ile uygulanır. Önceki takım-maçın pozitif süre hataları blok olarak çekilir ve geçmiş rol sırasındaki konuma göre mevcut oyunculara eşlenir. Her tekrarda katılmayan oyuncu sıfır, katılan oyuncu 1–1440 saniye ve takım toplamı 7200 saniyedir.

Nihai olasılık, ortalama beklenti, pozitif koşullu ortalama, medyan ve P10/P90 aynı saklı matristen hesaplanır. Marjinal oyuncu medyanlarının veya aralık uçlarının toplamı takım bütçesi değildir. Ortalama beklentilerinin toplamı 7200 saniyedir; tam saniyeli nokta tahmini de aynı bütçeye dağıtılır.

Kalibrasyon için en az 100 önceki olasılık ve iki sınıfta en az onar kayıt gerekir. Ortak senaryo için en az beş geçmiş NBA günü, 20 takım bloğu ve 100 pozitif süre hatası gerekir. Son 512 uygun takım bloğu tutulur. Aynı devre farkı aralığında en az 20 blok varsa bu bağlam kullanılır. Belirsizlik ölçeği önceki günlerdeki yüzde 80 aralık skoru ile seçilir. Varsayılan ölçek 1, diğer adaylar 0,75 ve 1,25'tir.

## Eksik destek ve toparlanma

Olasılık, pozitif ortalama ve senaryo desteği ayrı kaydedilir. Süre öğrenicisi henüz desteklenmiyorsa nokta tahmini özgün B2 ile tamamlanır. Gerçekten öğrenilmiş bir olasılık varsa korunur. B2 nokta tahmininden olasılık veya aralık üretilmez. Ortak dağılım desteklenmiyorsa kendi iki aşamalı nokta tahmini kullanılır; son senaryo yardımcı çıktıları boş kalır.

`h2_hurdle_days` eğitim checkpoint'idir. Türetilmiş tahminler, günlük önceki-veri kaydı ve sıkıştırılmış senaryolar NBA günü/model başına aynı transaction'da saklanır. Bundan sonra o günün sonuçları sonraki günlerin durumuna girer. Tekrar çalıştırma tam günlük checkpoint'leri korur ve kod özetini doğrular. Ana rapor ve 40 alt rapor, koşu tamamlandığında Reports'a görünür olur.

## Bağımsız doğrulama

```sh
python tools/h2_hurdle/training/verify_archive.py --help
python tools/h2_hurdle/training/verify_fits.py --help
python tools/h2_hurdle/verify_calibration.py --help
python tools/h2_hurdle/verify_publication.py \
  --run-id 26c22ff7-e446-56c0-a588-8db54d96e694 \
  --api http://127.0.0.1:5317 --proof /private/tmp/r14b-independent.json
```

Bağımsız kontroller kaynak R13 saniyelerini, tüm takım bütçelerini, günlük geçmiş sınırlarını, bütün senaryo matrislerini ve onlardan türeyen çıktıları denetler. Canlı API ölçümleri Decimal hata yönleri ve maç kümeli belirsizlik hesabıyla yeniden hesaplanır. Kalibrasyon denetleyicisi geçmiş düzeltme adaylarını, olasılık eşiklerini ve aralık ölçeği seçimlerini kalıcı kayıtlardan yeniden kurar.
