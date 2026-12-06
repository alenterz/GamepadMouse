# UIAccess / Yönetici Modu Kaldırma Betiği
# Başlangıç kısayolunu, eski Görev Zamanlayıcı kaydını, Program Files klasörünü ve yerel sertifikayı temizler.

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit 0
}

$certSubject = "CN=GamepadMouse UIAccess Local"
$oldTaskName = "GamepadMouse Elevated Service"
$installDir = "C:\Program Files\GamepadMouse"
$shortcutPath = Join-Path ([Environment]::GetFolderPath("Startup")) "GamepadMouse.lnk"

Write-Host "[1/4] Başlangıç kısayolu ve eski görev temizleniyor..." -ForegroundColor Cyan
if (Test-Path $shortcutPath) { Remove-Item $shortcutPath -Force }
Unregister-ScheduledTask -TaskName $oldTaskName -Confirm:$false -ErrorAction SilentlyContinue

Write-Host "[2/4] Çalışan GamepadMouse.Service durduruluyor..." -ForegroundColor Cyan
Get-Process -Name "GamepadMouse.Service" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

Write-Host "[3/4] $installDir temizleniyor..." -ForegroundColor Cyan
if (Test-Path $installDir) {
    Remove-Item -Path $installDir -Recurse -Force
}

Write-Host "[4/4] Yerel kod imzalama sertifikaları kaldırılıyor..." -ForegroundColor Cyan
foreach ($store in @("Cert:\LocalMachine\My", "Cert:\LocalMachine\Root", "Cert:\LocalMachine\TrustedPublisher")) {
    Get-ChildItem $store -ErrorAction SilentlyContinue |
        Where-Object { $_.Subject -eq $certSubject } |
        Remove-Item -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "UIAccess kurulumu ve yerel sertifika tamamen kaldırıldı." -ForegroundColor Green
Write-Host ""
Read-Host "Kapatmak için Enter'a basın"
