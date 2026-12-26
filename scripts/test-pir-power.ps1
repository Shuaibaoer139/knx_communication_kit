param([switch]$ConfirmIsolatedPirPowerCycle,[switch]$TraceStartup)
# Requires the dedicated COM14 channel 1 relay and the original PIR baseline.
if (!$ConfirmIsolatedPirPowerCycle) { throw 'This test turns off power for 55 seconds. Use -ConfirmIsolatedPirPowerCycle on the isolated bench.' }
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$cfg=Get-Content -LiteralPath "$root\runtime.config.json" -Raw | ConvertFrom-Json
$dest="$root\build\power-check"
$run=Join-Path $dest ("pir-"+(Get-Date -Format "yyyyMMdd-HHmmss-fff"))
$bin="$root\build\preview\project-profiles"
if(!(Test-Path "$bin\calimero-monitor\PirApplicationLoad.class")){ & "$PSScriptRoot\build.ps1" -Preview }
$cp="$dest;$bin\calimero-monitor;$bin\calimero-patch;$($cfg.calimeroRoot)\*"

New-Item -ItemType Directory -Path $run|Out-Null
"RUN=$run"
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $dest "$root\tests\PirPowerCheck.java" "$root\tests\PirBootTrace.java" "$root\tests\PirRelayStatus.java"
if($LASTEXITCODE){throw 'build'}
if(Get-Process java -ErrorAction SilentlyContinue){throw "busy"}
if(!$TraceStartup){
    & $cfg.javaExe -cp $cp PirPowerCheck before "$run\before" 2>&1 |Tee-Object -FilePath "$run\before.log"|Select-String 'PROFILE_MATCH|HASH|OBJECT|READY|Exception'
    if($LASTEXITCODE){throw 'before'}
    $pre=Get-Item -LiteralPath "$run\before.log"
    if((Get-Date)-$pre.LastWriteTime -gt [timespan]::FromMinutes(5) -or !(Select-String -LiteralPath $pre.FullName -SimpleMatch 'PIR_READY before' -Quiet)){throw 'missing recent baseline'}
}
if(Test-Path "$run\relay.log"){throw 'power cycle already attempted'}
$relay=Get-CimInstance Win32_SerialPort |Where-Object {$_.DeviceID -eq "COM14" -and $_.PNPDeviceID -like 'USB\VID_1209&PID_C550&MI_00\*'}
if(!$relay){throw 'unexpected relay'}
if(Get-Process java -ErrorAction SilentlyContinue){throw 'interface in use'}
function Write-PirRelayLog([string]$Line){
    "$(Get-Date -Format o) $Line" | Tee-Object -FilePath "$run\relay.log" -Append
}
$port=[IO.Ports.SerialPort]::new('COM14',9600,'None',8,'One')
$port.WriteTimeout=1000
$offAttempted=$false
$probe=$null
try {
    $port.Open()
    Write-PirRelayLog 'COM14 9600 8N1'
    $port.Write('R01ON;')
    Write-PirRelayLog 'INITIAL R01ON;'
    Start-Sleep -Milliseconds 500
    $port.DiscardInBuffer()
    $offAttempted=$true
    $port.Write('R01OFF;')
    $timer=[Diagnostics.Stopwatch]::StartNew()
    Write-PirRelayLog 'SENT R01OFF;'
    # The fixture still answered for at least ten seconds after switch-off.
    Start-Sleep -Seconds 30
    Write-PirRelayLog ("RX HEX "+[BitConverter]::ToString([Text.Encoding]::ASCII.GetBytes($port.ReadExisting())))
    $probe=Start-Process -FilePath $cfg.javaExe -ArgumentList @('-cp',('"'+$cp+'"'),'PirPowerCheck','offline',('"'+$run+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$run\offline.log" -RedirectStandardError "$run\offline.err"
    $left=55000-$timer.ElapsedMilliseconds
    if($left -gt 0){Start-Sleep -Milliseconds ([int]$left)}
    $probeDone=$probe.HasExited -and $probe.ExitCode -eq 0
}finally{
    try{
        if($offAttempted){
            for($n=0;$n -lt 3;$n++){
                try{
                    if(!$port.IsOpen){$port.Open()}
                    $port.Write('R01ON;')
                    $offAttempted=$false
                    break
                }catch{Start-Sleep -Milliseconds 400}
            }
            if($offAttempted){throw 'COM14 restore ON failed'}
            Write-PirRelayLog 'SENT R01ON;'
            Start-Sleep -Milliseconds 750
            Write-PirRelayLog ("RX HEX "+[BitConverter]::ToString([Text.Encoding]::ASCII.GetBytes($port.ReadExisting())))
        }
    }finally{$port.Dispose()}
}
if($probe -and !$probe.WaitForExit(12000)){throw 'wait for read probe'}
Get-Content -LiteralPath "$run\offline.log","$run\offline.err" -Tail 9
if($TraceStartup){
    & $cfg.javaExe -cp $cp PirBootTrace 2>&1 | Tee-Object -FilePath "$run\boot.log" | Select-String 'DD0 |OBJECT |SAMPLE |HEARTBEAT |SUMMARY|Exception in'
    if($LASTEXITCODE){throw 'trace incomplete'}
    Write-Output "DIAGNOSTIC_ONLY $run"
    return
}
Start-Sleep -Seconds 40
& $cfg.javaExe -cp $cp PirPowerCheck after "$run\after" 2>&1 | Tee-Object -FilePath "$run\after.log"| Select-String 'PROFILE_MATCH|HASH|OBJECT|READBACK|READY|Exception|interval_ms|PASS consecutive'
if($LASTEXITCODE){throw "post-check failed"}
if(!$probeDone -or !(Select-String -LiteralPath "$run\offline.log" -SimpleMatch 'OFFLINE_CONFIRMED' -Quiet)){throw 'offline evidence requires review'}
Write-Output "POWER_AND_RUNTIME_PASS $run"
