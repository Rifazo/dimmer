# Renders a README title banner in Dimmer's own style: black glass, green code rain, scanlines,
# HUD corner brackets, glowing mono lettering and the brightness slider.
# The design lives in scripts/banner-template.html; this script screenshots it with headless Edge.
# Usage: powershell -File scripts/make-banner.ps1 -Text "Install" -Out docs/banners/install.png [-Kind hero|section] [-Tagline "..."] [-Seed 3] [-Level 62]
param(
  [Parameter(Mandatory)][string]$Text,
  [Parameter(Mandatory)][string]$Out,
  [ValidateSet('hero', 'section')][string]$Kind = 'section',
  [string]$Tagline = '',
  [int]$Seed = 3,
  [int]$Level = -1
)
$ErrorActionPreference = 'Stop'
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge not found' }
$H = if ($Kind -eq 'hero') { 400 } else { 160 }
$template = (Resolve-Path "$PSScriptRoot\banner-template.html").Path
$url = ([Uri]$template).AbsoluteUri + '?kind=' + $Kind + '&seed=' + $Seed + '&text=' + [Uri]::EscapeDataString($Text) + '&tagline=' + [Uri]::EscapeDataString($Tagline)
if ($Level -ge 0) { $url += '&level=' + $Level }
$outPath = if ([IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path (Get-Location) $Out }
New-Item -ItemType Directory -Force (Split-Path $outPath) | Out-Null
# a throwaway profile keeps this away from any Edge window that is already open
$profileDir = Join-Path $env:TEMP ('dimmer-banner-' + [guid]::NewGuid().ToString('N'))
$edgeArgs = @('--headless=new', '--disable-gpu', '--hide-scrollbars', '--no-first-run', '--default-background-color=00000000',
  '--force-device-scale-factor=1', "--window-size=1280,$H", "--user-data-dir=`"$profileDir`"", "--screenshot=`"$outPath`"", '--virtual-time-budget=1500', "`"$url`"")
$p = Start-Process -FilePath $edge -ArgumentList $edgeArgs -PassThru -WindowStyle Hidden
if (-not $p.WaitForExit(60000)) { Stop-Process -Id $p.Id -Force; throw 'Edge timed out' }
Remove-Item -Recurse -Force $profileDir -ErrorAction SilentlyContinue
if (-not (Test-Path $outPath)) { throw "no screenshot written for $Text" }
"saved $outPath"
