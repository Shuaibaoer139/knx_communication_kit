param([ValidateSet('observe','apply15','restore30','simulate')][string]$Mode='observe')
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$bin=Split-Path $cfg.javaExe
$out=Join-Path $root 'build\cycle-trial'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$libs=(Get-ChildItem -LiteralPath $cfg.calimeroRoot -Filter '*.jar' | ForEach-Object FullName) -join ';'
$sources=@('src\CalimeroGroupMonitor\KitUsb.java','src\CalimeroGroupMonitor\DeviceDescriptor.java','src\CalimeroGroupMonitor\CalimeroGroupMonitor.java','src\CalimeroGroupMonitor\PirCycleTrial.java') | ForEach-Object { Join-Path $root $_ }
if ($Mode -eq 'simulate') { $sources += (Join-Path $root 'tests\PirCycleTrialTest.java') }
& (Join-Path $bin 'javac.exe') -encoding UTF-8 -cp $libs -d $out @sources
if ($LASTEXITCODE) { throw 'Trial build failed' }
if ($Mode -eq 'simulate') {
    & $cfg.javaExe -cp "$out;$libs" PirCycleTrialTest $out
    if ($LASTEXITCODE) { throw 'Simulation failed' }
    return
}
$prefix=Join-Path $out ((Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + $Mode)
& $cfg.javaExe -cp "$out;$libs" PirCycleTrial $Mode "$prefix.before.txt" | Tee-Object -FilePath "$prefix.log"
if ($LASTEXITCODE) { throw "Trial did not pass. Inspect $prefix.log before taking further action." }
