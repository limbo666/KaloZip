# Regenerates the KaloZip app icon (kalozip.ico) and the in-app logo (kalozip-logo.png)
# from the master artwork at the repository root: KaloZip.png.
# Usage: pwsh -File src\KaloZip.App\Assets\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = "Stop"

$root = Resolve-Path (Join-Path $PSScriptRoot "..\..\..")
$source = Join-Path $root "KaloZip.png"
if (-not (Test-Path -LiteralPath $source)) {
    throw "Master logo not found: $source"
}

$outDir = $PSScriptRoot
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$src = [System.Drawing.Bitmap]::FromFile($source)
try {
    function New-ScaledBitmap([int]$size) {
        $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        # ImageAttributes with a slight sharpen-ish contrast for tiny sizes keeps the zipper readable.
        $attr = New-Object System.Drawing.Imaging.ImageAttributes
        if ($size -le 24) {
            $cm = New-Object System.Drawing.Imaging.ColorMatrix
            # Mild contrast boost around mid-grey for 16-24 px frames only.
            $c = 1.12
            $t = (1.0 - $c) / 2.0
            $cm.Matrix00 = $c; $cm.Matrix11 = $c; $cm.Matrix22 = $c
            $cm.Matrix40 = $t; $cm.Matrix41 = $t; $cm.Matrix42 = $t
            $attr.SetColorMatrix($cm)
        }
        $dest = New-Object System.Drawing.Rectangle 0, 0, $size, $size
        $g.DrawImage($src, $dest, 0, 0, $src.Width, $src.Height, [System.Drawing.GraphicsUnit]::Pixel, $attr)
        $attr.Dispose()
        $g.Dispose()
        return $bmp
    }

    # 1) In-app logo: 512 x 512 PNG used by windows and views.
    $logoPath = Join-Path $outDir "kalozip-logo.png"
    $logo = New-ScaledBitmap 512
    $logo.Save($logoPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $logo.Dispose()
    "wrote $logoPath ($((Get-Item $logoPath).Length) bytes)"

    # 2) Multi-resolution ICO (PNG-compressed frames).
    $sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
    $frames = @()
    foreach ($sz in $sizes) {
        $bmp = New-ScaledBitmap $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $frames += ,@($sz, $ms.ToArray())
        $bmp.Dispose()
    }

    $icoPath = Join-Path $outDir "kalozip.ico"
    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter $fs
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($f in $frames) {
        $sz = [int]$f[0]; $data = [byte[]]$f[1]
        $dim = if ($sz -ge 256) { 0 } else { $sz }
        $bw.Write([byte]$dim)
        $bw.Write([byte]$dim)
        $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([UInt16]1); $bw.Write([UInt16]32)
        $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
        $offset += $data.Length
    }
    foreach ($f in $frames) { $bw.Write([byte[]]$f[1]) }
    $bw.Flush(); $bw.Dispose(); $fs.Dispose()
    "wrote $icoPath ($((Get-Item $icoPath).Length) bytes)"
}
finally {
    $src.Dispose()
}
