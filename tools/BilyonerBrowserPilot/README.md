# Bilyoner tarayıcı takibi

Chrome eklentisi NBA maçlarında, devrede Bilyoner ekranında görünen uzatma dahil tam maç Alt/Üst ve Handikap oranlarını okur. Yerel API, gözlem zamanını resmî NBA devre kontrolleriyle doğrular.

1. API’yi `http://127.0.0.1:5081` adresinde çalıştırın. `Bilyoner__Managed=true` ayarını ve `BilyonerPilot__Key` ile en az 32 karakterli yerel anahtarı tanımlayın. Bu mod NBA fikstürünü ve devre kontrollerini kaydeden worker’ları da başlatır.
2. Chrome’da `chrome://extensions` sayfasından geliştirici modunu açın. **Paketlenmemiş öğe yükle** ile bu klasörü seçin. Önceki sürüm yüklüyse eklentiyi yenileyin. Kayıtlı anahtar, yerel gözlemler ve gönderim kuyruğu sürüm yükseltmesinde korunur.
3. Bilyoner’e normal Chrome oturumunuzda giriş yapın. İlk eşleştirmede eklenti paneline yerel API anahtarını girip **Bağlan** seçin. Ardından NBA Bet Motor’un **Devre Arası** ekranından takibi açın.
4. Eklenti yaklaşık 30 saniyede bir takip ayarını ve maç listesini alır. Uygun NBA maçları için başlangıca yaklaşık 10 dakika kala arka plan sekmesi açar. Bültende iki takımı da içeren tek satır varsa maç detayını açar ve takımları tekrar doğrular. Bilgisayar, Chrome ve Bilyoner oturumu açık kalmalı.
5. Devre Arası ekranında eklenti bağlantısını ve maçların takibini görebilirsiniz. Takip kapatıldığında eklentinin maç sekmeleri kapanır, gönderim kuyruğu yerelde kalır. Panelden **JSON indir** ile yerel gözlemleri ve kuyruğu dışa aktarabilirsiniz.

Gözlemde Bilyoner maç kimliği ve adresi, ekrandaki takım sırası, saat, UTC okuma zamanı, çizgiler ve seçimlerin durumu tutulur. Açık oranlar değişmese bile API kabul edene dek devre içinde yeni zaman damgasıyla örneklenir. Eklenti panelindeki anahtar alanı yerel API’ye aittir. Bilyoner hesabının giriş bilgileri normal Chrome oturumunda kalır.

## Doğrulama

```sh
node --test tools/BilyonerBrowserPilot/*.test.cjs
```

Komutu `server` klasöründe çalıştırın. Bülten eşleşmesi, ayrıştırma ve gönderim kuralları sabit DOM örnekleriyle sınanır.
