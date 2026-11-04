$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$frames = @()
foreach ($size in @(16, 24, 32, 48, 64, 128, 256)) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $buffer = New-Object System.IO.MemoryStream
    try {
        $graphics.Clear([System.Drawing.Color]::White)
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform($size / 32.0, $size / 32.0)
        $outline = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(51, 51, 51), 1)
        try { $graphics.DrawRectangle($outline, 0.5, 0.5, 31, 31) } finally { $outline.Dispose() }
        $points = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF(18, 3)), (New-Object System.Drawing.PointF(8, 18)),
            (New-Object System.Drawing.PointF(14, 18)), (New-Object System.Drawing.PointF(11, 29)),
            (New-Object System.Drawing.PointF(25, 12)), (New-Object System.Drawing.PointF(18, 12)))
        $graphics.FillPolygon([System.Drawing.Brushes]::Black, $points)
        $bitmap.Save($buffer, [System.Drawing.Imaging.ImageFormat]::Png)
        $frames += ,@{ Size = $size; Bytes = $buffer.ToArray() }
    } finally { $graphics.Dispose(); $bitmap.Dispose(); $buffer.Dispose() }
}
$target = [System.IO.File]::Create((Join-Path $PSScriptRoot 'Lawmurf.ico'))
$writer = New-Object System.IO.BinaryWriter($target)
try {
    $writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = if ($frame.Size -eq 256) { 0 } else { $frame.Size }
        $writer.Write([Byte]$dimension); $writer.Write([Byte]$dimension)
        $writer.Write([Byte]0); $writer.Write([Byte]0); $writer.Write([UInt16]1); $writer.Write([UInt16]32)
        $writer.Write([UInt32]$frame.Bytes.Length); $writer.Write([UInt32]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([Byte[]]$frame.Bytes) }
} finally { $writer.Dispose() }
