param([Parameter(Mandatory=$true)][string]$Baseline,[switch]$RunOnIsolatedPir)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content -LiteralPath (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$dest=Join-Path $root ('build\unload\run-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$cp="$dest;$($cfg.calimeroRoot)\*"
$source=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\CalimeroGroupMonitor') -Filter '*.java' | ForEach-Object FullName)
$source+=@('LoadSimulation','PartialLoadTest','PirUnloadedRead') | ForEach-Object {Join-Path $root "tests\$_.java"}
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $dest @source
if($LASTEXITCODE){throw "build"}
Write-Output "RUN=$dest"
& $cfg.javaExe -cp $cp PartialLoadTest "$Baseline\parameters.bin" "$Baseline\bindings.bin" | Tee-Object -FilePath "$dest\simulation.log" | Select-Object -Last 1
if($LASTEXITCODE){throw 'offline test'}
if(!$RunOnIsolatedPir){return}
$session=Join-Path $dest 'test'
foreach($part in 'expected','target'){
    $dir=Join-Path "$session.plan" $part
    New-Item -ItemType Directory -Path $dir | Out-Null
    $names=@('parameters.bin','bindings.bin')
    $digests=foreach($file in $names){ Copy-Item -LiteralPath "$Baseline\$file" -Destination $dir; (Get-FileHash -LiteralPath "$dir\$file").Hash }
    if($digests[0] -ne '8C55B1946806E12ED254575E6091C3F2BDA075CF77ECE21A09FFCBF0ADD6CA53' -or
        $digests[1] -ne 'C49269D188FB9046081AC14B881B89645806E58CAD17F70F6B62F2B33E5CC0B9'){throw 'Not the reference PIR baseline'}
    Set-Content -LiteralPath "$dir\digest.txt" -Value ($digests -join ' ') -Encoding ASCII
}
& $cfg.javaExe -cp $cp PirProjectLoad unload $session 2>&1 | Tee-Object -FilePath "$dest\unload.log"
if($LASTEXITCODE -or !(Test-Path -LiteralPath "$session\unloaded")){throw "Unload unconfirmed. Check $session before recovery."}
try {
    & $cfg.javaExe -cp $cp PirUnloadedRead 2>&1 | Tee-Object -FilePath "$dest\independent.log"
    if($LASTEXITCODE){throw 'Unloaded device status or heartbeat failed'}
} finally {
    & $cfg.javaExe -cp $cp PirProjectLoad recover $session 2>&1 | Tee-Object -FilePath "$dest\recover.log"
    if($LASTEXITCODE -or !(Test-Path -LiteralPath "$session\finished")){throw "Restore unconfirmed: $session"}
}
Write-Output 'INDEPENDENT_UNLOAD_RESTORE_PASS'
