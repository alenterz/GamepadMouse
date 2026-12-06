# UWP ve Xbox Game Bar için gerekli PNG görsellerini tek komutta üretir.
Add-Type -AssemblyName System.Drawing

$root = Join-Path $PSScriptRoot "GamepadMouse.Widget"
$assetsDir = Join-Path $root "Assets"
$gameBarDir = Join-Path $root "GameBar"

New-Item -ItemType Directory -Force -Path $assetsDir, $gameBarDir | Out-Null

function New-IconPng {
    param(
        [string]$Path,
        [int]$Width,
        [int]$Height
    )

    $bmp = New-Object System.Drawing.Bitmap($Width, $Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::FromArgb(255, 26, 29, 36))

    $minDim = [Math]::Min($Width, $Height)
    $pad = [int]($minDim * 0.18)
    $size = $minDim - (2 * $pad)
    $x = [int](($Width - $size) / 2)
    $y = [int](($Height - $size) / 2)

    $accentBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 46, 204, 113))
    $g.FillEllipse($accentBrush, $x, $y, $size, $size)

    $innerSize = [int]($size * 0.42)
    $ix = [int](($Width - $innerSize) / 2)
    $iy = [int](($Height - $innerSize) / 2)
    $whiteBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillEllipse($whiteBrush, $ix, $iy, $innerSize, $innerSize)

    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)

    $whiteBrush.Dispose()
    $accentBrush.Dispose()
    $g.Dispose()
    $bmp.Dispose()
}

New-IconPng -Path (Join-Path $assetsDir "StoreLogo.png") -Width 50 -Height 50
New-IconPng -Path (Join-Path $assetsDir "Square44x44Logo.png") -Width 44 -Height 44
New-IconPng -Path (Join-Path $assetsDir "Square150x150Logo.png") -Width 150 -Height 150
New-IconPng -Path (Join-Path $assetsDir "SmallTile.png") -Width 71 -Height 71
New-IconPng -Path (Join-Path $assetsDir "LargeTile.png") -Width 310 -Height 310
New-IconPng -Path (Join-Path $assetsDir "Wide310x150Logo.png") -Width 310 -Height 150
New-IconPng -Path (Join-Path $assetsDir "SplashScreen.png") -Width 620 -Height 300
New-IconPng -Path (Join-Path $assetsDir "LockScreenLogo.scale-200.png") -Width 48 -Height 48
New-IconPng -Path (Join-Path $gameBarDir "WidgetIcon.png") -Width 96 -Height 96

Write-Host "Tüm UWP ve Game Bar ikonları oluşturuldu."
