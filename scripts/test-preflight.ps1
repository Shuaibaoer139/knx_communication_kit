param([string[]]$Samples = @(), [string]$PirProject)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$config = Get-Content (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$bin = Split-Path $config.javaExe
$build = Join-Path $root 'build\tests'
New-Item -ItemType Directory -Force -Path $build | Out-Null
$libs = (Get-ChildItem -LiteralPath $config.calimeroRoot -Filter '*.jar' | ForEach-Object FullName) -join ';'
& (Join-Path $bin 'javac.exe') -encoding UTF-8 -cp $libs -d $build `
    (Join-Path $root 'src\CalimeroGroupMonitor\DeviceDescriptor.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\KitUsb.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\CalimeroGroupMonitor.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\PirTableUpdate.java') (Join-Path $root 'src\CalimeroGroupMonitor\PirBindings.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\PirPartial.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\PirApplicationLoad.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\PirCycleTrial.java') (Join-Path $root 'src\CalimeroGroupMonitor\PirParameters.java') `
    (Join-Path $root 'tests\PirParametersTest.java') `
    (Join-Path $root 'src\CalimeroGroupMonitor\KnxAddressTask.java') (Join-Path $root 'tests\KnxAddressTest.java') `
    (Join-Path $root 'tests\DeviceInfoTest.java')
if ($LASTEXITCODE) { throw 'Java test build failed' }
& $config.javaExe -cp "$build;$libs" DeviceInfoTest
if ($LASTEXITCODE) { throw 'Device info tests failed' }
& $config.javaExe -cp "$build;$libs" PirParametersTest $build
if ($LASTEXITCODE) { throw 'PIR transfer tests failed' }
& $config.javaExe -cp "$build;$libs" KnxAddressTest
if ($LASTEXITCODE) { throw 'Address tests failed' }
$exe = Join-Path $build 'PreflightTests.exe'
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe /main:PreflightTests "/out:$exe" `
    /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    "/resource:$root\profiles\verified-demos.zip,KNX.Demos" `
    (Join-Path $root 'src\KnxGroupMonitor\DemoCatalog.cs') (Join-Path $root 'src\KnxGroupMonitor\DemoWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\KnxGroupMonitor.cs') (Join-Path $root 'src\KnxGroupMonitor\Preflight.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\RegressionWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ParameterEditor.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\DynamicModel.cs') (Join-Path $root 'src\KnxGroupMonitor\DynamicPanel.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ParameterCodec.cs') (Join-Path $root 'src\KnxGroupMonitor\MergedProduct.cs') (Join-Path $root 'src\KnxGroupMonitor\SystemBDefinition.cs') (Join-Path $root 'src\KnxGroupMonitor\SystemBProcedure.cs') (Join-Path $root 'src\KnxGroupMonitor\LayoutInspector.cs') (Join-Path $root 'src\KnxGroupMonitor\DeviceHome.cs') (Join-Path $root 'src\KnxGroupMonitor\ProductHistory.cs') (Join-Path $root 'src\KnxGroupMonitor\ProductCatalog.cs') (Join-Path $root 'src\KnxGroupMonitor\ParameterTransfer.cs') (Join-Path $root 'src\KnxGroupMonitor\TransferPanel.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\CompiledProject.cs') (Join-Path $root 'src\KnxGroupMonitor\Workspace.cs') (Join-Path $root 'src\KnxGroupMonitor\WorkspaceActions.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ApplicationImage.cs') (Join-Path $root 'src\KnxGroupMonitor\ReloadWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\EtsInstance.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ProjectReview.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ProjectData.cs') (Join-Path $root 'src\KnxGroupMonitor\BindingEditor.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ProjectShortcuts.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\FolderBindings.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionView.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\AddressPresets.cs') (Join-Path $root 'src\KnxGroupMonitor\PresetWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\HiddenBindingsWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\WorkspaceShell.cs') (Join-Path $root 'src\KnxGroupMonitor\CommissionFlow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\DptDecoder.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugPanel.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugSession.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\FunctionBus.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionFields.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ChannelTemplate.cs') (Join-Path $root 'src\KnxGroupMonitor\ChannelWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\MemoryMap.cs') (Join-Path $root 'src\KnxGroupMonitor\MemoryWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\BindingTransfer.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\AddressWindow.cs') `
    (Join-Path $root 'src\KnxGroupMonitor\ParameterWindow.cs') `
    (Join-Path $root 'tests\PreflightTests.cs')
if ($LASTEXITCODE) { throw 'UI test build failed' }
& $exe
if ($LASTEXITCODE) { throw 'Preflight tests failed' }
if ($PirProject) {
    $editor = Join-Path $build 'ParameterEditorTest.exe'
    & 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe "/out:$editor" `
        /reference:System.IO.Compression.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        "/resource:$root\profiles\verified-demos.zip,KNX.Demos" `
        (Join-Path $root 'src\KnxGroupMonitor\DemoCatalog.cs') (Join-Path $root 'src\KnxGroupMonitor\DemoWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\Preflight.cs') (Join-Path $root 'src\KnxGroupMonitor\ParameterEditor.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\DynamicModel.cs') (Join-Path $root 'src\KnxGroupMonitor\DynamicPanel.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ParameterCodec.cs') (Join-Path $root 'src\KnxGroupMonitor\MergedProduct.cs') (Join-Path $root 'src\KnxGroupMonitor\SystemBDefinition.cs') (Join-Path $root 'src\KnxGroupMonitor\SystemBProcedure.cs') (Join-Path $root 'src\KnxGroupMonitor\LayoutInspector.cs') (Join-Path $root 'src\KnxGroupMonitor\DeviceHome.cs') (Join-Path $root 'src\KnxGroupMonitor\ProductHistory.cs') (Join-Path $root 'src\KnxGroupMonitor\ProductCatalog.cs') (Join-Path $root 'src\KnxGroupMonitor\ParameterTransfer.cs') (Join-Path $root 'src\KnxGroupMonitor\TransferPanel.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\CompiledProject.cs') (Join-Path $root 'src\KnxGroupMonitor\Workspace.cs') (Join-Path $root 'src\KnxGroupMonitor\WorkspaceActions.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ApplicationImage.cs') (Join-Path $root 'src\KnxGroupMonitor\ReloadWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\EtsInstance.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ProjectReview.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ProjectData.cs') (Join-Path $root 'src\KnxGroupMonitor\BindingEditor.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ProjectShortcuts.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\FolderBindings.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionView.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\AddressPresets.cs') (Join-Path $root 'src\KnxGroupMonitor\PresetWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\HiddenBindingsWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\WorkspaceShell.cs') (Join-Path $root 'src\KnxGroupMonitor\CommissionFlow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\DptDecoder.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugPanel.cs') (Join-Path $root 'src\KnxGroupMonitor\DebugSession.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\FunctionBus.cs') (Join-Path $root 'src\KnxGroupMonitor\FunctionFields.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ChannelTemplate.cs') (Join-Path $root 'src\KnxGroupMonitor\ChannelWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\MemoryMap.cs') (Join-Path $root 'src\KnxGroupMonitor\MemoryWindow.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\BindingTransfer.cs') `
        (Join-Path $root 'src\KnxGroupMonitor\ParameterWindow.cs') (Join-Path $root 'tests\ParameterEditorTest.cs')
    if ($LASTEXITCODE) { throw 'Editor test build failed' }
    & $editor $PirProject
    if ($LASTEXITCODE) { throw 'Editor tests failed' }
}
if ($Samples.Count) {
    & $exe @Samples
    if ($LASTEXITCODE) { throw 'Sample inspection failed' }
}
