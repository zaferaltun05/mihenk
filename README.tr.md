<img src="assets/icon.png" width="72" alt="">

# Mihenk

İnternetini, bilgisayarının sağlığını, diskini ve dosyalarını kontrol eden, yardım isterken gereken bilgileri hazırlayan tek bir Windows programı. English: [README.md](README.md)

**[Son sürümü indir](https://github.com/zaferaltun05/mihenk/releases/latest)**, Windows 10 veya 11 için, kurulum gerekmez.

> **Mihenk hâlâ geliştirme aşamasında.** Bir sorun yaşarsan [GitHub üzerinden bana yaz](https://github.com/zaferaltun05/mihenk/issues/new); ne yaptığını ve ekranda ne gördüğünü anlatman yeterli.

![Kontroller](docs/screenshots/checks-dark.png)

Adı, altının gerçek olup olmadığını gösteren mihenk taşından gelir.

## Neler yapar

| Bölüm | İçinde ne var |
|---|---|
| Kontroller | Disk alanı ve sağlığı, geçici dosyalar, yüklenemeyen güncellemeler, sürücüler, başlangıç programları, hizmetler, hatalar ve pil tek listede, her biri için ne yapılacağıyla; başlangıç yönetimi; açıklamalı hatalar; ilerlemesi ve sonucu görünen beş onarım |
| İnternet | Sürekli ölçüm, kesinti geçmişi, sağlayıcına gösterebileceğin PDF rapor |
| Ağ | Adım adım ağ testi; ağındaki cihazlar adı, üreticisi ve türüyle, yeni gelenler işaretli; hangi portu hangi program kullanıyor |
| Güvenlik duvarı | Windows güvenlik duvarı kurallarında arama, kuralları açıp kapatma, programı silinmiş kuralları bulma, bir programın internete çıkışını engelleme |
| Disk | Neyin yer kapladığını gösteren harita, büyük dosyalar, aynı dosyanın kopyaları, boyuta göre yüklü programlar |
| Dosyalar | Dosyaları klasörlere ayırma ya da yeniden adlandırma; önizlemeli ve geri alınabilir. PDF veya resimdeki kişisel bilgileri kalıcı olarak karartma; Office dosyalarından yazar bilgisini silme |
| Destek | Yardım isterken göndereceğin, kişisel bilgileri gizlenmiş destek paketi |

Türkçe ve İngilizce, açık ve koyu görünüm.

![İnternet](docs/screenshots/internet-light.png)

![Ağdaki cihazlar, uydurma veriler](docs/screenshots/devices.png)

![Disk haritası](docs/screenshots/disk-map.png)

## Kendi başına yapmadıkları

- Kontroller yalnızca okur. Onarımlar sen onaylayınca başlar, çalışacak komut ya da işlem önce gösterilir.
- Dosyalar yalnızca Geri Dönüşüm Kutusu'na silinir. Tek istisna geçici dosya temizliğidir: TEMP klasöründeki 24 saatten eski dosyaları kalıcı olarak siler.
- Düzenleyici, dosyalara dokunmadan önce her değişikliği gösterir ve sonradan geri alabilir.
- Cihaz listesi yalnızca kendi ağına, sen açtığında sorar. Ek sürücü kullanmaz, dışarı bir şey göndermez.
- Güvenlik duvarı kuralları yalnızca sen onaylayınca değişir. Windows Güvenlik Duvarı kapalıysa Mihenk bunu söyler, çünkü o zaman hiçbir kural işlemez.
- Karartma, sayfa görüntülerinden yeni bir dosya yazar; asıl dosya olduğu gibi kalır. Yazı okumayla gelen öneriler eksik olabilir, her sayfaya kendin de bak.
- Portu kullanan programı kapatmak, onayından sonra yalnızca gösterilen işlemi sonlandırır. Windows bileşenlerine ve hizmetlerine dokunmaz.
- Program kaldırma, programın kendi kaldırıcısını açar. Mihenk program dosyası ya da kayıt defteri girdisi silmez.
- Mihenk yönetici yetkisi olmadan çalışır. Yetkiyi yalnızca gereken işlem için ister, bkz. [docs/ELEVATION.md](docs/ELEVATION.md).
- Kayıt defteri temizleyici, RAM hızlandırıcı ve sürücü güncelleyici bilerek yok.
- Hesap ve kullanım takibi yok. Veriler `%LOCALAPPDATA%\Mihenk` içinde kalır. İnternet bölümü Ayarlar'daki hedeflere (başlangıçta Cloudflare, Google, Quad9 ve kendi DNS'in), ağ testi yazdığın siteye bağlanır.

## Çalıştırma

64 bit Windows 10 ya da 11 ve Microsoft Edge WebView2 Runtime gerekir (Windows 11'de hazır gelir). Zip'i aç, `Mihenk.exe`'yi başlat; `wwwroot` klasörü yanında kalmalı. .NET kurmak gerekmez. Program dijital imzalı olmadığı için ilk açılışta SmartScreen uyarısı çıkabilir.

## Derleme

```powershell
dotnet run --project src/Mihenk.App      # .NET 10 SDK gerekir
./scripts/package.ps1                    # testler, ardından out/release içinde zip
```

MIT lisansı, bkz. [LICENSE](LICENSE).
