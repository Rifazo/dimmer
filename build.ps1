# Builds dist\Dimmer.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# Pass 1 compiles without an icon and uses it to render assets\Dimmer.ico + assets\icon.png;
# pass 2 embeds that icon. The PE build timestamp is zeroed so the exe carries no build time.
$ErrorActionPreference = 'Stop'
$csc  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
$src  = "$PSScriptRoot\src\Dimmer.cs", "$PSScriptRoot\src\Ui.cs"
$refs = '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Management.dll'
$opts = '/nologo', '/optimize+', '/debug-', '/target:winexe', '/platform:anycpu', '/codepage:65001'
$ico  = "$PSScriptRoot\assets\Dimmer.ico"
$dist = "$PSScriptRoot\dist"
$tmp  = Join-Path $env:TEMP ('dimmer-iconpass-' + [guid]::NewGuid().ToString('N') + '.exe')
New-Item -ItemType Directory -Force $dist, "$PSScriptRoot\assets" | Out-Null

& $csc $opts "/out:$tmp" $refs $src
if ($LASTEXITCODE) { throw 'compile (pass 1) failed' }

Add-Type -AssemblyName System.Drawing
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($tmp))
$art = $asm.GetType('IconArt')
$art.GetMethod('WriteIco').Invoke($null, @($ico))
$png = $art.GetMethod('Render').Invoke($null, @(256, 8, $true))
$png.Save("$PSScriptRoot\assets\icon.png", [Drawing.Imaging.ImageFormat]::Png); $png.Dispose()
Remove-Item $tmp

& $csc $opts "/win32icon:$ico" "/out:$dist\Dimmer.exe" $refs $src
if ($LASTEXITCODE) { throw 'compile (pass 2) failed' }
# zero the COFF TimeDateStamp (e_lfanew + 8)
$exe = "$dist\Dimmer.exe"
$bytes = [IO.File]::ReadAllBytes($exe)
$pe = [BitConverter]::ToInt32($bytes, 0x3C)
for ($i = 0; $i -lt 4; $i++) { $bytes[$pe + 8 + $i] = 0 }
[IO.File]::WriteAllBytes($exe, $bytes)
"built $exe"
