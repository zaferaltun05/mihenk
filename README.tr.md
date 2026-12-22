<img src="assets/icon.png" width="72" alt="">

# Mihenk

İnternetini, bilgisayarının sağlığını, diskini ve dosyalarını kontrol eden, yardım isterken gereken bilgileri hazırlayan tek bir Windows programı. English: [README.md](README.md)

**[Son sürümü indir](https://github.com/zaferaltun05/mihenk/releases/latest)**, Windows 10 veya 11 için, kurulum gerekmez.

![Kontroller](docs/screenshots/checks-dark.png)

Adı, altının gerçek olup olmadığını gösteren mihenk taşından gelir.

## Neler yapar

| Bölüm | İçinde ne var |
|---|---|
| Kontroller | Disk alanı ve sağlığı, geçici dosyalar, yüklenemeyen güncellemeler, sürücüler, başlangıç programları, hizmetler, hatalar ve pil tek listede, her biri için ne yapılacağıyla; başlangıç yönetimi; açıklamalı hatalar; ilerlemesi ve sonucu görünen beş onarım |
| İnternet | Sürekli ölçüm, kesinti geçmişi, sağlayıcına gösterebileceğin PDF rapor |
| Ağ | Adım adım ağ testi; ağındaki cihazlar adı, üreticisi ve türüyle, yeni gelenler işaretli; hangi portu hangi program kullanıyor; yerden yere değişen IP ayarlarını saklayıp tek düğmeyle uygulama; çakışmaları gösteren ağ, VLAN ve sabit adres planı |
| Güvenlik | Bir iletinin göndereni doğrulanmış mı, hangi yoldan gelmiş (.eml, .msg ya da yapıştırılan başlık); alan adının SPF, DKIM ve DMARC kayıtları, DMARC raporları; bilgisayardaki, dosyadaki ve sunuculardaki sertifikaların bitiş tarihi ve sorunları; Windows güvenlik duvarı kuralları |
| Disk | Neyin yer kapladığını gösteren harita, büyük dosyalar, aynı dosyanın kopyaları, dosya türleri, boyuta göre yüklü programlar |
| Dosyalar | Dosyaları klasörlere ayırma ya da yeniden adlandırma; önizlemeli ve geri alınabilir. Bir klasörü yedeğiyle karşılaştırma, istersen içeriğine kadar; PDF veya resimdeki kişisel bilgileri kalıcı olarak karartma; Office dosyalarından yazar bilgisini silme |
| Destek | Kişisel bilgileri gizlenmiş destek paketi; Windows kayıtları ve çok büyük günlük dosyaları için okuyucu, dosya yazılırken canlı izleyebilir; tıklamaları kılavuza çeviren adım kaydı (HTML, PDF, Markdown); Windows ayarlarının değişiklikten önceki ve sonraki halini karşılaştırma |

Türkçe ve İngilizce, açık ve koyu görünüm.

![İnternet](docs/screenshots/internet-light.png)

![Ağdaki cihazlar, uydurma veriler](docs/screenshots/devices.png)

![Disk haritası](docs/screenshots/disk-map.png)

## Kendi başına yapmadıkları

- Kontroller yalnızca okur. Onarımlar sen onaylayınca başlar, çalışacak komut ya da işlem önce gösterilir.
- Dosyalar yalnızca Geri Dönüşüm Kutusu'na silinir. Tek istisna geçici dosya temizliğidir: TEMP klasöründeki 24 saatten eski dosyaları kalıcı olarak siler.
- Düzenleyici, dosyalara dokunmadan önce her değişikliği gösterir ve sonradan geri alabilir.
- Yedek kontrolü yalnızca okur. Hiçbir şey kopyalamaz, değiştirmez veya silmez.
- Cihaz listesi yalnızca kendi ağına, sen açtığında sorar. Ek sürücü kullanmaz, dışarı bir şey göndermez.
- Ağ ayarları ve güvenlik duvarı kuralları yalnızca sen onaylayınca değişir. Yeni ağ ayarıyla modem yanıt vermezse eski ayar geri gelir.
- Adım kaydı yalnızca Başlat ile Bitir arasında çalışır ve bu sırada küçük bir pencere gösterir. Klavyeyi kaydetmez. Resimler, kılavuzu kaydedene kadar bellekte durur.
- Karartma, sayfa görüntülerinden yeni bir dosya yazar; asıl dosya olduğu gibi kalır. Yazı okumayla gelen öneriler eksik olabilir, her sayfaya kendin de bak.
- Karşılaştırma kayıt defterini yalnızca okur. Kayıtlar bilgisayarında kalır.
- Portu kullanan programı kapatmak, onayından sonra yalnızca gösterilen işlemi sonlandırır. Windows bileşenlerine ve hizmetlerine dokunmaz.
- Program kaldırma, programın kendi kaldırıcısını açar. Mihenk program dosyası ya da kayıt defteri girdisi silmez.
- Mihenk yönetici yetkisi olmadan çalışır. Windows her işlem için ayrı izin ister, bkz. [docs/ELEVATION.md](docs/ELEVATION.md).
- Kayıt defteri temizleyici, RAM hızlandırıcı ve sürücü güncelleyici bilerek yok.
- Hesap ve kullanım takibi yok. Veriler `%LOCALAPPDATA%\Mihenk` içinde kalır. İnternet bölümü Ayarlar'daki hedeflere (başlangıçta Cloudflare, Google, Quad9 ve kendi DNS'in), ağ testi yazdığın siteye, sertifika kontrolü eklediğin sunuculara bağlanır; alan adı denetimi kendi DNS sunucuna sorar.

## Çalıştırma

64 bit Windows 10 ya da 11 ve Microsoft Edge WebView2 Runtime gerekir (Windows 11'de hazır gelir). Zip'i aç, `Mihenk.exe`'yi başlat; `wwwroot` klasörü yanında kalmalı. .NET kurmak gerekmez. Program dijital imzalı olmadığı için ilk açılışta SmartScreen uyarısı çıkabilir.

## Derleme

```powershell
dotnet run --project src/Mihenk.App      # .NET 10 SDK gerekir
./scripts/package.ps1                    # testler, ardından out/release içinde zip
```

MIT lisansı, bkz. [LICENSE](LICENSE).
