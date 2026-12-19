param(
 [Parameter(Mandatory=$true)][string]$RunDirectory,
 [Parameter(Mandatory=$true)][ValidatePattern('^[0-9]+$')][string]$Probe,
 [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$RestoreSha256,
 [string]$JLink='C:\Program Files\SEGGER\JLink_V984\JLink.exe',
 [string]$Models='166,224,225,222,223,94,93,159,158,157,155',
 [ValidateSet('7660:0002','28c2:0010')][string]$Usb='7660:0002',
 [switch]$TraceBoot,
 [switch]$IsolatedPir
)
$ErrorActionPreference='Stop'
if(!$IsolatedPir){throw 'Destructive, requires dedicated PIR and matching backup.'}
$kit=(Resolve-Path "$PSScriptRoot\..\..\..").Path
$dir=(Resolve-Path -LiteralPath $RunDirectory).Path
$cfg=Get-Content "$kit\runtime.config.json" -Raw | ConvertFrom-Json
$env:KNX_KIT_USB=$Usb
$cp="$dir\classes;$($cfg.calimeroRoot)\*"
function Assert-PirBackup {
    foreach($copy in 'before-a.bin','before-b.bin'){
        if((Get-Item $copy).Length -ne 131072 -or (Get-FileHash $copy).Hash -ne $RestoreSha256){throw 'PIR backup mismatch'}
    }
}
function Assert-PirIdle {
    if(Get-Process java,javaw,ETS6*,EITT*,JLink*,Ozone* -ErrorAction SilentlyContinue){throw 'Fixture busy'}
}
function Invoke-PirProbe([string]$Label,[string]$Chip,[string[]]$Lines){
    Assert-PirIdle
    $Lines|Set-Content "$Label.jlink" -Encoding ascii
    & $JLink -NoGui 1 -ExitOnError 1 -SelectEmuBySN $Probe -Device $Chip -If SWD -Speed 1000 -AutoConnect 1 -CommandFile "$Label.jlink" > "$Label.log"
    if($LASTEXITCODE -or !(Select-String -Path "$Label.log" -SimpleMatch 'Script processing completed.' -Quiet)){throw "Probe $Label failed"}
}
function Write-PirFixture([string]$Number){
    Assert-PirBackup
    if($Number -eq 'pir'){$file='before-a.bin';$digest=$RestoreSha256}
    else{
        $profile=Get-Content "$Number\profile.json" -Raw|ConvertFrom-Json
        $file="$Number\demo.bin";$digest=$profile.flash_sha256
        if($profile.number -ne [int]$Number){throw 'Profile mismatch'}
    }
    if((Get-Item $file).Length -ne 131072 -or (Get-FileHash $file).Hash -ne $digest){throw 'Flash source mismatch'}
    "$(Get-Date -Format o) FLASH $Number"
    Invoke-PirProbe "flash_$Number" 'STM32G070RB' @('h',"loadbin $file, 0x08000000","verifybin $file, 0x08000000","savebin read-$Number.bin, 0x08000000, 0x20000",'r','g','exit')
    if(!(Select-String -Path "flash_$Number.log" -SimpleMatch 'Verify successful.' -Quiet) -or (Get-FileHash "read-$Number.bin").Hash -ne $digest){throw "Readback mismatch $Number"}
    "$(Get-Date -Format o) FLASH_PASS $Number"
    Start-Sleep -Seconds 5
}
Push-Location -LiteralPath $dir
try {
    Assert-PirBackup
    $numbers=$Models.Split(',')
    foreach($n in $numbers){
        if($n -notin @('166','224','225','222','223','94','93','159','158','157','155')){throw 'Unknown number'}
        & $cfg.javaExe -cp $cp DemoDatabaseLoad check $dir $n default |Out-Null
        if($LASTEXITCODE){throw "Project $n"}
    }
    Assert-PirIdle
    'READ|0/0/1|1.001|0/0/1|1.1.1'|& $cfg.javaExe -cp $cp GroupOnce > control.log
    if($LASTEXITCODE -or !(Select-String -Path control.log -SimpleMatch 'RESULT|READ|1.1.1 ' -Quiet)){throw 'PIR liveness missing'}
    Invoke-PirProbe gate 'Cortex-M0' @('h','mem32 0x40015800 1','savebin gate.bin, 0x08000000, 0x20000','g','exit')
    if(!(Select-String -Path gate.log -Pattern '40015800 = [0-9A-Fa-f]{5}460' -Quiet) -or (Get-FileHash gate.bin).Hash -ne $RestoreSha256){throw 'Wrong board or flash changed'}
    $failed=@()
    try{
        foreach($n in $numbers){
            Write-PirFixture $n
            $meta=Get-Content "$n\profile.json" -Raw|ConvertFrom-Json
            if($TraceBoot){
                $state='0x{0:X8}' -f $meta.mem.ram
                foreach($step in 1,2){
                    Invoke-PirProbe "boot-$n-$step" 'Cortex-M0' @('h','regs',"mem8 $state 2",'g','exit')
                    Select-String -Path "boot-$n-$step.log" -Pattern 'PC = |XPSR =|SP\(R13\)|^2000[0-9a-f]{4} ='|ForEach-Object {$_.Line}
                    Start-Sleep -Seconds 3
                }
            }
            $watch=[Diagnostics.Stopwatch]::StartNew()
            & $cfg.javaExe -cp $cp DemoDatabaseLoad download $dir $n default 2> "$n\default.err" |Tee-Object "$n\default.log"|Select-String 'PROGRAM_|DEMO_PASS| RUN |FINAL OBJECT| WROTE '|ForEach-Object {$_.Line}
            $rc=$LASTEXITCODE
            $watch.Stop()
            if($rc -or !(Select-String -Path "$n\default.log" -SimpleMatch 'PROGRAM_CONFIRMED 1.1.1' -Quiet) -or !(Select-String -Path "$n\default.log" -SimpleMatch "DEMO_PASS $n default" -Quiet)){
                $failed+=$n;"FAIL $n";Get-Content "$n\default.err" -Tail 8;continue
            }
            $ram='0x{0:X8}' -f $meta.mem.ram
            Invoke-PirProbe "readback_$n" 'Cortex-M0' @('h',"savebin $n\default-ram.bin, $ram, 0x2","savebin $n\default-flash.bin, 0x08000000, 0x20000",'g','exit')
            python -B "$kit\scripts\verify-demo-readback.py" . $n default default
            if($LASTEXITCODE){$failed+=$n;"READBACK_FAIL $n";continue}
            "$(Get-Date -Format o) CASE_PASS $n $($watch.ElapsedMilliseconds) ms"
        }
    } finally {
        Write-PirFixture pir
        & $cfg.javaExe -cp $cp RestoredPirRead "$dir\restore-$(Get-Date -Format yyyyMMddHHmmss)" 2>restore.err |Tee-Object restore.log | Select-String 'RESTORED_MCB|RUNNING_OK|RX |PIR_RESTORE_AND_TIMING_PASS' |ForEach-Object {$_.Line}
        if($LASTEXITCODE -or !(Select-String -Path restore.log -SimpleMatch 'PIR_RESTORE_AND_TIMING_PASS' -Quiet)){throw 'PIR post restore check failed'}
    }
    if($failed.Count){throw "Unverified cases $failed"}
    'MATRIX_PASS'
}finally{Pop-Location}
