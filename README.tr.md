# Mihenk

İnternetini, bilgisayarının sağlığını, diskini ve dosyalarını kontrol eden, yardım isterken gereken bilgileri hazırlayan tek bir Windows programı. English: [README.md](README.md)

Mihenk taşına sürülen metalin bıraktığı iz, metalin ne kadar saf olduğunu gösterir. Burada da her kontrol taşta bir iz bırakır: dolgun pirinç iz iyi, kesik iz dikkat, kısa kırmızı iz sorun demektir.

![Genel bakış](docs/screenshots/overview-light.png)

## Neler yapar

| Bölüm | İçinde ne var |
|---|---|
| Genel bakış | Tek seferde dokuz kontrol, bulguların sade listesi, doğru araca götüren düğme |
| İnternet | Sürekli ölçüm, kesinti geçmişi, sağlayıcına gösterebileceğin PDF rapor, adım adım ağ testi |
| Sağlık | Disk, geçici dosyalar, güncelleme, açılış, sürücüler, sistem hataları, hizmetler; beş onarım; pil yıpranması |
| Disk ve dosyalar | Neyin yer kapladığı, en büyük dosyalar, aynı dosyanın kopyaları; önizlemeli ve geri alınabilir düzenleme |
| Destek | Kişisel bilgileri gizlenmiş destek paketi; Windows kayıtları ve çok büyük günlük dosyaları için okuyucu |

Türkçe ve İngilizce, açık ve koyu görünüm.

## Kendi başına yapmadıkları

- Kontroller yalnızca okur. Onarımlar sen onaylayınca başlar, çalışacak komut ya da işlem önce gösterilir.
- Dosyalar yalnızca Geri Dönüşüm Kutusu'na silinir. Tek istisna geçici dosya temizliğidir: TEMP klasöründeki 24 saatten eski dosyaları kalıcı olarak siler.
- Düzenleyici, dosyalara dokunmadan önce her değişikliği gösterir ve sonradan geri alabilir.
- Hesap ve kullanım takibi yok. Veriler `%LOCALAPPDATA%\Mihenk` içinde kalır. İnternet bölümü Ayarlar'daki hedeflere (başlangıçta Cloudflare, Google, Quad9 ve kendi DNS'in), ağ testi ise yazdığın siteye bağlanır.

## Çalıştırma

64 bit Windows 10 ya da 11 ve Microsoft Edge WebView2 Runtime gerekir (Windows 11'de hazır gelir). Zip'i aç, `Mihenk.exe`'yi başlat; `wwwroot` klasörü yanında kalmalı. .NET kurmak gerekmez. Program dijital imzalı olmadığı için ilk açılışta SmartScreen uyarısı çıkabilir.

## Derleme

```powershell
dotnet run --project src/Mihenk.App      # .NET 10 SDK gerekir
./scripts/package.ps1                    # testler, ardından out/release içinde zip
```

MIT lisansı, bkz. [LICENSE](LICENSE).
