param(
    [Parameter(Mandatory=$true)][string]$DimmerProject,
    [Parameter(Mandatory=$true)][string]$PirProject,
    [Parameter(Mandatory=$true)][string]$GaDirectory,
    [string[]]$DemoProjects=@(),
    [string[]]$CombinedProjects=@()
)
# Offline only: C# writes the same plan files used by the UI; Java loads them into a fake bus.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dir=(New-Item -ItemType Directory -Force "$root\build\project-smoke").FullName
$cfg=Get-Content "$root\runtime.config.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$csc="C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src=Get-ChildItem "$root\src\KnxGroupMonitor\*.cs" | ForEach-Object FullName
& $csc /nologo /codepage:65001 /main:ProjectProfilesTest "/out:$dir\ProjectProfilesTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\ProjectProfilesTest.cs"
if($LASTEXITCODE){throw 'UI test build failed'}
$ga=Join-Path $GaDirectory 'DimmingActuator_4Fold_GA.ets-import'
$combinedArgs=@($CombinedProjects | ForEach-Object { "combined=$_" })
& "$dir\ProjectProfilesTest.exe" $DimmerProject $PirProject "$ga.xml" "$ga.zh-CN.xml" @DemoProjects @combinedArgs
if($LASTEXITCODE){throw 'Profile test failed'}
$javac=Join-Path (Split-Path $cfg.javaExe) javac.exe
$cp="$dir;$($cfg.calimeroRoot)\*"
$jf=Get-ChildItem "$root\src\CalimeroGroupMonitor\*.java" | ForEach-Object FullName
& $javac -encoding UTF-8 -cp $cp -d $dir @jf "$root\tests\CommissionTargetTest.java" "$root\tests\LoadSimulation.java" "$root\tests\DimmerTransferTest.java" "$root\tests\GvsCloseTest.java"
if($LASTEXITCODE){throw 'Backend test build failed'}
foreach($test in 'CommissionTargetTest','DimmerTransferTest','GvsCloseTest'){
    & $cfg.javaExe -cp $cp $test $dir
    if($LASTEXITCODE){throw "$test failed"}
}
