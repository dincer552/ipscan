# IP Tarayıcı

Yerel ağdaki cihazları tarayan, açık portları ve dosya paylaşımlarını (SMB) listeleyen, paylaşılan klasörlere girip dosya kopyalayabilen Windows programı.

## Özellikler

- Ağ arayüzünü otomatik seçer, `192.168.1.x` gibi bir aralıkta ping + ARP ile cihaz bulur
- Açık portları tanır: SSH (22), Web (80), S7 (102), HTTPS (443), Windows/SMB (445), Modbus TCP (502), Uzak Masaüstü (3389), OPC UA (4840), Web (8080), Yazıcı (9100)
- 445 portu açık cihazların dosya paylaşımlarını listeler (gizli `$` paylaşımları dahil)
- Paylaşım gezgini: klasörlere girer, boyut/tarih gösterir, Explorer'da açar, yolu kopyalar, seçili öğeyi indirir
- Farklı kullanıcı adı/şifre ile bağlanma (`Kimlik` düğmesi, `WNetAddConnection2`)
- **Sürükle-bırak dosya gönderme:** bilgisayarınızdan bir dosyayı paylaşım penceresine bırakın, alt klasörler dahil kopyalanır; adaş dosyada üzerine yaz / atla seçeneği sorulur
- Sonuçları CSV olarak aktarma, satıra çift tıklayarak web/RDP/paylaşım açma

## Kurulum

Releases bölümünden `IP_Tarayici_latest.exe` dosyasını indirin ve çalıştırın. Kurulum gerektirmez.

## Güncelleme

Program, GitHub üzerindeki `latest` sürümünü denetler:

- Açılışta arka planda kontrol eder; yeni sürüm varsa düğme `Güncelle v1.2.0.N` olur
- `Güncelle` düğmesine basınca elle kontrol eder
- Yeni sürüm `IP_Tarayici_latest.exe` olarak indirilir, program kapanır ve yeni sürümle yeniden açılır

Her `main` dalına push, otomatik olarak derlenip `latest` release'ine yüklenir.

## Derleme

.NET Framework 4.0 ile, Visual Studio gerektirmeden:

```
build.bat
```

`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` kullanılır, tek dosya `IP_Tarayici.exe` üretir.

## Kaynak yapısı

| Dosya | İçerik |
| --- | --- |
| `src/MainForm.cs` | Ana pencere, tarama, sonuç listesi, güncelleme düğmesi |
| `src/Net.cs` | Ağ arayüzleri, ping/ARP/port taraması |
| `src/Smb.cs` | SMB paylaşım listeleme, kimlik doğrulama, klasör okuma |
| `src/ShareForm.cs` | Paylaşım gezgini ve sürükle-bırak gönderim |
| `src/Updater.cs` | GitHub release kontrolü, indirme ve kendini değiştirme |

## Uzak Ekran

Programın kurulu olduğu iki bilgisayar arasında ekran paylaşımı:

1. **Karşı makinede** `Uzak Ekran` düğmesi → "Uzak bağlantıya izin ver" işaretlenir. Pencerede 6 haneli **erişim kodu** görünür.
2. **Güvenlik duvarı** için aynı penceredeki "Güvenlik duvarı izni ekle" bir kez çalıştırılır (yönetici onayı ister, TCP `48100`).
3. **Bu makinede** tarama listesinde karşı cihaza çift tıklanır ( veya sağ tık → "Uzak Ekran (bağlan)" ), erişim kodu yazılır.

Özellikler:

- Tarama, 48100 portu açık cihazları "Uzak Ekran" olarak işaretler
- Ekran ~4 kare/sn JPEG olarak aktarılır, fare imleci karede çizilir
- **Fare ve klavye kontrolü** düğmesiyle karşı makine kullanılabilir; tuşlar birebir iletilir
- Bağlantı, karşı makinedeki kod ile doğrulanır; istenirse her bağlantı onay ile kabul edilir
- Çıkış: `Ctrl+Alt+F12` veya pencereyi kapatmak
