# İkinci yarı süre araştırması v2 — geliştirme checklist'i

**Sıradaki model geliştirmesi: R03 — Sürümlü ortak oyuncu-maç snapshotı.** R00 kararları kullanıcıyla kaydedildi; R01 test tanımı/raporlama altyapısı ve R02 veri envanteri tamamlandı. R03 öncesi depth chart kontrolü ile oyuncu kartları üretim/arşiv ayrımı ve okuma performansı ara geliştirmeleri tamamlandı. Kullanıcı takım kontrollerini **Depth Charts**, hazır kart incelemesini **Oyuncu kartları** sayfasından yapabilir. R03 henüz uygulanmadı; UI checklist tikleri kullanıcı tarafından elle yönetilir.

Amaç, nihai önem, DB/backend/UI kapsamı, bağımlılık ve kabul koşulları: [ayrıntılı geliştirme planı](ikinci-yari-sure-arastirmasi-v2-gelistirme-plani.md).

- [ ] **R00** — Hedef ve kapsam sözleşmesi.
- [x] **R01** — Günlük sezon içi test protokolü, kalıcı test tanımları, Reports ve model açıklamaları.
- [x] **R02** — Kaynak ve erişilebilirlik envanteri; UI ve Reports’ta gerçek dört sezon raporu.
- [x] **R03 öncesi ara geliştirme** — Depth chart çekimi ile takım kontrolünü ayır; sürümlü kontrol/not/ilerleme, hızlı takım geçişleri ve toplu sorgular. [Rapor](../architecture/depth-chart-calisma-alani-ve-performans.md).
- [x] **R03 öncesi kart arayüzü** — Oyuncu kartı üretimi ile arşivi ayır; sayfalı yayın/oyuncu listeleri, açık detay seçimi, yayın sürümü doğrulaması ve toplu sorgular. [Rapor](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md).
- [ ] **R03** — Sürümlü ortak oyuncu-maç snapshotı.
- [ ] **R04** — H01: geçmiş H1/H2 ve güvenilirlik.
- [ ] **R05** — H02: trend, rol ve kadro fırsatı.
- [ ] **R06** — H03: güncel H1 sapması.
- [ ] **R07** — H04: faul yükü.
- [ ] **R08** — H05: bütün H1 performansı.
- [ ] **R09** — H06: skor farkı × rol.
- [ ] **R10** — Altı araştırma raporu ve inceleme UIı.
- [ ] **R11** — Referanslar ve ortak dakika tahsisi.
- [ ] **R12** — Kontrollü özellik katkısı deneyleri.
- [ ] **R13** — Ridge, Random Forest, CatBoost ve EBM'yi ayrı deney ve raporlarla karşılaştır.
- [ ] **R14** — Oynama olasılığı ve ortak belirsizlik.
- [ ] **R15** — Deney yönetimi ve UI akışı.
- [ ] **R16** — Tam sezon doğrulaması ve seçim kararı.
- [ ] **R17** — Dört sezonun model karşılaştırma raporlarını tamamla.
- [ ] **R18** — Skor modeline kronolojik çıktı sözleşmesi.

## İlerleme kaydı

| Tarih | İş | Durum | Kanıt / sonraki adım |
| --- | --- | --- | --- |
| 12 Kasım 2026 | Oyuncu kartları ara geliştirmesi | Tamamlandı | Ayrı üretim/arşiv menüleri; çalışma detayları modal, arşivde aşamalı seçim; kart formülleri ve mevcut yayınlar korundu. İzole API/DB, UI ve gerçek salt okunur tarayıcı doğrulaması. R03 açık. [Uygulama ve kanıt](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md). |
| 12 Kasım 2026 | Depth chart ara geliştirmesi | Tamamlandı | Çekim geçmişi özet tablo + modal; bağımsız takım kontrolü ve sürümlü insan kontrol kaydı; sorgu sayısı regresyonları; ayrı takım/maç/layout okumaları. Takımlar kullanıcı adına onaylanmadı; R03 açık. [Uygulama ve kanıt](../architecture/depth-chart-calisma-alani-ve-performans.md). |
| 12 Kasım 2026 | R02 | Tamamlandı | Dört sezon, 4.358 review dışı maç, sezon başına 59 ölçüm ve altı sorunun kaynak eşlemesi. Gerçek envanter H2/Reports’ta; ilk sezon günlük seti, yeni oyuncu ve depth chart sınırları ile iki maçtaki 12 geçersiz çeyrek süresi raporlandı. 190 izole API/DB kontrolü, 3.935 sayılı offline kontrol, 208 UI testi ve gerçek mobil/masaüstü akışı geçti. 65 kaynak tablo sayısı korundu. [Uygulama ve kanıt](../architecture/h2-sure-modeli-r02-veri-envanteri.md). Sonraki adım R03. |
| 11 Kasım 2026 | Yeni geliştirme planı | Hazır | 19 adım, altı hipotez, DB/backend/UI ve kabul koşulları tanımlandı; model uygulanmadı. |
| 11 Kasım 2026 | Model karşılaştırma listesi | Onaylandı | Ridge, Random Forest, CatBoost ve EBM; her biri ayrı deney ve Reports raporu. Uygulama adımı R13 açık. |
| 11 Kasım 2026 | R01 | Tamamlandı | Günlük sezon içi protokol, kalıcı tanımlar, Reports ve formüllü model sayfası eklendi. 110 izole API/DB kontrolü, 203 UI testi ve gerçek API’li tarayıcı akışı geçti. [Uygulama ve doğrulama](../architecture/h2-sure-modeli-r01-protokol-ve-raporlar.md). Sonraki adım R02. |
| 11 Kasım 2026 | Eski modülün temizlenmesi | Tamamlandı | Kod/UI kaldırıldı; beş model tablosu ve 4.936 kayıt yedeklenip temizlendi. Build, 3.918 sayılı offline kontrol, 1.929 izole okuma kontrolü ve 196 UI testi geçti. [Temizlik kaydı](../verification/ikinci-yari-sure-v1-temizlik-2026-11-11.md). Yeni uygulama R00 ile başlayacak. |
