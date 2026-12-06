# GamepadMouse — Windows 10/11 Xbox Game Bar Gamepad Fare Uygulaması

Windows 10/11 için geliştirilmiş, Xbox Game Bar (`Win + G`) üzerinden açılıp kapatılabilen ve ayarlanabilen iki parçalı **gamepad → fare** uygulaması.

## Hızlı Kurulum (Derleme Gerektirmez)

Visual Studio veya SDK kurmadan doğrudan kullanmak için:

1. **Ön gereksinim:** [.NET 8 Windows Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) kurulu olmalıdır.
2. Windows **Ayarlar → Sistem → Geliştiriciler için → Geliştirici Modu**'nu **Açık** yapın.
3. **[Releases/GamepadMouse-v1.0.0-win-x64.zip](Releases/GamepadMouse-v1.0.0-win-x64.zip)** paketini indirin ve bir klasöre çıkarın.
4. İçindeki **`Kurulum.bat`** dosyasına çift tıklayıp Windows onayını verin:
   - UWP çalışma zamanı bağımlılıklarını ve Xbox Game Bar **Gamepad Fare** widget'ını otomatik kaydeder.
   - `uiAccess="true"` destekli imzalı `GamepadMouse.Service.exe` servisini `C:\Program Files\GamepadMouse\` altına kurar, Windows Başlangıç'a ekler ve hemen başlatır.
5. **`Win + G` → Widget Menüsü → Gamepad Fare** üzerinden kullanmaya başlayın (kaldırmak için **`Kaldir.bat`** yeterlidir).

> **Yalnızca arka plan servisini (Game Bar widget'ı olmadan) denemek isterseniz:** Doğrudan **[Releases/GamepadMouse.Service.exe](Releases/GamepadMouse.Service.exe)** dosyasını indirip çalıştırabilirsiniz (`Start + Back` ile aç/kapat).

---

## Mimari

1. **`GamepadMouse.Service` (.NET 8, Win32, C#)**
   - Gamepad girişlerini doğrudan P/Invoke XInput (`xinput1_4.dll` → `1_3` → `9_1_0` yedekli) ile okur.
   - Fare ve klavye olaylarını `user32.dll` `SendInput` ile gönderir.
   - Ayrı bir pencere açmadan **sistem tepsisinde (System Tray)** çalışır.
   - 120 Hz zaman normalizasyonlu (`Stopwatch`) döngü, radyal ölü bölge, üstel hız eğrisi ve alt-piksel (sub-pixel) birikimi kullanır.
   - Kapalıyken yüksek frekanslı döngüyü tamamen durdurur.
   - Ayarları `%AppData%\GamepadMouse\settings.json` dosyasında atomik olarak saklar.
   - Yalnızca kendi UWP paket SID'ine (`GamepadMouseWidget_reg7v2mh01j4p`) ve `Low Mandatory Label` (`S:(ML;;NW;;;LW)`) güvenliğine sahip **Named Pipe (`\\.\pipe\GamepadMouseIpc`)** sunucusu çalıştırır.

2. **`GamepadMouse.Widget` (UWP, Xbox Game Bar SDK, C#)**
   - `Microsoft.Gaming.XboxGameBar` SDK ile geliştirilmiştir.
   - Fare kontrolü (`InputInjector`) yapmaz; Named Pipe üzerinden arka plan servisini yönetir.
   - Açıldığında servis çalışmıyorsa `FullTrustProcessLauncher` ile servisi otomatik başlatır.
   - Tüm ayarlar (ölü bölge, hassasiyet, eğri üssü, LT/RT çarpanları, kaydırma hızı, tuş eşlemeleri, gamepad portu) anında canlı uygulanır.

---

## Varsayılan Kontroller

| Gamepad | İşlev |
|---|---|
| **Sol Analog Çubuk** | İmleç hareketi (radyal ölü bölge + üstel hız eğrisi) |
| **Sağ Analog Çubuk** | Dikey ve yatay kaydırma (scroll) |
| **A** | Sol tık (basılı tutunca sürükleme) |
| **B** | Sağ tık |
| **X** | Orta tık |
| **Y** | Windows 11 Ekran / Gamepad Klavyesini aç (klavye açıkken fare otomatik duraklatılır) |
| **LB / RB** | Tarayıcı Geri / İleri |
| **LT / RT** | Basılı tutunca Yavaş/Hassas mod / Hızlı mod |
| **D-Pad** | Klavye ok tuşları (Windows 11 XAML menülerinde çift atlama korumalı) |
| **Start + Back** | Widget'a gerek kalmadan fare modunu aç / kapat |

---

## Gereksinimler

- Windows 10 (1809+) veya Windows 11
- **.NET 8 SDK** (veya .NET 9 SDK)
- **Visual Studio 2022** (*Evrensel Windows Platformu / UWP araçları* ve Windows 10/11 SDK)
- Windows **Geliştirici Modu (Developer Mode)** açık olmalıdır (*Ayarlar → Sistem → Geliştiriciler için*)

---

## Derleme ve Xbox Game Bar'a Kurulum

Proje kök klasöründe (`GamepadMouse\`) PowerShell ile aşağıdaki adımları çalıştırın:

```powershell
# 1) UWP ve Game Bar PNG ikonlarını üret
powershell -ExecutionPolicy Bypass -File .\Generate-Assets.ps1

