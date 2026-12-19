param(
    [Parameter(Mandatory=$true)][string]$DatabaseRoot,
    [string]$JLink='C:\Program Files\SEGGER\JLink_V984\JLink.exe',
    [switch]$RunOnIsolatedPir
)
$ErrorActionPreference='Stop'
$kit=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$root=Join-Path $kit ('build\abb-demo-test\run-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$jl=$JLink
$bin=New-Item -ItemType Directory -Path "$root\classes" -Force
Write-Output "RUN=$root"
python -B "$PSScriptRoot\build-demo-images.py" $DatabaseRoot $root
if ($LASTEXITCODE){throw 'Input validation failed'}
$cfg=Get-Content "$kit\runtime.config.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$cp="$root\classes;$($cfg.calimeroRoot)\*"
$expected='DCED8D10712F06E5A99BEEB6CB030F2745728016BE7C41F98FC2D19648AFA684'
$files=Get-ChildItem -LiteralPath "$kit\src\CalimeroGroupMonitor" -Filter '*.java' | ForEach-Object FullName
& (Join-Path (Split-Path $cfg.javaExe) 'javac.exe') -encoding UTF-8 -cp $cp -d $bin.FullName @files (Join-Path $kit 'tests\RestoredPirRead.java')
if($LASTEXITCODE){throw 'Build failed'}
foreach($id in @('166','224','225','222','223','94','93','159','158','157','155')){
    foreach($variant in @('default','custom','max')){
        if(Test-Path -LiteralPath "$root\$id\$variant"){
            & $cfg.javaExe -cp $cp DemoDatabaseLoad check $root $id $variant
            if($LASTEXITCODE){throw 'Unapproved test data'}
        }
    }
}
# Legacy live suite below is tied to one archived PIR. The current 11-board plan uses Invoke-DemoMatrix.ps1.
if(!$RunOnIsolatedPir){Write-Output 'PREPARE_PASS (offline only)';return}
if(!(Test-Path -LiteralPath $jl)){throw 'SEGGER J-Link Commander required'}
function Assert-Original {
 if ((Get-FileHash 'pir-original-a.bin').Hash -ne $expected -or (Get-FileHash 'pir-original-b.bin').Hash -ne $expected) {throw 'Original backup validation failed'}
}
function Invoke-BoardOperation([string]$task,[string]$device,[string[]]$commands) {
 if(Get-Process java -ErrorAction SilentlyContinue){throw 'KNX backend active'}
 $commands | Set-Content -LiteralPath "$task.jlink" -Encoding ASCII
 & $jl -NoGui 1 -ExitOnError 1 -Device $device -If SWD -Speed 1000 -AutoConnect 1 -CommandFile "$task.jlink" 2>&1 | Set-Content -LiteralPath "$task.log" -Encoding UTF8
 if ($LASTEXITCODE -or !(Select-String -Path "$task.log" -SimpleMatch 'Script processing completed.' -Quiet)){throw "Jlink $task failed"}
}
function Load-BoardDemo([string]$n) {
 Assert-Original
 if ($n -eq 'pir'){$image='pir-original-a.bin';$hash=$expected}
 else {
  $m=Get-Content "$n\profile.json" -Encoding UTF8 -Raw |ConvertFrom-Json
  if($n -notin @('166','94','159','158') -or "$($m.number)" -ne $n){throw 'wrong profile'}
  $image="$n\demo.bin";$hash=$m.flash_sha256
 }
 if((Get-Item -LiteralPath $image).Length -ne 131072 -or (Get-FileHash -LiteralPath $image).Hash -ne $hash){throw 'Image hash mismatch'}
 Write-Output "$(Get-Date -Format o) FLASH $n"
 Invoke-BoardOperation "flash_$n" 'STM32G070RB' @('h',"loadbin $image, 0x08000000","verifybin $image, 0x08000000","savebin read-$n.bin, 0x08000000, 0x20000",'r','g','exit')
 if(!(Select-String -Path "flash_$n.log" -SimpleMatch 'Verify successful.' -Quiet) -or (Get-FileHash "read-$n.bin").Hash -ne $hash){throw "Readback $n failed"}
 Write-Output "$(Get-Date -Format o) FLASH_PASS $n $hash"
 Start-Sleep -Seconds 5
}
function Test-BoardProject([string]$n,[string]$variant,[string]$label) {
 $m=Get-Content "$n\profile.json" -Encoding UTF8 -Raw|ConvertFrom-Json
 Write-Output "$(Get-Date -Format o) DATABASE $n $label"
 & $cfg.javaExe -cp $cp DemoDatabaseLoad download $root $n $variant 2>&1 | Set-Content -LiteralPath "$n\$label.log" -Encoding UTF8
 if ($LASTEXITCODE -or !(Select-String -SimpleMatch "DEMO_PASS $n $variant" -Path "$n\$label.log" -Quiet)){throw "Database validation $n $label failed"}
 $ram='0x{0:X8}' -f $m.mem.ram
 Invoke-BoardOperation "readback_$($n)_$label" 'Cortex-M0' @('h',"savebin $n\$label-ram.bin, $ram, 0x2","savebin $n\$label-flash.bin, 0x08000000, 0x20000",'g','exit')
 python -B "$PSScriptRoot\verify-demo-readback.py" . $n $label $variant
 if ($LASTEXITCODE) {throw "SWD validation $n $label failed"}
}

Push-Location -LiteralPath $root
try {
    Invoke-BoardOperation 'original' 'Cortex-M0' @('h','savebin pir-original-a.bin, 0x08000000, 0x20000','savebin pir-original-b.bin, 0x08000000, 0x20000','g','exit')
    Assert-Original
    try {
        foreach ($n in @('166','94','159','158')) {
            Load-BoardDemo $n
            Test-BoardProject $n 'default' 'default'
            Test-BoardProject $n 'custom' 'custom'
            if($n -in @('159','158')){Test-BoardProject $n 'max' 'max'}
            if($n -eq '166'){Test-BoardProject $n 'default' 'return'}
        }
    } finally {
        Load-BoardDemo 'pir'
    }
    Invoke-BoardOperation 'after-reboot' 'Cortex-M0' @('h','savebin pir-final.bin, 0x08000000, 0x20000','g','exit')
    if((Get-FileHash 'pir-final.bin').Hash -ne $expected){throw 'PIR flash after reboot differs'}
    & $cfg.javaExe -cp $cp RestoredPirRead "$root\restored" 2>&1 | Tee-Object -FilePath 'restored.log'
    if($LASTEXITCODE){throw 'Restored PIR did not pass the bus check'}
    Write-Output 'NONSECURE_DEMOS_AND_PIR_RESTORE_PASS'
} finally { Pop-Location }
