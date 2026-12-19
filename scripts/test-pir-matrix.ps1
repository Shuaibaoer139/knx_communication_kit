param(
    [Parameter(Mandatory=$true)][string]$ProductXml,
    [Parameter(Mandatory=$true)][string]$PirProject,
    [Parameter(Mandatory=$true)][string]$EtsProject,
    [Parameter(Mandatory=$true)][string]$Baseline,
    [switch]$RunOnIsolatedPir
)
# Defaults to offline compilation, virtual loading, cancellation and recovery.
# Hardware use is opt-in for one isolated 1.1.1 development device.
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$run=Join-Path $root ('build\matrix\run-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$cp="$run;$($cfg.calimeroRoot)\*"
$source=Get-ChildItem (Join-Path $root 'src\KnxGroupMonitor') -File -Filter '*.cs'|ForEach-Object FullName
$cs='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $cs /nologo /codepage:65001 /main:PirMatrix "/out:$run\PirMatrix.exe" /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @source (Join-Path $root 'tests\PirMatrix.cs')
if($LASTEXITCODE){throw 'Compiler build failed'}
Write-Output "RUN=$run"
& "$run\PirMatrix.exe" $ProductXml $PirProject $EtsProject $Baseline "$run\plans"
if($LASTEXITCODE){throw 'Plan incomplete'}
$javaFiles=Get-ChildItem (Join-Path $root 'src\CalimeroGroupMonitor') -File -Filter '*.java'|ForEach-Object FullName
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $run @javaFiles (Join-Path $root 'tests\LoadSimulation.java') (Join-Path $root 'tests\ProjectLoadTest.java')
if($LASTEXITCODE){throw 'Loader build failed'}
& $cfg.javaExe -cp $cp ProjectLoadTest "$run\plans" | Tee-Object -FilePath "$run\simulation.log" | Select-String 'MATRIX_SIMULATION_PASS'
if($LASTEXITCODE){throw 'Simulation failed'}
if(!$RunOnIsolatedPir){return}

# Preserve the personalized product configuration as the final project-derived target.
$plans=@('variant-1','variant-2','variant-3','variant-3-restore')
$last="$run\plans\variant-1.plan\expected"
foreach($name in $plans) {
    $session=Join-Path $run $name
    New-Item -ItemType Directory -Path "$session.plan" | Out-Null
    Copy-Item -LiteralPath $last -Destination "$session.plan\expected" -Recurse
    Copy-Item -LiteralPath "$run\plans\$name.plan\target" -Destination "$session.plan\target" -Recurse
    Write-Output "SESSION=$session"
    & $cfg.javaExe -cp $cp PirProjectLoad download $session 2>&1 | Tee-Object -FilePath "$session.log"
    if($LASTEXITCODE -or !(Test-Path -LiteralPath "$session\finished")){throw "Stop at $session. Inspect device state and saved image before recovery."}
    if(!(Select-String -LiteralPath "$session\finished" -SimpleMatch 'VERIFIED ' -Quiet)){throw "Not verified: $session"}
    $last="$session.plan\target"
}
Write-Output "MATRIX_HARDWARE_PASS $run"
