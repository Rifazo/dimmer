# Renders README images straight from the built app's own drawing code (no screen capture):
#   docs/screenshots/popup.png       the tray popup at 2x
#   docs/screenshots/tray-icons.png  the tray icon at five levels, on dark and light taskbars
# Usage: powershell -File scripts/screenshot.ps1   (run build.ps1 first)
param([int]$Level = 62)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'docs\screenshots'
New-Item -ItemType Directory -Force $out | Out-Null
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $root 'dist\Dimmer.exe')))
$bf = [Reflection.BindingFlags]'Instance,NonPublic,Public'

# ---- popup ----
$S = 2
$t = $asm.GetType('Popup')
$p = [Activator]::CreateInstance($t, $true)
$t.GetField('scale', $bf).SetValue($p, [single]$S)
$p.ClientSize = New-Object Drawing.Size (320 * $S), (216 * $S)
$t.GetMethod('SetState').Invoke($p, @($Level, $true, 'DDC/CI', 'BACKLIGHT'))
$t.GetProperty('StartupOn').SetValue($p, $true)
$t.GetField('knob', $bf).SetValue($p, [single]1)
$tick = $t.GetMethod('OnTick', $bf)
1..45 | ForEach-Object { $tick.Invoke($p, @($null, [EventArgs]::Empty)) }
$t.GetField('hover', $bf).SetValue($p, 0)
$raw = New-Object Drawing.Bitmap $p.Width, $p.Height
$p.DrawToBitmap($raw, (New-Object Drawing.Rectangle 0, 0, $p.Width, $p.Height))

# rounded corners + border, like the real window on Windows 11
$img = New-Object Drawing.Bitmap $raw.Width, $raw.Height
$g = [Drawing.Graphics]::FromImage($img)
$g.SmoothingMode = 'AntiAlias'; $g.Clear([Drawing.Color]::Transparent)
$rect = [Drawing.RectangleF]::new(0.5, 0.5, $raw.Width - 1, $raw.Height - 1)
$path = $asm.GetType('Theme').GetMethod('Round').Invoke($null, [object[]]@($rect, [single](8 * $S)))
$g.FillPath((New-Object Drawing.TextureBrush $raw), $path)
$g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(0, 92, 48)), 2), $path)
$img.Save((Join-Path $out 'popup.png'), [Drawing.Imaging.ImageFormat]::Png)
$p.Dispose()

# ---- tray icons ----
$render = $asm.GetType('IconArt').GetMethod('Render')
$levels = 100, 75, 50, 25, 0
$cw = 140; $W = $cw * $levels.Count; $rowH = 110
$sheet = New-Object Drawing.Bitmap $W, ($rowH * 2)
$g = [Drawing.Graphics]::FromImage($sheet)
$g.TextRenderingHint = 'AntiAliasGridFit'
$font = New-Object Drawing.Font 'Cascadia Mono', 13, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Center'
$rows = @(@{ bg = [Drawing.Color]::FromArgb(28, 28, 28); fg = [Drawing.Color]::FromArgb(170, 170, 170) },
          @{ bg = [Drawing.Color]::FromArgb(238, 238, 238); fg = [Drawing.Color]::FromArgb(80, 80, 80) })
for ($r = 0; $r -lt 2; $r++) {
  $g.FillRectangle((New-Object Drawing.SolidBrush $rows[$r].bg), 0, $r * $rowH, $W, $rowH)
  for ($i = 0; $i -lt $levels.Count; $i++) {
    $lit = [int][Math]::Ceiling($levels[$i] / 12.5)
    $ic = $render.Invoke($null, @(48, $lit, $false))
    $g.DrawImage($ic, $i * $cw + ($cw - 48) / 2, $r * $rowH + 16, 48, 48)
    $g.DrawString("$($levels[$i])%", $font, (New-Object Drawing.SolidBrush $rows[$r].fg), (New-Object Drawing.RectangleF ($i * $cw), ($r * $rowH + 74), $cw, 20), $sf)
  }
}
$sheet.Save((Join-Path $out 'tray-icons.png'), [Drawing.Imaging.ImageFormat]::Png)
"saved $out\popup.png, $out\tray-icons.png"
