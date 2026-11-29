# Draws the app icon: the Baybayin syllable DU (DA U+1707 with the kudlit
# below, U+1713), the first syllable of Dungaw, light on a dark rounded tile. Every size Windows asks for goes into
# one .ico, so the app never needs a Baybayin font installed.
#   powershell -File tools/make-icon.ps1
# Needs a font with the Tagalog block; Windows 11's "Sans Serif Collection" has it.
param(
    [string]$Out = "$PSScriptRoot\..\src\Dungaw\Assets",
    [string]$FontName = "Sans Serif Collection"
)

Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null

$installed = (New-Object System.Drawing.Text.InstalledFontCollection).Families.Name
if ($installed -notcontains $FontName) { throw "Font '$FontName' isn't installed; pass -FontName with one that has Baybayin." }
$font = New-Object System.Drawing.FontFamily($FontName)
$glyph = [string][char]0x1707 + [char]0x1713   # Baybayin DA + kudlit below = DU

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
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
    $rect = New-Object System.Drawing.RectangleF(0, 0, $s, $s)
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect,
        [System.Drawing.Color]::FromArgb(255, 0x34, 0x36, 0x3B),
        [System.Drawing.Color]::FromArgb(255, 0x1A, 0x1B, 0x1E), 90)
    $g.FillPath($fill, (New-RoundedRect 0 0 $s $s ($s * 0.23)))

    # The character, centred on its own outline (not the font's line box).
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddString($glyph, $font, 0, 100, (New-Object System.Drawing.PointF(0, 0)),
        [System.Drawing.StringFormat]::GenericTypographic)
    $b = $path.GetBounds()
    $box = $s * 0.62
    $scale = [Math]::Min($box / $b.Width, $box / $b.Height)
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate($s / 2, $s / 2)
    $m.Scale($scale, $scale)
    $m.Translate(-($b.X + $b.Width / 2), -($b.Y + $b.Height / 2))
    $path.Transform($m)

    $ink = [System.Drawing.Color]::FromArgb(255, 0xF3, 0xF3, 0xF1)
    $g.FillPath((New-Object System.Drawing.SolidBrush($ink)), $path)
    # A little more weight than the font gives, and more at small sizes, so the
    # character survives the taskbar and matches at every size.
    $weight = if ($size -le 48) { [Math]::Max(0.6, $s * 0.04) } else { $s * 0.022 }
    $pen = New-Object System.Drawing.Pen($ink, [single]$weight)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $pen.StartCap = $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawPath($pen, $path)
    $g.Dispose()
    return $bmp
}

# The small sizes as classic 32-bit bitmaps (what every Windows API reads),
# 256 px as PNG (what keeps the file small).
function To-IcoBitmap([System.Drawing.Bitmap]$bmp) {
    $n = $bmp.Width
    $data = $bmp.LockBits((New-Object System.Drawing.Rectangle(0, 0, $n, $n)),
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($n * $n * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)
    $maskRow = [Math]::Ceiling($n / 32) * 4
    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([uint32]40); $bw.Write([int32]$n); $bw.Write([int32]($n * 2))
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]0)
    $bw.Write([uint32]($n * $n * 4 + $maskRow * $n))
    $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
    for ($row = $n - 1; $row -ge 0; $row--) { $bw.Write($pixels, $row * $n * 4, $n * 4) }   # bottom-up
    $bw.Write((New-Object byte[] ($maskRow * $n)))                                           # AND mask: alpha does the work
    $bw.Flush()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($size in $sizes) {
    $bmp = Render $size
    if ($size -ge 256) {
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Save("$Out\Dungaw.png", [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
    } else {
        $bytes = To-IcoBitmap $bmp
    }
    $bmp.Dispose()
    , $bytes
}

# ICO: a header, one 16-byte entry per size, then each image.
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
[System.IO.File]::WriteAllBytes("$Out\Dungaw.ico", $file.ToArray())
"Wrote $Out\Dungaw.ico ($($sizes -join ', ') px) and Dungaw.png"
