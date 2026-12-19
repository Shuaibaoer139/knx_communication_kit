param([Parameter(Mandatory=$true)][string]$Baseline,[switch]$RunOnIsolatedPir)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content -LiteralPath (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$dest=Join-Path $root ('build\partial\run-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$cp="$dest;$($cfg.calimeroRoot)\*"
$source=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\CalimeroGroupMonitor') -Filter '*.java' | ForEach-Object FullName)
$source+=@('LoadSimulation','PartialLoadTest','PartialFixture') | ForEach-Object { Join-Path $root "tests\$_.java" }
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $dest @source
if($LASTEXITCODE){throw "build"}
Write-Output "RUN=$dest"
$plan=Join-Path $dest 'test.plan'
$dir=New-Item -ItemType Directory -Path "$plan\expected" -Force
$digests=foreach($file in @('parameters.bin','bindings.bin')){
    Copy-Item -LiteralPath "$Baseline\$file" -Destination $dir.FullName
    (Get-FileHash -LiteralPath "$($dir.FullName)\$file").Hash
}
Set-Content -LiteralPath "$($dir.FullName)\digest.txt" -Value ($digests -join ' ') -Encoding ASCII
& $cfg.javaExe -cp $cp PartialLoadTest "$Baseline\parameters.bin" "$Baseline\bindings.bin" | Tee-Object -FilePath "$dest\simulation.log" | Select-Object -Last 1
if($LASTEXITCODE){throw 'offline test'}
& $cfg.javaExe -cp $cp PartialFixture $plan | Tee-Object -FilePath "$dest\fixture.log" | Select-Object -Last 1
if($LASTEXITCODE){throw 'fixture preparation failed'}
if(!$RunOnIsolatedPir){return}
foreach($part in @('test','restore')){
    $session=Join-Path $dest $part
    & $cfg.javaExe -cp $cp PirProjectLoad partial $session 2>&1 | Tee-Object -FilePath "$session.log"
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$session\finished")) {throw "Partial download failed. Inspect $session before attempting recovery."}
    if (!(Select-String -LiteralPath "$session.log" -SimpleMatch ' PARTIAL_DOWNLOAD_PASS' -Quiet) -or
        !(Select-String -LiteralPath "$session.log" -SimpleMatch ' PARTIAL_BYTES 1' -Quiet)) {throw 'Unexpected partial load result'}
}
Write-Output "PIR_PARTIAL_ROUNDTRIP_PASS"
