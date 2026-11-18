# İkinci yarı süre araştırması v2 — geliştirme checklist'i

**R14 tamamlandı.** Arşiv incelemesi, dört modelde rol/grup düzeltmesi, iki aşamalı süre ve ortak takım senaryoları H2 Süre Modeli ile Reports'ta hazır. 40 yöntem, 4.437.680 tahmin ve 41 yeni rapor yayımlandı. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md). Sıradaki adım R15. H2 ekranındaki checklist işaretlerini kullanıcı yönetir.

R07, R08, R09 ve R14’te yeni tahminler R05 ile ortak oyuncu-maçlarda karşılaştırılacak. Her raporda hatanın büyüklüğü ve yönü gösterilecek. R06’nın oyuncu rolleri ve devre farkı aralıklarına R14’te geçmiş süre dilimleri, tekil sıra ve ilk k grupları eklenir. [Ayrıntılı geliştirme planı ve ortak karşılaştırma düzeni](ikinci-yari-sure-arastirmasi-v2-gelistirme-plani.md#r06-sonrasında-ortak-karşılaştırma-düzeni).

- [ ] **R00** — Hedef ve kapsam sözleşmesi.
- [x] **R01** — Günlük sezon içi test protokolü, kalıcı test tanımları, Reports ve model açıklamaları.
- [x] **R02** — Kaynak ve erişilebilirlik envanteri; UI ve Reports’ta gerçek dört sezon raporu.
- [x] **R03 öncesi ara geliştirme** — Depth chart çekimi ile takım kontrolünü ayır; sürümlü kontrol/not/ilerleme, hızlı takım geçişleri ve toplu sorgular. [Rapor](../architecture/depth-chart-calisma-alani-ve-performans.md).
- [x] **R03 öncesi kart arayüzü** — Oyuncu kartı üretimi ile arşivi ayır; sayfalı yayın/oyuncu listeleri, açık detay seçimi, yayın sürümü doğrulaması ve toplu sorgular. [Rapor](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md).
- [x] **R03** — Sürümlü ortak devre girdisi ve gerçekleşen H2 hedefi. [Uygulama ve kanıt](../architecture/h2-sure-modeli-r03-devre-kayitlari.md).
- [x] **R04** — Benzer H1 sürelerinde beklenen H2, depth chart grupları, örnek yeterliliği ve gerçekleşen takım dakikaları. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r04-h1-h2-rol-analizi.md).
- [x] **R05** — Süre trendi, kadro koşulu ve transferde yeni takım rolü. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r05-sure-trendi-ve-transfer.md).
- [x] **R06** — R05 hata yönü, güncel H1 sapması ve Q1/Q2 dağılımı. İkinci rapor devre farkı aralıklarını, önde ve geride olan takımları ayrı inceler. [Sonuçlar ve doğrulama](../architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md).
- [x] **R07** — Benzer H1 ve rolde faul yükünün ek katkısı, aynı oyuncu ve takım içinde süre farkı ve devre farkına göre hata ölçüldü. [R07 raporu](../architecture/h2-sure-modeli-r07-fauller-ve-devre-farki.md).
- [x] **R08** — Ham H1 üretimi, kişisel beklentiden sapma ve ikisinin birlikte kullanımının ek katkısı ölçüldü. [R08 sonuçları](../architecture/h2-sure-modeli-r08-ilk-yari-performansi.md).
- [x] **R09 öncesi model karşılaştırması** — Beş araştırma için dört modelle 84 deney ve bir karşılaştırma raporu yayımlandı. [Model karşılaştırma raporu](../architecture/h2-sure-modeli-r04-r08-model-karsilastirma.md).
- [x] **R09** — Devre farkı, rol etkileşimi ve geçmiş Q4 kullanımı dört modelde karşılaştırıldı. H2’de en az 18 dakika oynayanlardaki 3+ dakikalık eksik tahminler model, sezon, rol ve devre farkıyla incelenebiliyor. [R09 sonuçları](../architecture/h2-sure-modeli-r09-devre-farki-rol-q4.md).
- [x] **R10** — H01–H06 araştırmaları, beklenen süre boyunca kalibrasyon, rol/sezon filtreleri, oyuncu içi ve oyuncular arası ilişkiler, eşlenmiş kazanımlar ve sekiz R12 adayı. [R10 araştırma sonuçları](../architecture/h2-sure-modeli-r10-arastirma-sentezi.md).
- [x] **R11** — Tarihsel %75 H1 ağırlıklı B2, B0/B1 ve dört R09 modelinin aynı kadroda 120 dakika tahsisi öncesi ve sonrası hataları. [R11 sonuçları](../architecture/h2-sure-modeli-r11-referanslar-ve-takim-dakikalari.md).
- [x] **R12** — Dört modelde sekiz grup için ekleme ve çıkarma, 11 bileşen için ayrı çıkarma. 53.990 ortak oyuncu-maç ve B2 kullanılanlar dahil 110.942 aday değerlendirildi. [R12 sonuçları ve doğrulama](../architecture/h2-sure-modeli-r12-bilgi-gruplari.md).
- [x] **R13** — Dört model, üç girdi kümesi ve üç ayar. 20.844 günlük aday, 9.843 geçmişe dayalı seçim ve 49 rapor. [R13 sonuçları, karar ve doğrulama](../architecture/h2-sure-modeli-r13-model-ayarlari.md).
- [x] **R14** — R04–R13 tahminlerinde geçmiş süre dilimleri, tekil sıra ve ilk k gruplarında MAE ve fazla/eksik/tam eşleşme oranlarını UI ve Reports'ta göster. Ardından rol bilgisi, oynama olasılığı, oynarsa süre ve belirsizlik deneylerini aynı gruplarda değerlendir. [Ayrıntılı geliştirme ve kabul planı](h2-sure-modeli-r14-gelistirme-plani.md).
- [x] **R14 ilk bölüm** — 276 kaynağın süre grupları, tekil sıra ve ilk k sonuçları, filtreli MAE/yüzde grafikleri, eşlenmiş karşılaştırma, sayfalı oyuncu-maç ayrıntıları ve Reports yayını. [Kullanım ve sayısal kontroller](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md).
- [x] **R14 ikinci bölüm** — Dört ailede onar yöntem, geçmişten seçilen grup düzeltmesi, iki aşamalı modeller, 120 dakika ortak senaryoları ve 41 Reports kaydı. [Sonuçlar ve bütün kabul kanıtları](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md).
- [ ] **R15** — Deney yönetimi ve UI akışı.
- [ ] **R16** — Tam sezon doğrulaması ve seçim kararı.
- [ ] **R17** — Dört sezonun model karşılaştırma raporlarını tamamla.
- [ ] **R18** — Skor modeline kronolojik çıktı sözleşmesi.

