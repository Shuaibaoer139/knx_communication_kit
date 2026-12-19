param(
    [ValidateSet('simulate','inspect','reload','recover')][string]$Mode='inspect',
    [string]$Session,
    [string]$Parameters,
    [string]$Tables,
    [switch]$ConfirmIsolatedPir
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cfg=Get-Content (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$build=Join-Path $root 'build\pir-application'
New-Item -ItemType Directory -Force -Path $build | Out-Null
$libs=(Get-ChildItem -LiteralPath $cfg.calimeroRoot -Filter '*.jar'|ForEach-Object FullName) -join ';'
$files=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\CalimeroGroupMonitor') -Filter '*.java' | ForEach-Object FullName)
$files+=Join-Path $root 'tests\LoadSimulation.java'
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $libs -d $build @files
if ($LASTEXITCODE) { throw 'Build failed' }
if ($Mode -eq 'simulate') {
    if(!$Parameters -or !$Tables){throw 'Supply captured -Parameters and -Tables files.'}
    & $cfg.javaExe -cp "$build;$libs" LoadSimulation $Parameters $Tables
    if ($LASTEXITCODE) { throw 'Simulation failed' }
    return
}
if (($Mode -eq 'reload' -or $Mode -eq 'recover') -and !$ConfirmIsolatedPir) {
    throw 'Reload interrupts the application. Check the isolated PIR, recovery project and 1.1.1 before opting in.'
}
if ($Mode -eq 'recover' -and !$Session){throw 'Supply the original interrupted session directory.'}
if (!$Session) { $Session=Join-Path $build (Get-Date -Format 'yyyyMMdd-HHmmss-fff') }
$log=Join-Path $build ((Get-Date -Format 'yyyyMMdd-HHmmss-fff')+'-'+$Mode+'.log')
Write-Output "SESSION=$Session"
& $cfg.javaExe -cp "$build;$libs" PirApplicationLoad $Mode $Session | Tee-Object -FilePath $log
if ($LASTEXITCODE) {throw "Application operation not confirmed. Preserve $Session and $log"}
