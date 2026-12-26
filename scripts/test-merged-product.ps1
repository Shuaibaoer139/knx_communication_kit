# Offline only. Takes the original product file, never opens USB or invokes commissioning.
param([Parameter(Mandatory=$true)][string]$Product,[string[]]$LayoutProjects=@())
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content "$root\runtime.config.json" -Raw -Encoding UTF8|ConvertFrom-Json
$dir=(New-Item -ItemType Directory -Force "$root\build\merged-test").FullName
$src=Get-ChildItem "$root\src\KnxGroupMonitor\*.cs"|ForEach-Object FullName
$csc="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /main:MergedProductTest "/out:$dir\MergedProductTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\MergedProductTest.cs"
if($LASTEXITCODE){throw 'Merged model test build failed'}
& "$dir\MergedProductTest.exe" (Resolve-Path -LiteralPath $Product).Path $dir @LayoutProjects
if($LASTEXITCODE){throw 'Merged model tests failed'}
& $csc /nologo /codepage:65001 /main:DeviceHomeTest "/out:$dir\DeviceHomeTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\DeviceHomeTest.cs"
if($LASTEXITCODE){throw 'Device home test build failed'}
& "$dir\DeviceHomeTest.exe" (Resolve-Path -LiteralPath $Product).Path
if($LASTEXITCODE){throw 'Device home tests failed'}
$bin=Split-Path $cfg.javaExe
$cp="$dir;$($cfg.calimeroRoot)\*"
$backend=Get-ChildItem "$root\src\CalimeroGroupMonitor\*.java"|ForEach-Object FullName
& "$bin\javac.exe" -encoding UTF-8 -cp $cp -d $dir @backend "$root\tests\MergedCommissionTest.java" "$root\tests\SystemBLayoutTest.java"
if($LASTEXITCODE){throw 'Merged transfer test build failed'}
& $cfg.javaExe -cp $cp SystemBLayoutTest
if($LASTEXITCODE){throw 'Layout discovery tests failed'}
& $cfg.javaExe -cp $cp MergedCommissionTest $dir
if($LASTEXITCODE){throw 'Merged transfer tests failed'}
