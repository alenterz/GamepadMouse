# Resmi Windows uiAccess="true" (Erişilebilirlik UIPI Muafiyeti) Kurulum Betiği
# - Yerel kod imzalama sertifikası üretir ve Güvenilen Kök + Güvenilen Yayımcılar'a ekler.
# - uiAccess="true" manifestli GamepadMouse.Service.exe'yi C:\Program Files\GamepadMouse\ altına kurar ve imzalar.
# - Başlangıç kısayolu ekler ve explorer.exe (ShellExecute -> AppInfo) üzerinden TokenUIAccess=1 ile başlatır.
# Sonuç: Görev Yöneticisi (High), NVIDIA tepsi menüsü (SYSTEM) ve UAC dahil her pencerede SendInput çalışır,
#        üstelik servis tam Administrator yetkisi almadan (asInvoker + uiAccess) güvenli biçimde çalışır.

$ErrorActionPreference = "Stop"

# Yönetici yetkisi kontrolü (sertifika ve Program Files için tek seferlik UAC onayı gerekir)
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 0
}

$certSubject = "CN=GamepadMouse UIAccess Local"
$oldTaskName = "GamepadMouse Elevated Service"
$installDir = "C:\Program Files\GamepadMouse"
$targetExe = Join-Path $installDir "GamepadMouse.Service.exe"
$sourceExe = Join-Path $PSScriptRoot "UiAccessBin\GamepadMouse.Service.exe"
$startupDir = [Environment]::GetFolderPath("Startup")
$shortcutPath = Join-Path $startupDir "GamepadMouse.lnk"

if (-not (Test-Path $sourceExe)) {
    Write-Host "HATA: UIAccess derlemesi bulunamadı: $sourceExe" -ForegroundColor Red
    Read-Host "Kapatmak için Enter'a basın"
    exit 1
}

Write-Host "[1/6] Eski görev zamanlayıcı kaydı ve çalışan servis temizleniyor..." -ForegroundColor Cyan
Unregister-ScheduledTask -TaskName $oldTaskName -Confirm:$false -ErrorAction SilentlyContinue
Get-Process -Name "GamepadMouse.Service" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

Write-Host "[2/6] Yerel kod imzalama sertifikası hazırlanıyor..." -ForegroundColor Cyan
$cert = Get-ChildItem -Path "Cert:\LocalMachine\My" |
    Where-Object { $_.Subject -eq $certSubject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddMonths(1) } |
    Select-Object -First 1

if (-not $cert) {
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $certSubject `
        -CertStoreLocation "Cert:\LocalMachine\My" `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(10)
}

$tempCer = Join-Path $env:TEMP "GamepadMouseUIAccess.cer"
Export-Certificate -Cert $cert -FilePath $tempCer -Force | Out-Null

# Sertifikayı Güvenilen Kök ve Güvenilen Yayımcılar deposuna ekle (Windows uiAccess doğrulaması için şarttır)
$inRoot = Get-ChildItem "Cert:\LocalMachine\Root" | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
if (-not $inRoot) {
    Import-Certificate -FilePath $tempCer -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
}
$inPub = Get-ChildItem "Cert:\LocalMachine\TrustedPublisher" | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
if (-not $inPub) {
    Import-Certificate -FilePath $tempCer -CertStoreLocation "Cert:\LocalMachine\TrustedPublisher" | Out-Null
}
Remove-Item $tempCer -Force -ErrorAction SilentlyContinue

Write-Host "[3/6] $installDir klasörüne kopyalanıyor..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path $sourceExe -Destination $targetExe -Force

Write-Host "[4/6] Çalıştırılabilir dosya SHA256 ile imzalanıyor..." -ForegroundColor Cyan
$sig = Set-AuthenticodeSignature -FilePath $targetExe -Certificate $cert -HashAlgorithm SHA256
if ($sig.Status -ne "Valid") {
    Write-Host "HATA: İmza doğrulanamadı! Durum: $($sig.Status) - $($sig.StatusMessage)" -ForegroundColor Red
    Read-Host "Kapatmak için Enter'a basın"
    exit 1
}

Write-Host "[5/6] Windows Başlangıç (Startup) kısayolu oluşturuluyor..." -ForegroundColor Cyan
$wsh = New-Object -ComObject WScript.Shell
$lnk = $wsh.CreateShortcut($shortcutPath)
$lnk.TargetPath = $targetExe
$lnk.WorkingDirectory = $installDir
$lnk.Description = "GamepadMouse UIAccess Servisi"
$lnk.Save()

Write-Host "[6/6] Servis explorer.exe (UIAccess) üzerinden başlatılıyor..." -ForegroundColor Cyan
Start-Process -FilePath "explorer.exe" -ArgumentList "`"$targetExe`""
Start-Sleep -Seconds 2

$running = Get-Process -Name "GamepadMouse.Service" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host ""
    Write-Host "UIACCESS KURULUMU TAMAMLANDI!" -ForegroundColor Green
    Write-Host "- Kurulum yolu  : $targetExe"
    Write-Host "- İmza durumu   : Valid ($($cert.Thumbprint.Substring(0, 12))...)"
    Write-Host "- Çalışan PID   : $($running.Id)"
    Write-Host "- Sistem tepsisinde 'GamepadMouse [UIAccess]' yazısını göreceksin."
    Write-Host "- Artık Görev Yöneticisi (High) ve NVIDIA tepsi menüsü (SYSTEM) dahil her yerde çalışır!"
} else {
    Write-Host "UYARI: Süreç hemen görünmedi; Başlangıç kısayolundan veya $targetExe dosyasından manuel açabilirsin." -ForegroundColor Yellow
}

Write-Host ""
Read-Host "Kapatmak için Enter'a basın"