# 2) Arka plan servisini UIAccess ve yerleşik yedek sürümleriyle derle
dotnet publish .\GamepadMouse.Service\GamepadMouse.Service.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:EnableUiAccess=true -o .\UiAccessBin
dotnet publish .\GamepadMouse.Service\GamepadMouse.Service.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .\GamepadMouse.Widget\ServiceBin

# 3) UWP Widget'ı derle
$msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
& $msbuild .\GamepadMouse.Widget\GamepadMouse.Widget.csproj /t:Restore /p:Configuration=Debug /p:Platform=x64
& $msbuild .\GamepadMouse.Widget\GamepadMouse.Widget.csproj /t:Build /p:Configuration=Debug /p:Platform=x64 /m

# 4) Üretilen MSIX paketini AppX klasörüne aç ve sisteme kaydet
$makeAppx = "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\makeappx.exe"
$msix = ".\GamepadMouse.Widget\AppPackages\GamepadMouse.Widget_1.0.0.0_x64_Debug_Test\GamepadMouse.Widget_1.0.0.0_x64_Debug.msix"
& $makeAppx unpack /p $msix /d .\GamepadMouse.Widget\bin\x64\Debug\AppX /o
Add-AppxPackage -Register .\GamepadMouse.Widget\bin\x64\Debug\AppX\AppxManifest.xml -ForceApplicationShutdown
```

Ardından **`Win + G`** → **Widget Menüsü** → **Gamepad Fare** yolundan widget'ı açabilirsiniz.

---

## Opsiyonel: `uiAccess="true"` Modu (Görev Yöneticisi & SYSTEM Pencereleri İçin)

Windows UIPI nedeniyle normal yetkili süreçler Görev Yöneticisi veya NVIDIA `SYSTEM` tepsi menüsüne `SendInput` gönderemez.

- **Kurmak için:** `Yonetici-Kur.bat` dosyasına çift tıklayıp UAC onayı verin. Yerel kod imzalama sertifikası oluşturur, servisi `C:\Program Files\GamepadMouse\` altına kurup imzalar ve Windows Başlangıç'a ekler.
- **Kaldırmak için:** `Yonetici-Kaldir.bat` dosyasına çift tıklayın (kısayolu, kurulum klasörünü ve yerel sertifikayı temizler).

---

## Opsiyonel: Windows Kabuk Gamepad Odağını Kapatma

- `Disable-WindowsGamepadNav.reg`: Windows 11'in `ControllerToVKMapping` işleyicisini kapatır (yeniden başlatma gerektirir).
- `Restore-WindowsGamepadNav.reg`: Windows varsayılanına geri döndürür.
