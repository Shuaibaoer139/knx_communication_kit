param(
    [string]$DatabaseRoot = "-",
    [string]$EvidenceZip = "-",
    [switch]$CheckRestoredPir
)
# Offline by default. The optional live test only selects Timer and clicks Inspect.
$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$cfg = Get-Content -LiteralPath "$root\runtime.config.json" -Encoding UTF8 -Raw | ConvertFrom-Json
$dest = (New-Item -ItemType Directory -Force -Path "$root\build\demo-gui-tests").FullName
$bin = "$root\build\preview\project-profiles"
if (!(Test-Path -LiteralPath "$bin\calimero-monitor\DemoDatabaseLoad.class")) {
    & "$root\scripts\build.ps1" -Preview
}
$cp = "$bin\calimero-monitor;$bin\calimero-patch;$($cfg.calimeroRoot)\*"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Get-ChildItem "$root\src\KnxGroupMonitor\*.cs" | ForEach-Object FullName
& $csc /nologo /codepage:65001 /main:DemoCatalogTest "/out:$dest\DemoCatalogTest.exe" `
    "/resource:$root\profiles\verified-demos.zip,KNX.Demos" /reference:System.IO.Compression.dll `
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll @src "$root\tests\DemoCatalogTest.cs"
if ($LASTEXITCODE) { throw "DemoCatalogTest compile failed" }
$options = @($DatabaseRoot,$dest,"-","-",$EvidenceZip)
if ($CheckRestoredPir) { $options += @([string]$cfg.javaExe,$cp) }
& "$dest\DemoCatalogTest.exe" @options
if ($LASTEXITCODE) { throw "DemoCatalogTest failed" }
$javac = Join-Path (Split-Path -Parent $cfg.javaExe) "javac.exe"
& $javac -encoding UTF-8 -cp $cp -d $dest "$root\tests\DemoLoaderTest.java"
if ($LASTEXITCODE) { throw "DemoLoaderTest compile failed" }
& $cfg.javaExe -cp "$dest;$cp" DemoLoaderTest $dest
if ($LASTEXITCODE) { throw "DemoLoaderTest failed" }
