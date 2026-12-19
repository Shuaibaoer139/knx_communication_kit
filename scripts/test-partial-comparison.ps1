param([Parameter(Mandatory=$true)][string]$PirProject,[Parameter(Mandatory=$true)][string]$Baseline)
# Offline only. There is deliberately no switch for connecting to a live target.
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content -LiteralPath "$root\runtime.config.json" -Encoding UTF8 -Raw | ConvertFrom-Json
$dir=(New-Item -ItemType Directory -Path "$root\build\comparison\$([guid]::NewGuid().ToString('N'))").FullName
"RUN=$dir"
$csc='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src=Get-ChildItem "$root\src\KnxGroupMonitor\*.cs"|ForEach-Object FullName
& $csc /nologo /codepage:65001 /main:PartialScenarios "/out:$dir\PartialScenarios.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\PartialScenarios.cs"
if($LASTEXITCODE){throw 'C# compile failed'}
& "$dir\PartialScenarios.exe" $PirProject $Baseline $dir
if($LASTEXITCODE){throw 'C# plans failed'}
& $csc /nologo /codepage:65001 /main:MemoryTest "/out:$dir\MemoryTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\MemoryTest.cs"
if($LASTEXITCODE){throw 'Memory test compile failed'}
& "$dir\MemoryTest.exe" $PirProject $dir
if($LASTEXITCODE){throw 'Memory mapping or export failed'}
$cp="$dir;$($cfg.calimeroRoot)\*"
$src=Get-ChildItem "$root\src\CalimeroGroupMonitor\*.java"|ForEach-Object FullName
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $dir @src "$root\tests\LoadSimulation.java" "$root\tests\PartialComparison.java"
if($LASTEXITCODE){throw 'Java compile failed'}
& $cfg.javaExe -cp $cp PartialComparison $dir "$root\tests\recorded\pir-partial" | Tee-Object -FilePath "$dir\comparison.log" | Select-String 'EQUIVALENT|ARCHIVE_MATCH'
if($LASTEXITCODE){throw 'Comparison failed'}
