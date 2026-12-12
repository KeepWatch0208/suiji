$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assetDir = Join-Path (Split-Path $PSScriptRoot -Parent) 'assets'
New-Item -ItemType Directory -Path $assetDir -Force | Out-Null
$iconStream = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($iconStream)
$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = foreach ($size in $sizes) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.ScaleTransform(($size / 256.0), ($size / 256.0))
    $shape = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $shape.AddArc(8, 8, 88, 88, 180, 90)
    $shape.AddArc(160, 8, 88, 88, 270, 90)
    $shape.AddArc(160, 160, 88, 88, 0, 90)
    $shape.AddArc(8, 160, 88, 88, 90, 90)
    $shape.CloseFigure()
    $background = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#3D4B34'))
    $paper = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#F4F6ED'))
    $graphics.FillPath($background, $shape)
    $letters = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $font = [System.Drawing.FontFamily]::new('Segoe UI')
    $letters.AddString('SJ', $font, [int][System.Drawing.FontStyle]::Bold, 140, [System.Drawing.PointF]::new(0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $bounds = $letters.GetBounds()
    $fit = [Math]::Min((170.0 / $bounds.Width), (130.0 / $bounds.Height))
    $tx = (256 - $bounds.Width * $fit) / 2 - $bounds.X * $fit
    $ty = (256 - $bounds.Height * $fit) / 2 - $bounds.Y * $fit - 2
    $matrix = [System.Drawing.Drawing2D.Matrix]::new([single]$fit, 0, 0, [single]$fit, [single]$tx, [single]$ty)
    $letters.Transform($matrix)
    $graphics.FillPath($paper, $letters)
    $memory = [System.IO.MemoryStream]::new()
    $bitmap.Save($memory, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($size -eq 256) { $bitmap.Save((Join-Path $assetDir 'suiji.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    if ($size -eq 64) { $bitmap.Save((Join-Path $assetDir 'suiji-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    if ($size -eq 16) { $bitmap.Save((Join-Path $assetDir 'suiji-tray-16.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $imageBytes = $memory.ToArray()
    $memory.Dispose(); $matrix.Dispose(); $font.Dispose(); $letters.Dispose(); $shape.Dispose(); $paper.Dispose(); $background.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
    ,$imageBytes
}
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
    $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
[System.IO.File]::WriteAllBytes((Join-Path $assetDir 'suiji.ico'), $iconStream.ToArray())
$writer.Dispose(); $iconStream.Dispose()
