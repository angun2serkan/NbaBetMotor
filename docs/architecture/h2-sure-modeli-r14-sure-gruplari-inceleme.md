# R14 ilk bölüm · Mevcut H2 tahminlerini süre gruplarında inceleme

R14'ün ilk bölümü, geçmiş çalışmalarda kaydedilmiş tahminleri oyuncunun maç öncesi dakika düzeyi ve takım içi sırasıyla değerlendirir. Ana ölçüler H2 ortalama mutlak hatası, fazla tahmin, eksik tahmin ve tam eşleşme oranlarıdır.

16 Kasım 2026 yayını tamamlandı. R14'ün rol ve iki aşamalı model deneyleri de tamamlandı. [İkinci bölümün sonuçları ve doğrulaması](h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).

## Kullanım

**H2 Süre Modeli → R14 — Süre gruplarında tahmin hatası** bölümünü ayrı Aç/Kapat butonuyla açın. Arşiv raporunu seçin. Aynı rapor Reports başlık listesinden modalda açılır.

İlk seçim R13 CatBoost/çekirdek ve geçmişten seçilen ayar yoludur. Tahmin aşaması takımın 120 dakikasına dağıtım sonrasıdır. Geçmiş pencere sezon içi, dilim genişliği 8 dakikadır.

| Seçim | Gösterdiği |
| --- | --- |
| Çalışma, model ve deney | Kaynak tahminin hangi araştırma ve ayardan geldiği |
| Ham / dağıtım sonrası | Seçili kaynağın saklı veya sürümlü olarak tekrar üretilmiş tahmin aşaması |
| Süre grupları | Oyuncunun maç öncesi ortalama tam maç süresine göre X–Y dakika grupları |
| Tekil sıra | Aynı maç kadrosunda geçmiş süre ortalamasına göre 1., 2., 3.… sıradakiler |
| İlk k | İlk 1, ilk 2, ilk 3… oyuncudan oluşan kümülatif gruplar |
| Geçmiş pencere | Sezon içi veya son 5/10/20 kadro maçı |
| İkinci kaynak | Aynı aşama ve oyuncu-maçlarda iki yöntemin hata farkı |

Sezon, takım/sezon, geçmiş süre aralığı, güncel H1, devre farkı, geçmiş gözlem sayısı, depth chart ilk beş, gerçek maç ilk beş ve tahminin B2 ile tamamlanması ayrıntı incelemelerini destekler. Takım kimlikleri sezona bağlıdır ve seçeneklerde sezonlarıyla gösterilir.

Ana tabloda oyuncu-maç sayısı, MAE ve üç yüzde görünür. MAE grafiği ile yüzde dağılımı birlikte çizilir. Grup ayrıntısında tarih, takım, oyuncu, geçmiş ortalama, sıra, H1, tahmin edilen H2, gerçekleşen H2 ve mutlak hata sayfalı olarak okunur.

## Geçmiş süre hesabı

Gruplama aynı takım ve sezonda, ilgili NBA maç gününden önceki kadro kayıtlarını kullanır. H1 ve H2'si birlikte geçerli olan maçın normal süre toplamı paya eklenir. Geçerli 0:00 maç paydaya da girer. Son 5/10/20 penceresi önceki kadro kayıtlarından seçilir. Bu kayıtlardaki geçerli eşlenmiş sürelerin sayısı ve toplamı ayrıca saklanır.

```text
geçmiş ortalama tam maç süresi = geçmiş normal H1+H2 toplamı / geçerli geçmiş maç sayısı
H2 hatası = seçilen aşamadaki tahmin − gerçekleşen Q3+Q4 saniyesi
MAE = ortalama(abs(H2 hatası))
```

2022–2023'ün 1 Ocak öncesindeki maçları geçmiş hesabına katılır. Güncel maç ve aynı günün diğer maçları geçmişe girmez. Uzatma süreleri hesaba katılmaz.

Geçmişi olmayan oyuncunun ortalaması ve sırası boş kalır, sonuçları ayrı grupta gösterilir. Takım değiştiğinde yeni takımın aynı sezon geçmişi esas alınır. Depth chart hiyerarşisi proje kararına uygun sezonluk kaynakla etiketlenir.

Sıralama o maçtaki aday kadroda yapılır. Eşit ortalamalar aynı sırayı paylaşır. İlk k grubu sınırda eşitlik varsa k'dan fazla oyuncu içerebilir. Kümülatif gruplar birbirini içerir. Özet kapsam gerçek oyuncu-maç sayısından hesaplanır.

