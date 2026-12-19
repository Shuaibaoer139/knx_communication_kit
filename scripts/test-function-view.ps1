param(
    [Parameter(Mandatory=$true)][string]$PirProject,
    [Parameter(Mandatory=$true)][string]$EtsProject,
    [Parameter(Mandatory=$true)][string]$SwitchProject
)
# Transport is replaced by a local delegate. No USB or serial devices are touched.
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$config=Get-Content -LiteralPath "$root\runtime.config.json" -Raw -Encoding UTF8|ConvertFrom-Json
$dest=(New-Item -ItemType Directory -Path "$root\build\function-tests" -Force).FullName
$src=Get-ChildItem "$root\src\KnxGroupMonitor\*.cs"|ForEach-Object FullName
$csc='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /codepage:65001 /main:FunctionViewTest "/out:$dest\FunctionViewTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\FunctionViewTest.cs"
if($LASTEXITCODE){throw 'UI build failed'}
& "$dest\FunctionViewTest.exe" $PirProject $EtsProject "$dest\pir.png"
if($LASTEXITCODE){throw 'PIR view failed'}
& "$dest\FunctionViewTest.exe" $SwitchProject '-' "$dest\switch.png"
if($LASTEXITCODE){throw 'Switch view failed'}
& $csc /nologo /codepage:65001 /main:PresetTest "/out:$dest\PresetTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\PresetTest.cs"
if($LASTEXITCODE){throw 'Preset UI build failed'}
& "$dest\PresetTest.exe" $PirProject $EtsProject "$dest\preset.png"
if($LASTEXITCODE){throw 'Preset UI failed'}
& $csc /nologo /codepage:65001 /main:DebugPanelTest "/out:$dest\DebugPanelTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\DebugPanelTest.cs"
if($LASTEXITCODE){throw 'Monitor UI build failed'}
& "$dest\DebugPanelTest.exe" $PirProject $EtsProject "$dest\debug-simulated.png"
if($LASTEXITCODE){throw 'Offline monitor simulation failed'}
$cp="$dest;$($config.calimeroRoot)\*"
& (Join-Path (Split-Path $config.javaExe) javac.exe) -encoding UTF-8 -cp $cp -d $dest "$root\src\CalimeroGroupMonitor\KitUsb.java" "$root\src\CalimeroGroupMonitor\GroupOnce.java" "$root\tests\GroupOnceTest.java" "$root\src\CalimeroGroupMonitor\DeviceDescriptor.java" "$root\tests\KitUsbTest.java"
if($LASTEXITCODE){throw 'Java compile failed'}
& $config.javaExe -cp $cp GroupOnceTest
if($LASTEXITCODE){throw 'group telegram tests failed'}
& $config.javaExe -cp $cp KitUsbTest
if($LASTEXITCODE){throw 'USB selection failed'}
