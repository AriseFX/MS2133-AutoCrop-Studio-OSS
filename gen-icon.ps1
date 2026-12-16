$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [Math]::Max(1, [int]($size * 0.04))
    $w = $size - 2 * $pad
    $rad = [Math]::Max(3, [int]($size * 0.22))

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $rad * 2
    $path.AddArc($pad, $pad, $d, $d, 180, 90)
    $path.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $path.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90)
    $path.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $fill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(87, 222, 195))
    $g.FillPath($fill, $path)

    # Same crop corners and center ring as the studio navigation mark.
    $ink = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(10, 36, 35), 2.6)
    $ink.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $ink.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $ink.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.TranslateTransform([float]$pad, [float]$pad)
    $g.ScaleTransform([float]($w / 32.0), [float]($w / 32.0))
    for ($i = 0; $i -lt 4; $i++) {
        $g.DrawLine($ink, 12, 5, 5, 5)
        $g.DrawLine($ink, 5, 5, 5, 12)
        $g.TranslateTransform(32, 0)
        $g.RotateTransform(90)
    }
    $g.DrawEllipse($ink, 12, 12, 8, 8)

    $fill.Dispose(); $ink.Dispose(); $path.Dispose(); $g.Dispose()
    return $bmp
}

function Convert-BitmapToIcoPayload([System.Drawing.Bitmap]$bmp) {
    $sz = $bmp.Width
    $ms = New-Object System.IO.MemoryStream
    if ($sz -ge 256) {
        # Standard Vista+ PNG-compressed 256x256 icon entry
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = $ms.ToArray()
        $ms.Dispose()
        return ,$bytes
    }

    # Standard 32bpp BGRA DIB payload for 16/32/48/64 (100% compatible with .NET Icon & Win32 titlebar)
    $bw = New-Object System.IO.BinaryWriter($ms)
    $andStride = [int]([Math]::Ceiling($sz / 32.0)) * 4
    $imgSize = ($sz * $sz * 4) + ($andStride * $sz)

    $bw.Write([uint32]40)            # biSize
    $bw.Write([int32]$sz)            # biWidth
    $bw.Write([int32]($sz * 2))      # biHeight (XOR + AND)
    $bw.Write([uint16]1)             # biPlanes
    $bw.Write([uint16]32)            # biBitCount
    $bw.Write([uint32]0)             # biCompression = BI_RGB
    $bw.Write([uint32]$imgSize)      # biSizeImage
    $bw.Write([int32]0)              # biXPelsPerMeter
    $bw.Write([int32]0)              # biYPelsPerMeter
    $bw.Write([uint32]0)             # biClrUsed
    $bw.Write([uint32]0)             # biClrImportant

    # Bottom-up BGRA XOR pixels
    for ($y = $sz - 1; $y -ge 0; $y--) {
        for ($x = 0; $x -lt $sz; $x++) {
            $c = $bmp.GetPixel($x, $y)
            $bw.Write([byte]$c.B)
            $bw.Write([byte]$c.G)
            $bw.Write([byte]$c.R)
            $bw.Write([byte]$c.A)
        }
    }
    # 1-bit AND mask (zeros; alpha channel handles transparency)
    $andMask = New-Object byte[] ($andStride * $sz)
    $bw.Write($andMask)
    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return ,$bytes
}

$sizes = @(16, 32, 48, 64, 256)
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $payload = Convert-BitmapToIcoPayload $bmp
    $bmp.Dispose()
    $images += ,@($s, $payload)
}

$outIco = Join-Path $PSScriptRoot 'app.ico'
$fs = [System.IO.File]::Create($outIco)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$images.Count)

$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $sz = [int]$img[0]
    $data = [byte[]]$img[1]
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($img in $images) {
    $bw.Write([byte[]]$img[1])
}
$bw.Flush(); $bw.Dispose(); $fs.Dispose()
Write-Host "Generated $outIco ($((Get-Item $outIco).Length) bytes)"
