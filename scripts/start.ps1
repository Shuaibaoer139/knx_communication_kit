param(
    [switch]$Rebuild,
    [switch]$Preview,
    [string]$ParameterFile,
    [switch]$ReadParameters,
    [string]$EtsProject,
    [switch]$Demos,
    [switch]$Replay,
    [switch]$Legacy,
    [string]$QuickProject,
    [switch]$ChannelTemplates,
    [string]$MemoryPlan,
    [ValidateRange(0,65535)][int]$PresetObject = 0
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$config = Get-Content -LiteralPath (Join-Path $root "runtime.config.json") -Raw -Encoding UTF8 |
    ConvertFrom-Json
$build = Join-Path $root "build"
if ($Preview) { $build = Join-Path $build "preview\project-profiles" }
$exe = Join-Path $build "KnxGroupMonitor.exe"
if ($Rebuild -or -not (Test-Path -LiteralPath $exe)) {
    & (Join-Path $PSScriptRoot "build.ps1") -Preview:$Preview | Out-Host
}

if ($Replay) {
    & $exe -replay 1
    return
}
$monitorClasses = Join-Path $build "calimero-monitor"
$patchClasses = Join-Path $build "calimero-patch"
$libs = (Get-ChildItem -LiteralPath ([string]$config.calimeroRoot) -Filter "*.jar" |
    ForEach-Object FullName) -join ";"
$classPath = "$patchClasses;$monitorClasses;$libs"
$groupMap = [string]$config.groupMap
if (-not [System.IO.Path]::IsPathRooted($groupMap)) {
    $groupMap = Join-Path $root $groupMap
}
$devices = @($config.deviceNames.PSObject.Properties |
    ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ";"

$editorArgs = @()
if($Legacy){$editorArgs=@('-legacy','1')}
if($QuickProject){$editorArgs=@('-quickproject',(Resolve-Path -LiteralPath $QuickProject).Path)}
if($Demos){ $editorArgs = @('-demos','1') }
if ($ParameterFile) {
    $editorArgs = @('-parameterfile', $ParameterFile)
    if ($PresetObject -gt 0) { $editorArgs += @('-preset',[string]$PresetObject) }
    elseif ($MemoryPlan) { $editorArgs += @('-memory',(Resolve-Path -LiteralPath $MemoryPlan).Path) }
    elseif ($ChannelTemplates) { $editorArgs += @('-channels','1') }
    elseif ($ReadParameters) { $editorArgs += @('-readparameters', '1') }
    if ($EtsProject) { $editorArgs += @('-etsproject', $EtsProject) }
}
& $exe `
    -java ([string]$config.javaExe) `
    -classpath $classPath `
    -usb ([string]$config.usbDevice) `
    -tool ([string]$config.toolAddress) `
    -groupmap $groupMap `
    -devices $devices @editorArgs
