# İkinci yarı süre araştırması v2 — geliştirme checklist'i

**Sıradaki adım R05 — Süre trendi, rol ve kadro fırsatı.** R04 sonuçları H2 süre modeli sayfasında ve Reports’ta yayımlandı. ±1 dakika ve en az 5 maç ayarında dört sezonun 110.942 oyuncu-maç kaydından 63.457 tanesinde geçmişe dayalı H2 beklentisi hesaplandı. H2 ekranındaki checklist işaretlerini kullanıcı yönetir.

Amaç, nihai önem, DB/backend/UI kapsamı, bağımlılık ve kabul koşulları: [ayrıntılı geliştirme planı](ikinci-yari-sure-arastirmasi-v2-gelistirme-plani.md).

- [ ] **R00** — Hedef ve kapsam sözleşmesi.
- [x] **R01** — Günlük sezon içi test protokolü, kalıcı test tanımları, Reports ve model açıklamaları.
- [x] **R02** — Kaynak ve erişilebilirlik envanteri; UI ve Reports’ta gerçek dört sezon raporu.
- [x] **R03 öncesi ara geliştirme** — Depth chart çekimi ile takım kontrolünü ayır; sürümlü kontrol/not/ilerleme, hızlı takım geçişleri ve toplu sorgular. [Rapor](../architecture/depth-chart-calisma-alani-ve-performans.md).
- [x] **R03 öncesi kart arayüzü** — Oyuncu kartı üretimi ile arşivi ayır; sayfalı yayın/oyuncu listeleri, açık detay seçimi, yayın sürümü doğrulaması ve toplu sorgular. [Rapor](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md).
- [x] **R03** — Sürümlü ortak devre girdisi ve gerçekleşen H2 hedefi. [Uygulama ve kanıt](../architecture/h2-sure-modeli-r03-devre-kayitlari.md).
- [x] **R04** — Benzer H1 sürelerinde beklenen H2, depth chart grupları, örnek yeterliliği ve gerçekleşen takım dakikaları. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r04-h1-h2-rol-analizi.md).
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
| 14 Kasım 2026 | R04 | Tamamlandı | Dört sezonluk H1–H2 analizi yayımlandı. Birinci tercihlerde 22.777/33.453, ikinci tercihlerde 14.156/31.821 oyuncu-maçta beş karşılaştırılabilir geçmiş maç bulundu. R05 sırada. |
| 14 Kasım 2026 | R03 | Tamamlandı | Lakers–Nuggets kontrolü ve dört sezonun kapsam raporu Reports’ta. 9.528 H1 sıfırı korundu. Değerlendirme döneminde 16 review maçı ve iki hatalı maç dışlandı. Sonraki adım R04. |
| 12 Kasım 2026 | Oyuncu kartları ara geliştirmesi | Tamamlandı | Ayrı üretim/arşiv menüleri; çalışma detayları modal, arşivde aşamalı seçim; kart formülleri ve mevcut yayınlar korundu. İzole API/DB, UI ve gerçek salt okunur tarayıcı doğrulaması. R03 açık. [Uygulama ve kanıt](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md). |
| 12 Kasım 2026 | Depth chart ara geliştirmesi | Tamamlandı | Çekim geçmişi özet tablo + modal; bağımsız takım kontrolü ve sürümlü insan kontrol kaydı; sorgu sayısı regresyonları; ayrı takım/maç/layout okumaları. Takımlar kullanıcı adına onaylanmadı; R03 açık. [Uygulama ve kanıt](../architecture/depth-chart-calisma-alani-ve-performans.md). |
| 12 Kasım 2026 | R02 | Tamamlandı | Dört sezon, 4.358 review dışı maç, sezon başına 59 ölçüm ve altı sorunun kaynak eşlemesi. Gerçek envanter H2/Reports’ta; ilk sezon günlük seti, yeni oyuncu ve depth chart sınırları ile iki maçtaki 12 geçersiz çeyrek süresi raporlandı. 190 izole API/DB kontrolü, 3.935 sayılı offline kontrol, 208 UI testi ve gerçek mobil/masaüstü akışı geçti. 65 kaynak tablo sayısı korundu. [Uygulama ve kanıt](../architecture/h2-sure-modeli-r02-veri-envanteri.md). Sonraki adım R03. |
| 11 Kasım 2026 | Yeni geliştirme planı | Hazır | 19 adım, altı hipotez, DB/backend/UI ve kabul koşulları tanımlandı; model uygulanmadı. |
| 11 Kasım 2026 | Model karşılaştırma listesi | Onaylandı | Ridge, Random Forest, CatBoost ve EBM; her biri ayrı deney ve Reports raporu. Uygulama adımı R13 açık. |
| 11 Kasım 2026 | R01 | Tamamlandı | Günlük sezon içi protokol, kalıcı tanımlar, Reports ve formüllü model sayfası eklendi. 110 izole API/DB kontrolü, 203 UI testi ve gerçek API’li tarayıcı akışı geçti. [Uygulama ve doğrulama](../architecture/h2-sure-modeli-r01-protokol-ve-raporlar.md). Sonraki adım R02. |
| 11 Kasım 2026 | Eski modülün temizlenmesi | Tamamlandı | Kod/UI kaldırıldı; beş model tablosu ve 4.936 kayıt yedeklenip temizlendi. Build, 3.918 sayılı offline kontrol, 1.929 izole okuma kontrolü ve 196 UI testi geçti. [Temizlik kaydı](../verification/ikinci-yari-sure-v1-temizlik-2026-11-11.md). Yeni uygulama R00 ile başlayacak. |
