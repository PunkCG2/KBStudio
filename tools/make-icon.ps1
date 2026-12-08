# Draws the KBStudio icon (a keycap seen from above with "KB") and writes a multi-size .ico plus a 256 px preview PNG.
# Usage: pwsh tools\make-icon.ps1 [-Out <path.ico>]
param([string]$Out = "$PSScriptRoot\..\H83Studio\src\H83Studio.App\KBStudio.ico")
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

function New-IconPng([int]$size) {
    $s = $size / 256.0
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $brush = { param($hex) New-Object System.Windows.Media.SolidColorBrush ([System.Windows.Media.ColorConverter]::ConvertFromString($hex)) }
    # Keycap skirt (outer), then the top face, lighter and set back towards the top like a real cap.
    $skirt = New-Object System.Windows.Rect (8 * $s), (8 * $s), (240 * $s), (240 * $s)
    $dc.DrawRoundedRectangle((& $brush '#FF22252A'), (New-Object System.Windows.Media.Pen ((& $brush '#FF4A505A')), ([Math]::Max(1, 6 * $s))), $skirt, 44 * $s, 44 * $s)
    $face = New-Object System.Windows.Rect (34 * $s), (26 * $s), (188 * $s), (178 * $s)
    $grad = New-Object System.Windows.Media.LinearGradientBrush ([System.Windows.Media.ColorConverter]::ConvertFromString('#FF4A505A')), ([System.Windows.Media.ColorConverter]::ConvertFromString('#FF33373F')), 90
    $dc.DrawRoundedRectangle($grad, $null, $face, 30 * $s, 30 * $s)
    # "KB" in coral red, bold.
    $tf = New-Object System.Windows.Media.Typeface (New-Object System.Windows.Media.FontFamily 'Segoe UI'), ([System.Windows.FontStyles]::Normal), ([System.Windows.FontWeights]::Black), ([System.Windows.FontStretches]::Normal)
    $ft = New-Object System.Windows.Media.FormattedText 'KB', ([Globalization.CultureInfo]::InvariantCulture), ([System.Windows.FlowDirection]::LeftToRight), $tf, (112 * $s), (& $brush '#FFF25C54'), 1.0
    $x = $face.X + ($face.Width - $ft.Width) / 2
    $y = $face.Y + ($face.Height - $ft.Height) / 2 - 2 * $s
    $dc.DrawText($ft, (New-Object System.Windows.Point $x, $y))
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($z in $sizes) { , (New-IconPng $z) }
# ICO container with PNG-compressed entries (supported since Windows Vista).
$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $z = $sizes[$i]; $d = $pngs[$i]
    $w.Write([byte]($z % 256)); $w.Write([byte]($z % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$d.Length); $w.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $w.Write($d) }
$w.Close()
[System.IO.File]::WriteAllBytes([System.IO.Path]::ChangeExtension($Out, '.png'), $pngs[-1])
(Resolve-Path $Out).Path
