param([switch]$Preview)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$config = Get-Content -LiteralPath (Join-Path $root "runtime.config.json") -Raw -Encoding UTF8 |
    ConvertFrom-Json
$java = [string]$config.javaExe
$calimeroRoot = [string]$config.calimeroRoot
if (-not (Test-Path -LiteralPath $java)) {
    throw "Java executable not found: $java"
}
if (-not (Test-Path -LiteralPath $calimeroRoot)) {
    throw "Calimero directory not found: $calimeroRoot"
}

$javac = Join-Path (Split-Path -Parent $java) "javac.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path -LiteralPath $javac)) {
    throw "javac.exe not found: $javac"
}
if (-not (Test-Path -LiteralPath $csc)) {
    throw "C# compiler not found: $csc"
}

$build = Join-Path $root "build"
if ($Preview) { $build = Join-Path $build "preview\project-profiles" }
$patchClasses = Join-Path $build "calimero-patch"
$monitorClasses = Join-Path $build "calimero-monitor"
New-Item -ItemType Directory -Force -Path $patchClasses,$monitorClasses | Out-Null
$libs = (Get-ChildItem -LiteralPath $calimeroRoot -Filter "*.jar" |
    ForEach-Object FullName) -join ";"

& $javac -encoding UTF-8 -cp $libs -d $patchClasses `
    (Join-Path $root "src\CalimeroGroupMonitor\DeviceDescriptor.java")
if ($LASTEXITCODE -ne 0) {
    throw "DeviceDescriptor build failed with exit $LASTEXITCODE"
}

& $javac -encoding UTF-8 -cp "$patchClasses;$libs" -d $monitorClasses `
    (Join-Path $root "src\CalimeroGroupMonitor\KitUsb.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\CalimeroGroupMonitor.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\GroupOnce.java") (Join-Path $root "src\CalimeroGroupMonitor\WorkspaceMonitor.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\DemoDatabaseLoad.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirCycleTrial.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirProjectLoad.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirCommission.java") (Join-Path $root "src\CalimeroGroupMonitor\MergedCommission.java") (Join-Path $root "src\CalimeroGroupMonitor\SystemBLayout.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirPartial.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirApplicationLoad.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirTableUpdate.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirBindings.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\KnxAddressTask.java") `
    (Join-Path $root "src\CalimeroGroupMonitor\PirParameters.java")
if ($LASTEXITCODE -ne 0) {
    throw "CalimeroGroupMonitor build failed with exit $LASTEXITCODE"
}

$exe = Join-Path $build "KnxGroupMonitor.exe"
$references = @(
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll"
)
& $csc /nologo /codepage:65001 /target:winexe /platform:anycpu @references "/out:$exe" `
    "/resource:$root\profiles\verified-demos.zip,KNX.Demos" `
    (Join-Path $root "src\KnxGroupMonitor\DemoCatalog.cs") (Join-Path $root "src\KnxGroupMonitor\DemoWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\KnxGroupMonitor.cs") `
    (Join-Path $root "src\KnxGroupMonitor\RegressionWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ProjectShortcuts.cs") `
    (Join-Path $root "src\KnxGroupMonitor\Preflight.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ParameterEditor.cs") `
    (Join-Path $root "src\KnxGroupMonitor\DynamicModel.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ParameterCodec.cs") (Join-Path $root "src\KnxGroupMonitor\MergedProduct.cs") (Join-Path $root "src\KnxGroupMonitor\SystemBDefinition.cs") (Join-Path $root "src\KnxGroupMonitor\SystemBProcedure.cs") (Join-Path $root "src\KnxGroupMonitor\LayoutInspector.cs") (Join-Path $root "src\KnxGroupMonitor\DeviceHome.cs") (Join-Path $root "src\KnxGroupMonitor\ProductHistory.cs") (Join-Path $root "src\KnxGroupMonitor\ProductCatalog.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ParameterTransfer.cs") `
    (Join-Path $root "src\KnxGroupMonitor\TransferPanel.cs") `
    (Join-Path $root "src\KnxGroupMonitor\DynamicPanel.cs") `
    (Join-Path $root 'src\KnxGroupMonitor\FolderBindings.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionView.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\AddressPresets.cs') (Join-Path $root 'src\KnxGroupMonitor\PresetWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\HiddenBindingsWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\WorkspaceShell.cs') (Join-Path $root 'src\KnxGroupMonitor\CommissionFlow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\DptDecoder.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugPanel.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugSession.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\FunctionBus.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionFields.cs') `
    (Join-Path $root "src\KnxGroupMonitor\CompiledProject.cs") `
    (Join-Path $root "src\KnxGroupMonitor\Workspace.cs") `
    (Join-Path $root "src\KnxGroupMonitor\WorkspaceActions.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ChannelTemplate.cs") (Join-Path $root "src\KnxGroupMonitor\ChannelWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ApplicationImage.cs") `
    (Join-Path $root "src\KnxGroupMonitor\MemoryMap.cs") (Join-Path $root "src\KnxGroupMonitor\MemoryWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ReloadWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\EtsInstance.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ProjectReview.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ProjectData.cs") `
    (Join-Path $root "src\KnxGroupMonitor\BindingTransfer.cs") `
    (Join-Path $root "src\KnxGroupMonitor\BindingEditor.cs") `
    (Join-Path $root "src\KnxGroupMonitor\AddressWindow.cs") `
    (Join-Path $root "src\KnxGroupMonitor\ParameterWindow.cs")
if ($LASTEXITCODE -ne 0) {
    throw "KnxGroupMonitor build failed with exit $LASTEXITCODE"
}

Write-Output "BUILD=PASS"
Write-Output "EXE=$exe"