Kaynak hassasiyetinde pozitif hata fazla, negatif hata eksik, tam sıfır eşleşmedir. Ekrandaki yuvarlama bu sınıfları değiştirmez. Oranların paydası seçili kapsamda geçerli tahmini bulunan oyuncu-maçlardır.

## Arşiv kapsamı

Yayın kimliği `2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f`. Ana kaynak R13 `ca7dd542-9935-51ab-ac00-7497291d741a` ve onun sürümü sabit R03–R12 kaynak zinciridir.

| Kaynak | Tahmin kaynağı sayısı | Aşama |
| --- | ---: | --- |
| R04–R09 dört model ve girdi sürümleri | 100 | Arşivdeki ham tahmin |
| R11 üç referans ve dört öğrenici | 7 | Özgün ham ve dağıtılmış tahmin |
| R12 ekleme/çıkarma ve bileşen sürümleri | 116 | Kayıtlı ham tahmin, özgün B2 tamamlama ve dağıtım kuralı |
| R13 sabit ayarlar, seçilen ayarlar ve günlük seçim yolları | 53 | Kayıtlı ham tahmin, özgün B2 tamamlama ve dağıtım kuralı |
| **Toplam** | **276** | Kaynakta kullanılabilen aşamalar |

R10 raporları önceki araştırmaların özetidir. Sayısal inceleme bağlı R04–R09 kaynakları üzerinden yapılır.

110.942 oyuncu-maç için dört geçmiş pencere, toplam 443.768 gruplama kaydı vardır. Her kaynakta aday anahtarları korunur. Kullanılamayan özgün model tahmini boş saklanır. R12/R13 kaynaklarındaki B2 tamamlama, kaynak deneyin kurallarına göre işaretlenir.

Ham tahminlerin tamamı aynı aşamada karşılaştırılabilir. R04–R09 için dağıtım sonrası seçim kaynak aşaması olarak sunulmaz. Kullanıcı ikinci kaynak seçtiğinde aynı maç/takım/oyuncu ve aynı gerçekleşen hedef üzerindeki ortak tahminler ölçülür. Kaynakların toplam aday, kullanılabilir tahmin ve eşleşen tahmin sayıları ekranda görünür.

Bir gruptaki pozitif karşılaştırma kazancı, ikinci kaynağın MAE'sinden birinci kaynağın MAE'sinin çıkarılmasıdır. Doğrudan tahmin ve B2 tamamlama sayıları ayrı gösterilir. B0/B1/B2 kaynağının kendi çıktısı referans tahminidir.

## Ön incelemeyle eşleşen varsayılan sonuç

Sezon içi geçmiş ve R13 CatBoost/çekirdek dağıtılmış tahminleri için:

| Geçmiş ortalama tam maç süresi | Oyuncu-maç | H2 MAE (sn) | Fazla % | Eksik % | Tam eşleşme % |
| --- | ---: | ---: | ---: | ---: | ---: |
| 0–8 dakika | 26.917 | 140,26 | 66,00 | 33,56 | 0,44 |
| 8–16 dakika | 19.598 | 181,20 | 56,02 | 43,68 | 0,30 |
| 16–24 dakika | 21.607 | 187,69 | 51,24 | 48,62 | 0,14 |
| 24–32 dakika | 26.674 | 185,00 | 46,63 | 53,18 | 0,19 |
| 32+ dakika | 14.018 | 169,54 | 41,13 | 58,63 | 0,24 |
| Geçmişi yok | 2.128 | 154,65 | 54,93 | 44,64 | 0,42 |

Sekiz dakikalık varsayılan grafik 32–40 ve 40–48 aralıklarını ayrı gösterir. Tablodaki 32+ satırı bu iki aralığın birleşimidir. Geçmiş süre üst sınırı 48 dakika, H2 hedef üst sınırı 24 dakikadır. Yüzdelerde yuvarlama farkı olabilir.

Bu sonuçlar eski tahminleri yeni gruplarla betimler. Rol bilgisine veya grup düzeltmesine bağlı ek tahmin kazancı R14'ün sonraki deneylerinde ölçülecektir.

## Saklama ve sorgular

Migrasyon `20261116200000_AddH2UsageAnalysis` yalnız arşiv incelemesinin türetilmiş tablolarını ekler. Oyuncu-maç ve geçmiş pencere kayıtları bir kez, her kaynağın ham/dağıtılmış değeri aynı tahmin satırında saklanır. Pencere seçimi tahmin kayıtlarını çoğaltmaz.

