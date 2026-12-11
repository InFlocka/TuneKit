# Рисует значок TuneKit (тёмный квадрат, дуга-«спидометр», буква T) и сохраняет TuneKit.ico
# с размерами 16–256. Запускать один раз; готовый .ico лежит в репозитории.
param([string]$Out = (Join-Path $PSScriptRoot 'TuneKit.ico'))
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$S) {
    $bmp = New-Object Drawing.Bitmap $S, $S, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.Clear([Drawing.Color]::Transparent)
    $r = [single]($S * 0.22); $m = [single]($S * 0.03); $w = [single]($S - 2 * $m)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, 2 * $r, 2 * $r, 180, 90); $path.AddArc($m + $w - 2 * $r, $m, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($m + $w - 2 * $r, $m + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90); $path.AddArc($m, $m + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90); $path.CloseFigure()
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF $S, $S), ([Drawing.Color]::FromArgb(255, 30, 36, 48)), ([Drawing.Color]::FromArgb(255, 14, 17, 23))
    $g.FillPath($bg, $path)
    # дуга-шкала
    $pw = [single]([math]::Max(1.5, $S * 0.11)); $pad = [single]($S * 0.2); $d = [single]($S - 2 * $pad)
    $track = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 52, 60, 76)), $pw; $track.StartCap = 'Round'; $track.EndCap = 'Round'
    $g.DrawArc($track, $pad, $pad, $d, $d, 135, 270)
    $arc = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.PointF 0, $S), (New-Object Drawing.PointF $S, 0), ([Drawing.Color]::FromArgb(255, 59, 130, 246)), ([Drawing.Color]::FromArgb(255, 34, 211, 238))
    $pen = New-Object Drawing.Pen $arc, $pw; $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, $pad, $pad, $d, $d, 135, 200)
    # буква T
    if ($S -ge 24) {
        $f = New-Object Drawing.Font 'Segoe UI', ([single]($S * 0.34)), ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
        $g.DrawString('T', $f, [Drawing.Brushes]::White, (New-Object Drawing.RectangleF 0, ([single]($S * 0.04)), $S, $S), $sf)
    }
    $g.Dispose(); $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { $b = New-Frame $s; $ms = New-Object IO.MemoryStream; $b.Save($ms, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray() }
$fs = [IO.File]::Create($Out); $bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $bw.Write([byte]($s % 256)); $bw.Write([byte]($s % 256)); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write([byte[]]$p) }
$bw.Close()
"icon: $Out ($((Get-Item $Out).Length) bytes)"