## İlerleme kaydı

| Tarih | İş | Durum | Kanıt / sonraki adım |
| --- | --- | --- | --- |
| 16 Kasım 2026 | R14 ikinci bölüm | Tamamlandı | 40 yöntem, 110.942 aday, 41 rapor. CatBoost grup düzeltmesi MAE 168,35 sn; kendi referansına göre 3,11 sn kazanım. 17.215.488 senaryo ve 3.070 API ölçümü bağımsız doğrulandı. Sıradaki adım R15. [R14 sonuçları](../architecture/h2-sure-modeli-r14-rol-ve-iki-asamali-deneyler.md). |
| 16 Kasım 2026 | R14 ilk bölüm | Tamamlandı | 276 kaynak, 110.942 oyuncu-maç ve dört geçmiş penceresi. UI ve Reports gerçek veriyle doğrulandı. Rol ve iki aşamalı model deneyleri açık. [R14 arşiv incelemesi](../architecture/h2-sure-modeli-r14-sure-gruplari-inceleme.md). |
| 16 Kasım 2026 | R14 plan güncellemesi | Planlandı | İlk teslimat geçmiş tahminleri süre gruplarında inceleme alanı. Rol ve iki aşamalı model deneyleri bunu izler. Uygulama ve kabul kontrolleri açık. [R14 planı](h2-sure-modeli-r14-gelistirme-plani.md). |
| 16 Kasım 2026 | R13 | Tamamlandı | 110.942 adayda CatBoost/geniş MAE 171,09 sn, CatBoost/çekirdek 171,46 sn, B2 174,24 sn. Günlük model/küme/ayar seçimi 171,59 sn. [R13 sonuçları](../architecture/h2-sure-modeli-r13-model-ayarlari.md). |
| 16 Kasım 2026 | R12 | Tamamlandı | 579 maç gününde dört model ve 29 girdi sürümü. Üç grup tutuldu, bir grup elendi, dört grup kararsız. [R12 sonuçları](../architecture/h2-sure-modeli-r12-bilgi-gruplari.md). |
| 16 Kasım 2026 | R11 | Tamamlandı | 4.350 maç ve 110.785 ortak oyuncu-maçta yedi yöntem karşılaştırıldı. Dağıtım sonrası B2’ye göre Ridge kazanımı 0,81 saniye. [R11 sonuçları](../architecture/h2-sure-modeli-r11-referanslar-ve-takim-dakikalari.md). |
| 16 Kasım 2026 | R10 | Tamamlandı | Altı sürümlü rapor, 600 filtre seçimi ve sekiz R12 adayı yayımlandı. 3.854 dolu grafik diliminin sayısal sonuçları kaynak tahminlerden bağımsız hesapla doğrulandı. [R10 araştırma sonuçları](../architecture/h2-sure-modeli-r10-arastirma-sentezi.md). |
| 16 Kasım 2026 | R09 | Tamamlandı | 110.785 ortak oyuncu-maç ve 17 Reports kaydı. Ridge’de ortalama mutlak hata 181,58 sn’den 174,46 sn’ye, uzun oynayanlardaki büyük eksik tahminler 8.647’den 7.835’e indi. [R09 sonuçları](../architecture/h2-sure-modeli-r09-devre-farki-rol-q4.md). |
| 16 Kasım 2026 | R04–R08 model karşılaştırması | Tamamlandı | Dört sezonda günlük tahminler, ortak örneklemde hata ve özellik kazanımı, filtreli grafikler, oyuncu-maç tablosu ve 85 Reports kaydı. [Model karşılaştırma raporu](../architecture/h2-sure-modeli-r04-r08-model-karsilastirma.md). |
| 15 Kasım 2026 | R08 | Tamamlandı | 105.772 ortak oyuncu-maçta ham H1 istatistikleri temel tahminin mutlak hatasını 0,575 sn azalttı. Yalnız kişisel sapmalar hatayı 0,878 sn artırdı. [R08 sonuçları](../architecture/h2-sure-modeli-r08-ilk-yari-performansi.md). |
| 15 Kasım 2026 | R07 | Tamamlandı | 110.785 ortak oyuncu-maçta faul düzeyleri ve Q1/Q2 dağılımı faulsüz modele göre mutlak hatayı 0,24 saniye azalttı. [Rapor](../architecture/h2-sure-modeli-r07-fauller-ve-devre-farki.md). |
| 14 Kasım 2026 | R06 | Tamamlandı | 4.356 maç, 110.942 oyuncu-maç, iki kalıcı rapor. İlk beşin ortalama R05 hatası devre farkı 1–5 sayıyken −36 sn, 21+ sayıyken +195 sn. [Rapor](../architecture/h2-sure-modeli-r06-h1-sapmasi-ve-devre-farki.md). |
| 14 Kasım 2026 | R05 | Tamamlandı | 110.942 oyuncu-maç, üç transfer ağırlığı, kaydedilen tahminler ve ortak kayıtlar üzerinde hata karşılaştırması Reports’ta. |
| 14 Kasım 2026 | R04 | Tamamlandı | Dört sezonluk H1–H2 analizi yayımlandı. Birinci tercihlerde 22.777/33.453, ikinci tercihlerde 14.156/31.821 oyuncu-maçta beş karşılaştırılabilir geçmiş maç bulundu. R05 sırada. |
| 14 Kasım 2026 | R03 | Tamamlandı | Lakers–Nuggets kontrolü ve dört sezonun kapsam raporu Reports’ta. 9.528 H1 sıfırı korundu. Değerlendirme döneminde 16 review maçı ve iki hatalı maç dışlandı. Sonraki adım R04. |
| 12 Kasım 2026 | Oyuncu kartları ara geliştirmesi | Tamamlandı | Ayrı üretim/arşiv menüleri; çalışma detayları modal, arşivde aşamalı seçim; kart formülleri ve mevcut yayınlar korundu. İzole API/DB, UI ve gerçek salt okunur tarayıcı doğrulaması. R03 açık. [Uygulama ve kanıt](../architecture/oyuncu-kartlari-uretim-arsiv-ayrimi.md). |
| 12 Kasım 2026 | Depth chart ara geliştirmesi | Tamamlandı | Çekim geçmişi özet tablo + modal; bağımsız takım kontrolü ve sürümlü insan kontrol kaydı; sorgu sayısı regresyonları; ayrı takım/maç/layout okumaları. Takımlar kullanıcı adına onaylanmadı; R03 açık. [Uygulama ve kanıt](../architecture/depth-chart-calisma-alani-ve-performans.md). |
| 12 Kasım 2026 | R02 | Tamamlandı | Dört sezon, 4.358 review dışı maç, sezon başına 59 ölçüm ve altı sorunun kaynak eşlemesi. Gerçek envanter H2/Reports’ta; ilk sezon günlük seti, yeni oyuncu ve depth chart sınırları ile iki maçtaki 12 geçersiz çeyrek süresi raporlandı. 190 izole API/DB kontrolü, 3.935 sayılı offline kontrol, 208 UI testi ve gerçek mobil/masaüstü akışı geçti. 65 kaynak tablo sayısı korundu. [Uygulama ve kanıt](../architecture/h2-sure-modeli-r02-veri-envanteri.md). Sonraki adım R03. |
| 11 Kasım 2026 | Yeni geliştirme planı | Hazır | 19 adım, altı hipotez, DB/backend/UI ve kabul koşulları tanımlandı; model uygulanmadı. |
| 11 Kasım 2026 | Model karşılaştırma listesi | Onaylandı | Ridge, Random Forest, CatBoost ve EBM; her biri ayrı deney ve Reports raporu. Uygulama adımı R13 açık. |
| 11 Kasım 2026 | R01 | Tamamlandı | Günlük sezon içi protokol, kalıcı tanımlar, Reports ve formüllü model sayfası eklendi. 110 izole API/DB kontrolü, 203 UI testi ve gerçek API’li tarayıcı akışı geçti. [Uygulama ve doğrulama](../architecture/h2-sure-modeli-r01-protokol-ve-raporlar.md). Sonraki adım R02. |
| 11 Kasım 2026 | Eski modülün temizlenmesi | Tamamlandı | Kod/UI kaldırıldı; beş model tablosu ve 4.936 kayıt yedeklenip temizlendi. Build, 3.918 sayılı offline kontrol, 1.929 izole okuma kontrolü ve 196 UI testi geçti. [Temizlik kaydı](../verification/ikinci-yari-sure-v1-temizlik-2026-11-11.md). Yeni uygulama R00 ile başlayacak. |
