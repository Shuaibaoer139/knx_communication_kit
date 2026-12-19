param(
    [Parameter(Mandatory=$true)][string]$PirProject,
    [Parameter(Mandatory=$true)][string]$EtsProject,
    [Parameter(Mandatory=$true)][string]$Baseline,
    [string[]]$ReplayPlans=@()
)
# Offline only. Fake USB process, fake PIR line, and previously saved data.
$ErrorActionPreference="Stop"
$root=(Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$cfg=Get-Content "$root\runtime.config.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$dir=(New-Item -ItemType Directory -Force "$root\build\workspace-tests").FullName
$javac=Join-Path (Split-Path $cfg.javaExe) javac.exe
$cp="$dir;$($cfg.calimeroRoot)\*"
$javaFiles=Get-ChildItem "$root\src\CalimeroGroupMonitor\*.java"|ForEach-Object FullName
& $javac -encoding UTF-8 -cp $cp -d $dir @javaFiles "$root\tests\CommissionTargetTest.java" "$root\tests\LoadSimulation.java" "$root\tests\FastCommissionTest.java" "$root\tests\PartialReplayTest.java"
if($LASTEXITCODE){throw 'Java compile failed'}
& $cfg.javaExe -cp $cp CommissionTargetTest
if($LASTEXITCODE){throw 'Target test failed'}
& $cfg.javaExe -cp $cp FastCommissionTest $Baseline
if($LASTEXITCODE){throw 'Fast download simulation failed'}
if($ReplayPlans.Count){
    & $cfg.javaExe -cp $cp PartialReplayTest @ReplayPlans
    if($LASTEXITCODE){throw 'Saved partial plan replay failed'}
}
$cs=Get-ChildItem "$root\src\KnxGroupMonitor\*.cs"|ForEach-Object FullName
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /main:WorkspaceTest "/out:$dir\WorkspaceTest.exe" "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @cs "$root\tests\WorkspaceTest.cs"
if($LASTEXITCODE){throw 'C# compile failed'}
& "$dir\WorkspaceTest.exe" $PirProject $EtsProject $Baseline $dir
if($LASTEXITCODE){throw 'Workspace test failed'}