Her kaynak kendi işleminde kaydedilir ve sayı/özet doğrulamasıyla kontrol noktasına bağlanır. Yayın bütün kaynaklar tamamlandığında görünür. Kesintiden sonra aynı kaynaklar ve kod sürümüyle tamamlanan kaynaklar tekrar kullanılabilir.

Liste, seçenekler ve sayfalı oyuncu-maç uçları seçili kaynağı okur. Grup istatistikleri SQL'de filtrelenerek hesaplanır. Tam kaynak arşivi tarayıcıya taşınmaz.

| Uç | Kullanım |
| --- | --- |
| `GET /api/models/h2-minutes/usage` | İnceleme raporlarının sayfalı başlık listesi |
| `GET /api/models/h2-minutes/usage/progress` | Kaynak hazırlama ilerlemesi |
| `GET /api/models/h2-minutes/usage/{id}/options` | Kaynak kataloğu, takımlar ve başlangıç seçimi |
| `GET /api/models/h2-minutes/usage/{id}/metrics` | Seçili filtrelerin grup ölçümleri ve karşılaştırması |
| `GET /api/models/h2-minutes/usage/{id}/players` | Seçili grubun sayfalı oyuncu-maçları |
| `GET /api/reports/{id}` | Reports'taki arşiv inceleme raporu |

## Doğrulama ve sayısal arşiv

| Kontrol | Sonuç |
| --- | --- |
| Bağımsız geçmiş süre ve sıra hesabı | Dört pencerede 443.768 kayıt eşleşti. Pay, payda, ortalama, sıra ve son geçmiş günü kontrol edildi. |
| Özgün tahminlerle tam karşılaştırma | R04–R11 kaynaklarındaki 11.870.794 tahmin satırı sayısal hassasiyet korunarak eşleşti. |
| Saklı günlük tahminlerden örneklem kontrolü | Sekiz tarihte R12/R13 kaynaklarının 127.257 oyuncu tahmini ve 9.802 takım dağıtımı bağımsız hesapla eşleşti. |
| Takım bütçesi | Arşivde dağıtılmış tahmini bulunan bütün tam takımlarda toplam 7.200 saniye. |
| Canlı filtre ve grup ölçümleri | 16 seçimde 143 grup/özet ölçümü, eşlenmiş karşılaştırma ve belirsizlik aralıkları bağımsız Python hesabıyla doğrulandı. |
| API ve veritabanı | 821 izole kontrol geçti. Kaynak hassasiyetindeki küçük pozitif hatanın tam eşleşme sayılmaması ve tek maçta belirsizlik aralığının boş olması da test edildi. |
| UI | 263 birim testi, gerçek yayında 21 ve örnek veride 20 tarayıcı kontrolü ile üretim derlemesi geçti. |

[Yayın ve kaynak özeti](../verification/h2-r14-sure-gruplari-2026-11-16.json), [varsayılan kaynağın dört penceredeki sayısal sonuçları](../verification/h2-r14-grup-sonuclari-2026-11-16.json), [bağımsız geçmiş kontrolü](../verification/h2-r14-gecmis-sure-kontrolu-2026-11-16.json), [tahmin arşivi kontrolü](../verification/h2-r14-tahmin-arsivi-kontrolu-2026-11-16.json) ve [canlı ölçüm kontrolü](../verification/h2-r14-olcum-kontrolu-2026-11-16.json).

## Tekrar üretim

`server` dizininde H2 karşılaştırma Python ortamı ve proje PostgreSQL bağlantısıyla çalışır. Girdi hazırlama mevcut kaynak snapshot'larından aynı sürümdeki özellikleri tekrar üretir.

```sh
tools/h2_comparison/.venv/bin/python tools/h2_usage/prepare_inputs.py \
  --workspace /tmp/h2-r14-inputs
tools/h2_comparison/.venv/bin/python tools/h2_usage/run.py \
  --workspace /tmp/h2-r14-inputs
tools/h2_comparison/.venv/bin/python tools/h2_usage/verify_history.py \
  --run 2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f --inputs /tmp/h2-r14-inputs/inputs
tools/h2_comparison/.venv/bin/python tools/h2_usage/verify_archive.py \
  --run 2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f
tools/h2_comparison/.venv/bin/python tools/h2_usage/verify_metrics.py \
  --run 2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f --api http://127.0.0.1:5316
```
