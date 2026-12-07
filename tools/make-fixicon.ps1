# Builds a neutral GIMZZY icon (no third-party logos): 7 PNG frames in one .ico
param([string]$Out, [string]$Preview)
Add-Type -AssemblyName System.Drawing
$sizes = 16,24,32,48,64,128,256
$frames = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = [Math]::Max(2, [int]($s * 0.22)); $d = $r * 2; $m = [Math]::Max(0, [int]($s * 0.03)); $w = $s - 2*$m
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($m, $m, $d, $d, 180, 90); $path.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $path.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $path.AddArc($m, $m + $w - $d, $d, $d, 90, 90); $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF $m, $m, $w, $w
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255,255,138,61)), ([System.Drawing.Color]::FromArgb(255,123,47,247)), 45.0
    $g.FillPath($brush, $path)
    $fs = [single]($s * 0.68)
    $font = New-Object System.Drawing.Font 'Segoe UI Black', $fs, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
    $tr = New-Object System.Drawing.RectangleF 0, ([single]($s * 0.02)), $s, $s
    if ($s -ge 48) { $g.DrawString('F', $font, (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(90,0,0,0))), (New-Object System.Drawing.RectangleF ([single]($s*0.025)), ([single]($s*0.045)), $s, $s), $fmt) }
    $g.DrawString('F', $font, [System.Drawing.Brushes]::White, $tr, $fmt)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256 -and $Preview) { $bmp.Save($Preview, [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose(); $frames += ,($ms.ToArray())
}
$fsOut = [IO.File]::Create($Out); $bw = New-Object IO.BinaryWriter $fsOut
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$frames[$i].Length); $bw.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($f in $frames) { $bw.Write($f) }
$bw.Close()
