# Rebuild with Windows PowerShell 5.1. Requires only the Windows System.Drawing assembly.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-MarsVIconBitmap([int] $Size) {
    $art = [Drawing.Bitmap]::new(1024, 1024, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $draw = [Drawing.Graphics]::FromImage($art)
    $base = [Drawing.Drawing2D.GraphicsPath]::new()
    $shield = [Drawing.Drawing2D.GraphicsPath]::new()
    $brush = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#13775E'))
    $weight = if ($Size -le 16) { 19 } elseif ($Size -le 32) { 17 } else { 15 }
    $ink = [Drawing.Pen]::new([Drawing.Color]::White, $weight)
    try {
        $draw.ScaleTransform(4, 4)
        $draw.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $ink.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        $ink.StartCap = $ink.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $base.AddArc(4, 4, 112, 112, 180, 90)
        $base.AddArc(140, 4, 112, 112, 270, 90)
        $base.AddArc(140, 140, 112, 112, 0, 90)
        $base.AddArc(4, 140, 112, 112, 90, 90)
        $base.CloseFigure()
        $draw.FillPath($brush, $base)

        $shield.AddBezier(122, 46, 126, 44, 130, 44, 134, 46)
        $shield.AddBezier(134, 46, 153, 56, 171, 64, 194, 68)
        $shield.AddBezier(194, 68, 200, 69, 203, 72, 203, 78)
        $shield.AddLine(203, 78, 203, 108)
        $shield.AddBezier(203, 108, 203, 154, 176, 190, 134, 209)
        $shield.AddBezier(134, 209, 130, 211, 126, 211, 122, 209)
        $shield.AddBezier(122, 209, 80, 190, 53, 154, 53, 108)
        $shield.AddLine(53, 108, 53, 78)
        $shield.AddBezier(53, 78, 53, 72, 56, 69, 62, 68)
        $shield.AddBezier(62, 68, 85, 64, 103, 56, 122, 46)
        $shield.CloseFigure()
        $draw.DrawPath($ink, $shield)
        $ink.Width = $weight + 2
        $draw.DrawLines($ink, [Drawing.Point[]]@(
            [Drawing.Point]::new(94, 124), [Drawing.Point]::new(117, 147), [Drawing.Point]::new(163, 101)
        ))

        $result = [Drawing.Bitmap]::new($Size, $Size, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $raster = [Drawing.Graphics]::FromImage($result)
        try {
            $raster.CompositingMode = [Drawing.Drawing2D.CompositingMode]::SourceCopy
            $raster.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $raster.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
            $raster.DrawImage($art, [Drawing.Rectangle]::new(0, 0, $Size, $Size))
        } finally { $raster.Dispose() }
        return $result
    } finally {
        $ink.Dispose()
        $brush.Dispose()
        $base.Dispose()
        $shield.Dispose()
        $draw.Dispose()
        $art.Dispose()
    }
}

function New-MarsVIconFrame([int] $Size) {
    $image = New-MarsVIconBitmap $Size
    $data = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($data)
    try {
        if ($Size -eq 256) {
            $image.Save($data, [Drawing.Imaging.ImageFormat]::Png)
        } else {
            # A 32-bit Windows DIB has bottom-up BGRA scanlines and a separate 1-bit AND mask.
            $writer.Write([int]40)
            $writer.Write($Size)
            $writer.Write([int]($Size * 2))
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([byte[]]::new(24))
            $maskStride = [int]([Math]::Ceiling($Size / 32) * 4)
            $mask = [byte[]]::new($maskStride * $Size)
            for ($row = 0; $row -lt $Size; $row++) {
                for ($x = 0; $x -lt $Size; $x++) {
                    $pixel = $image.GetPixel($x, $Size - 1 - $row)
                    $writer.Write($pixel.ToArgb())
                    if ($pixel.A -eq 0) {
                        $index = $row * $maskStride + ($x -shr 3)
                        $mask[$index] = $mask[$index] -bor (128 -shr ($x % 8))
                    }
                }
            }
            $writer.Write($mask)
        }
        return ,$data.ToArray()
    } finally {
        $writer.Dispose()
        $data.Dispose()
        $image.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = foreach ($size in $sizes) { New-MarsVIconFrame $size }
$output = [IO.MemoryStream]::new()
$header = [IO.BinaryWriter]::new($output)
try {
    $header.Write([uint16]0)
    $header.Write([uint16]1)
    $header.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dimension = [byte]($sizes[$i] % 256)
        $header.Write($dimension)
        $header.Write($dimension)
        $header.Write([uint16]0)
        $header.Write([uint16]1)
        $header.Write([uint16]32)
        $header.Write([int]$frames[$i].Length)
        $header.Write([int]$offset)
        $offset += $frames[$i].Length
    }
    foreach ($frame in $frames) { $header.Write([byte[]]$frame) }
    [IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'MarsV.ico'), $output.ToArray())
} finally {
    $header.Dispose()
    $output.Dispose()
}
