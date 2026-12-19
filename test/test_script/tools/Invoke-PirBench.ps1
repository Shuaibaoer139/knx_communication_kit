param(
 [Parameter(Mandatory=$true)][string]$Target,
 [Parameter(Mandatory=$true)][string]$Project,
 [Parameter(Mandatory=$true)][ValidateSet('C-FULL','C-PARTIAL','C-RESTORE','C-SAME')][string]$CaseId,
 [Parameter(Mandatory=$true)][ValidateSet('2/0/1','0/0/1')][string]$CurrentGroup,
 [switch]$IsolatedPir
)
$ErrorActionPreference='Stop'
if(!$IsolatedPir){throw 'Requires the isolated PIR and permission to install the 1.1.1 project.'}
$root=(Resolve-Path "$PSScriptRoot\..\..\..").Path
$fixture=Get-Content "$PSScriptRoot\..\plans\PIR.json" -Raw | ConvertFrom-Json
$contract=Get-Content "$PSScriptRoot\..\device-table-contract.json" -Raw | ConvertFrom-Json
$case=$fixture.cases | Where-Object id -eq $CaseId
if(!$case -or $contract.tables.adt.address -ne '0x1002' -or $contract.tables.ast.address -ne '0x157C' -or $contract.tables.cot.address -ne '0x206E' -or $contract.parameterRegions[0].address -ne '0x2298' -or ($contract.pid5.ownerObjects -join ',') -ne '1,2,3,4' -or $contract.tables.ast.semantics -ne 'adtIndexObject'){throw 'Profile mismatch'}
if((Get-FileHash $Project).Hash -ne $fixture.project -or (Get-FileHash "$Target\parameters.bin").Hash -ne $fixture.parameters -or (Get-FileHash "$Target\bindings.bin").Hash -ne $fixture.tables){throw 'Unexpected project or restore source'}
if(Get-Process java,javaw,ETS6*,EITT* -ErrorAction SilentlyContinue){throw 'USB busy'}
$cfg=Get-Content "$root\runtime.config.json" -Raw|ConvertFrom-Json
$bin="$root\build\preview\pir-checked"
$cp="$bin\calimero-patch;$bin\calimero-monitor;$($cfg.calimeroRoot)\*"
$env:KNX_KIT_USB=$fixture.usb
$dir="$root\build\pir-bench\$(Get-Date -Format yyyyMMdd-HHmmss-fff)-$CaseId"
New-Item -ItemType Directory -Path $dir|Out-Null
Write-Output "RUN=$dir"
function New-PirImage([string]$Folder,[int]$Period){
    New-Item -ItemType Directory -Path $Folder|Out-Null
    $bytes=[IO.File]::ReadAllBytes("$Target\parameters.bin")
    if($bytes.Length -ne 4096 -or $bytes[1] -ne 30){throw 'Bad P-2'}
    $bytes[1]=$Period
    [IO.File]::WriteAllBytes("$Folder\parameters.bin",$bytes)
    Copy-Item -LiteralPath "$Target\bindings.bin" -Destination $Folder
    $digest=(Get-FileHash "$Folder\parameters.bin").Hash+' '+(Get-FileHash "$Folder\bindings.bin").Hash
    Set-Content "$Folder\digest.txt" $digest -Encoding ascii
}
New-PirImage "$dir\session.plan\target" $case.value
if($case.action -eq 'partial'){
    $period=if($CaseId -eq 'C-RESTORE'){15}else{30}
    New-PirImage "$dir\session.plan\expected" $period
}
Copy-Item "$PSScriptRoot\..\plans\PIR.json","$PSScriptRoot\..\device-table-contract.json" -Destination $dir
"READ|$CurrentGroup|1.001|$CurrentGroup|1.1.1" | & $cfg.javaExe -cp $cp GroupOnce | Tee-Object "$dir\pre.log" |Select-String 'RESULT|SELECTED'
if($LASTEXITCODE -or !(Select-String -Path "$dir\pre.log" -SimpleMatch "RESULT|READ|1.1.1 " -Quiet)){throw 'No DUT positive control'}
$clock=[Diagnostics.Stopwatch]::StartNew()
'GO' | & $cfg.javaExe -cp $cp PirCommission $case.action 1.1.1 "$dir\session" --verify 2> "$dir\stderr.log" |Tee-Object "$dir\transfer.log" | Select-String 'COMMISSION\|(CHECK|CRC|AUTO_ON|MATCH|COMMIT|RESTART|FINAL)|LOAD_PASS|DOWNLOAD_PASS|NO_CHANGES|PARTIAL_BYTES|VERIFIED_SEGMENT|ALLOCATION|COMPLETED_MCB'
$code=$LASTEXITCODE
$clock.Stop()
$expected=if($CaseId -eq 'C-SAME'){'NO_CHANGE '}else{'VERIFIED '}
$expected+=(Get-Content "$dir\session.plan\target\digest.txt" -Raw).Trim()
if($code -or !(Test-Path "$dir\session\finished") -or (Get-Content "$dir\session\finished" -Raw).Trim() -ne $expected){Get-Content "$dir\stderr.log" -Tail 16;throw "No verified receipt. Inspect $dir before retrying."}
@{case=$CaseId;elapsedMs=$clock.ElapsedMilliseconds;result='TRANSFER_PASS';receipt=$expected}|ConvertTo-Json|Set-Content "$dir\result.json"
"TRANSFER_PASS $CaseId $($clock.ElapsedMilliseconds) ms"
