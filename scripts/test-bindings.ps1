param(
    [Parameter(Mandatory=$true)][string]$PirProject,
    [Parameter(Mandatory=$true)][string]$PirSnapshot,
    [Parameter(Mandatory=$true)][string]$PirTables,
    [Parameter(Mandatory=$true)][string]$SwitchProject
)
# Replay captured files only. No device connection or real writes.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$config = Get-Content (Join-Path $root 'runtime.config.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$bin=Split-Path $config.javaExe
$build=Join-Path $root 'build\binding-tests'
New-Item -ItemType Directory -Force -Path $build | Out-Null
$libs=(Get-ChildItem -LiteralPath $config.calimeroRoot -Filter '*.jar'| ForEach-Object FullName) -join ';'
$java=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\CalimeroGroupMonitor') -Filter '*.java'|ForEach-Object FullName)
$java+=@('PirBindingTest','TableUpdateTest') | ForEach-Object {Join-Path $root "tests\$_.java"}
& (Join-Path $bin 'javac.exe') -encoding UTF-8 -cp $libs -d $build @java
if ($LASTEXITCODE) {throw 'Binding Java build failed'}
& $config.javaExe -cp "$build;$libs" PirBindingTest $PirTables
if ($LASTEXITCODE) {throw 'Binding replacement test failed'}
& $config.javaExe -cp "$build;$libs" TableUpdateTest $PirTables $build
if ($LASTEXITCODE) {throw 'Multiple association test failed'}
$cs=@(Get-ChildItem -LiteralPath (Join-Path $root 'src\KnxGroupMonitor') -Filter '*.cs'|ForEach-Object FullName)
$cs+=Join-Path $root 'tests\BindingTest.cs'
$exe=Join-Path $build 'BindingTest.exe'
$refs=@('/reference:System.IO.Compression.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll')
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe /main:BindingTest "/out:$exe" @refs @cs
if ($LASTEXITCODE) {throw 'Binding test build failed'}
& $exe $PirProject $PirSnapshot $PirTables $SwitchProject
if ($LASTEXITCODE) {throw 'Binding GUI or model check failed'}
$shortcuts=Join-Path $build 'ShortcutTest.exe'
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe /main:ShortcutTest "/out:$shortcuts" @refs @cs (Join-Path $root 'tests\ShortcutTest.cs')
if ($LASTEXITCODE) {throw 'Shortcut test build failed'}
& $shortcuts $PirProject $PirSnapshot $PirTables $SwitchProject
if ($LASTEXITCODE) {throw 'Shortcut tests failed'}
python -B "$root\scripts\check-switch-shortcuts.py" $SwitchProject "$build\switch.xml" "$build\switch-audit.csv"
if ($LASTEXITCODE) {throw 'Independent 31C5 switch fixture check failed'}
$channels=Join-Path $build 'ChannelTemplateTest.exe'
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe /main:ChannelTemplateTest "/out:$channels" @refs @cs (Join-Path $root 'tests\ChannelTemplateTest.cs')
if($LASTEXITCODE){throw 'Channel template test compile failed'}
& $channels $SwitchProject "$build\channel-fixtures"
if($LASTEXITCODE){throw 'Channel template tests failed'}
$hidden=Join-Path $build 'HiddenLinksTest.exe'
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe' /nologo /codepage:65001 /target:exe /main:HiddenLinksTest "/out:$hidden" @refs @cs (Join-Path $root 'tests\HiddenLinksTest.cs')
if ($LASTEXITCODE) {throw 'Hidden links test build failed'}
& $hidden $PirProject $PirSnapshot $PirTables $SwitchProject $build
if ($LASTEXITCODE) {throw 'Hidden links checks failed'}
