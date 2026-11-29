# Draws the app icon (a dark tile: a narrow sidebar beside a page, as the window
# looks) at every size Windows asks for, and packs them into one .ico.
#   powershell -File tools/make-icon.ps1
param([string]$Out = "$PSScriptRoot\..\src\Plain\Assets")

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    if ($d -le 0.5) { $p.AddRectangle((New-Object System.Drawing.RectangleF($x, $y, $w, $h))); return $p }
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Render([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [single]$size
    $tile = New-RoundedRect 0 0 $s $s ($s * 0.23)
    $rect = New-Object System.Drawing.RectangleF(0, 0, $s, $s)
    $top = [System.Drawing.Color]::FromArgb(255, 0x34, 0x36, 0x3B)
    $bottom = [System.Drawing.Color]::FromArgb(255, 0x1A, 0x1B, 0x1E)
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $top, $bottom, 90)
    $g.FillPath($fill, $tile)

    $m = [Math]::Max(2.5, $s * 0.19)
    $gap = [Math]::Max(1.0, $s * 0.06)
    $barW = [Math]::Max(2.0, $s * 0.13)
    $innerH = $s - 2 * $m
    $bar = New-RoundedRect $m $m $barW $innerH ($barW * 0.45)
    $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0x6F, 0xD0, 0xA2))), $bar)

    $pageX = $m + $barW + $gap
    $page = New-RoundedRect $pageX $m ($s - $m - $pageX) $innerH ([Math]::Max(1.0, $s * 0.07))
    $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0xF3, 0xF3, 0xF1))), $page)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($size in $sizes) {
    $bmp = Render $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $bmp.Save("$Out\Plain.png", [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

# ICO: a header, one 16-byte entry per size, then each PNG.
$file = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($file)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $w.Write($png) }
$w.Flush()
[System.IO.File]::WriteAllBytes("$Out\Plain.ico", $file.ToArray())
"Wrote $Out\Plain.ico ($($sizes -join ', ') px) and Plain.png"
