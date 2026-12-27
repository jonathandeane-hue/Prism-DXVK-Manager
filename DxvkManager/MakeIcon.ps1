Add-Type -AssemblyName System.Drawing
$images = @()
foreach ($size in @(16, 32, 48, 64, 128, 256)) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.ScaleTransform($size / 64.0, $size / 64.0)
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(2, 2, 16, 16, 180, 90)
    $path.AddArc(46, 2, 16, 16, 270, 90)
    $path.AddArc(46, 46, 16, 16, 0, 90)
    $path.AddArc(2, 46, 16, 16, 90, 90)
    $path.CloseFigure()
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.Point]::new(0, 0), [System.Drawing.Point]::new(64, 64),
        [System.Drawing.Color]::FromArgb(92, 230, 242), [System.Drawing.Color]::FromArgb(134, 113, 255))
    $graphics.FillPath($brush, $path)
    $bolt = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $points = [System.Drawing.Point[]]@(
        [System.Drawing.Point]::new(35, 9), [System.Drawing.Point]::new(17, 35),
        [System.Drawing.Point]::new(30, 35), [System.Drawing.Point]::new(26, 55),
        [System.Drawing.Point]::new(49, 25), [System.Drawing.Point]::new(36, 25))
    $bolt.AddPolygon($points)
    $ink = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(16, 21, 42))
    $graphics.FillPath($ink, $bolt)
    $stream = [System.IO.MemoryStream]::new()
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += ,@{ Size = $size; Bytes = $stream.ToArray() }
    $stream.Dispose(); $ink.Dispose(); $bolt.Dispose(); $brush.Dispose()
    $path.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
$file = [System.IO.File]::Create((Join-Path $PSScriptRoot 'prism.ico'))
$writer = [System.IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($image in $images) {
        $dimension = if ($image.Size -eq 256) { 0 } else { $image.Size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$image.Bytes.Length); $writer.Write([uint32]$offset)
        $offset += $image.Bytes.Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image.Bytes) }
} finally { $writer.Dispose(); $file.Dispose() }
