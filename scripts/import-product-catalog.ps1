# Build a display-only lookup from the internal R02 dictionary. Do not bundle the
# planning matrix or the generated private catalog in a customer installer.
param(
    [Parameter(Mandatory=$true)][string]$Reference,
    [string]$Destination=(Join-Path $env:LOCALAPPDATA 'KnxCommunicationKit\identity-r02.tsv')
)
$ErrorActionPreference='Stop'
$matrix=Get-Content -LiteralPath (Join-Path $Reference 'product-matrix-r02.json') -Encoding UTF8 -Raw|ConvertFrom-Json
$legacy=Get-Content -LiteralPath (Join-Path $Reference 'product-matrix-r01.json') -Encoding UTF8 -Raw|ConvertFrom-Json
if($matrix.manufacturer -cne 'M-0337' -or $matrix.revision -cne 'R02' -or $matrix.scope -cne 'planning'){throw 'Unexpected numbering dictionary'}
$codes=@{}
$rows=[System.Collections.Generic.List[string]]::new()
foreach($item in $matrix.models){
    if($null -eq $item.pid15 -and $item.security_target -eq "NA"){continue}
    $key=$item.model
    $hex=[BitConverter]::ToString([Text.Encoding]::ASCII.GetBytes($key)).Replace('-','')
    if($key -cnotmatch '^[A-Z]{2}[0-9]{2}[A-Z0-9]{2}[NS][1-9][0-9]{2}$' -or $codes.ContainsKey($key) -or $hex -cne $item.pid15){throw "Invalid model $key"}
    $codes[$key]=$true
    $name=($item.zh -replace '^KNX\s+','' -replace '[\r\n\t]+',' ').Trim()
    if(!$name){throw "Missing name for $key"}
    $rows.Add("R02`t$key`t$name")
}
foreach($retired in $matrix.retired.PSObject.Properties.Name){
    if($codes.ContainsKey($retired) -or $retired -cnotmatch '^[A-Z0-9]{10}$'){throw "Invalid retired model $retired"}
    $rows.Add("retired`t$retired`t-")
}
foreach($item in $legacy){
    if($item.legacy -cnotmatch '^[0-9]{10}$' -or $item.app -cnotmatch '^[A-F0-9]{4}-[A-F0-9]{2}-[A-F0-9]{4}$'){continue}
    $app=$item.app.Substring(0,7).Replace('-','')
    $name=$item.display -replace '[\r\n\t]+',' '
    $rows.Add("R01`t$($item.legacy)`t$app`t$name")
}
if(!$codes.Count){throw "No models"}
$path=[IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path (Split-Path $path) -Force|Out-Null
[IO.File]::WriteAllLines($path,$rows,[Text.Encoding]::UTF8)
Write-Output "Catalog $($codes.Count) R02 models, $($rows.Count) total records. $path"
