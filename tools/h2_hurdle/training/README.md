# R14: günlük rol ve iki aşamalı eğitim

Bu araç, R13'te kaydedilmiş **o güne kadar seçilen çekirdek ayarları** kullanır. Her sezon kendi geçmişiyle eğitilir; aynı NBA gününün hiçbir sonucu o günkü eğitimde veya rol girdisinde yer almaz. 2022–2023 sezonunda 1 Ocak 2023 öncesi maçlar eğitim geçmişidir; raporlanan tahminler bu tarihte başlar.

Her model ve günde yedi bileşen birer kez eğitilir: göreli rollü tek aşamalı regresyon; üç girdi kümesinde oynama sınıflandırıcısı ve pozitif süre regresyonu. Bunlardan altı karşılaştırma üretilir. `single_core`, R13 arşivinden aynen kullanılır. Raporlama katmanı grup düzeltmesini ve ortak takım senaryolarını yalnız geçmiş günlerin tahmin hatalarından üretir.

`P(H2>0 | X)` ve `E(H2 | H2>0, X)` ayrı öğrenilir; ham süre tahmini bunların çarpımıdır. Ridge ailesinin olasılık bileşeni L2 lojistik regresyondur; süre bileşeni Ridge'dir. Diğer ailelerde ilgili sınıflandırıcı ve regresör kullanılır. Olasılık için 30 geçmiş uygun satır, pozitif süre için 30 geçmiş pozitif satır gerekir. Olasılık desteklenip süre desteklenmiyorsa olasılık korunur; süre ve çarpım eksik kalır. Tek aşamalı regresyondan olasılık türetilmez.

Göreli rol, maç öncesindeki aynı takım/sezon normal süre ortalamasından oluşur: mevcut kadrodaki yarışma sırası, kadrodaki bilinen ortalamaların toplamındaki pay, geçmiş maç sayısı ve geçmişi olmayan oyuncu bayrağı. Takım değiştiren oyuncunun yeni takım geçmişi sıfırdan başlar. Geçmişi olmayan oyuncu kapsamdan çıkarılmaz.

```sh
PGDATABASE=nba_bet_motor tools/h2_comparison/.venv/bin/python tools/h2_hurdle/train.py \
  --workspace /private/tmp/h2-r14b-publication \
  --cached-inputs /private/tmp/h2-r13-publication/inputs --workers 8
```

`--cached-inputs` verilmezse sabitlenmiş R13 girdileri veritabanı kaynaklarından yeniden oluşturulur. Girdi, ayar seçimi, eğitim kodu ve paket sürümü özetleri çalışma kimliğine dahildir. Altı varyantın günlük paketleri tek işlemde kaydedilir; tekrar çalıştırma tamamlanmış günleri yeniden eğitmez. Her paket yalnız kimlik, ham tahmin, olasılık ve pozitif koşullu ortalama taşır. Gerçekleşen H2 paket içinde bulunmaz.

`export_training_metadata.py` her model/gün için gerçek kurucu ayarlarını ve son eğitim gününü dışarı verir. `verify_archive.py` tüm paketlerin kapsamını, eğitim sayısını, kaynak rol verilerini, çarpımı ve değer sınırlarını denetler. `verify_fits.py` dört sezon ve dört ailede 112 bağımsız bileşen eğitimini yaparak 96 varyant çıktısını karşılaştırır. `verify_layout.py`, aynı sayısal verilerin C/F bellek düzeninde lojistik yakınsamayı ne kadar değiştirdiğini ayrıca belgeler; bağımsız tekrar aynı hesaplama düzeninde ve gevşetilmeyen hata eşiğiyle doğrulanır. `test_training.py`, aynı günün geçmişe karışmamasını, kısmi olasılık desteğini ve bileşen paylaşımını sınar.
