# Offline compile of the delivered file against the REAL NinjaTrader 8 assemblies and the user's Custom sources.
# This is NOT NinjaTrader's own compile (it does not add the generated wrapper code or run NinjaTrader's checks),
# but it catches wrong or missing API names, wrong signatures and wrong types against the installed version.
# Uses the C# compiler that ships with the installed .NET SDK; nothing is installed or written outside -OutDir.
# Usage: powershell -File tools/Compile-AgainstNinjaTrader.ps1 [-OutDir <folder>]
param(
    [string]$NtBin = 'C:\Program Files\NinjaTrader 8\bin',
    [string]$NtCustom = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'NinjaTrader 8\bin\Custom'),
    [string]$OutDir = (Join-Path $env:TEMP 'nq-nt-compile')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bundle = Join-Path $root 'src\NQAdaptiveTrendPullbackV1.cs'
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'

foreach ($p in @($NtBin, $NtCustom, $bundle, $fw)) { if (-not (Test-Path -LiteralPath $p)) { throw "Not found: $p" } }
$csc = Get-ChildItem 'C:\Program Files\dotnet\sdk' -Directory | Sort-Object Name -Descending |
       ForEach-Object { Join-Path $_.FullName 'Roslyn\bincore\csc.dll' } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw 'No .NET SDK C# compiler found.' }
New-Item -ItemType Directory -Force $OutDir | Out-Null

$refs = @()
foreach ($n in 'mscorlib','System','System.Core','System.ComponentModel.DataAnnotations','System.Xml','System.Xml.Linq','System.Xaml','System.Drawing','System.Data','System.Net.Http','System.Web.Extensions','System.Windows.Forms') { $refs += Join-Path $fw "$n.dll" }
foreach ($n in 'PresentationCore','PresentationFramework','WindowsBase') { $refs += Join-Path $fw "WPF\$n.dll" }
foreach ($n in 'NinjaTrader.Core','NinjaTrader.Gui') { $refs += Join-Path $NtBin "$n.dll" }
foreach ($pattern in 'SharpDX*.dll','DirectX\SharpDX*.dll','Infralution*.dll','Actipro*.dll','Infragistics*.dll') {
    foreach ($f in (Get-ChildItem (Join-Path $NtBin $pattern) -ErrorAction SilentlyContinue)) { $refs += $f.FullName }
}
$refs = $refs | Where-Object { Test-Path $_ }

# NinjaTrader's own Custom sources define the Strategy base class and the indicators (EMA, ATR, ...).
# Three folders need packages that are not available outside NinjaTrader and are not used by this strategy.
# NinjaTrader.Vendor.cs is created by NinjaTrader's own compile and refers to types this offline check does not load.
$skip = '\\(obj|bin|Backup|Snippet|ShareServices)\\|@StrategyGenerator|@DrawingToolTile|NinjaTrader\.Vendor\.cs|NQAdaptiveTrendPullbackV1'
$custom = Get-ChildItem $NtCustom -Recurse -Filter *.cs | Where-Object { $_.FullName.Substring($NtCustom.Length) -notmatch $skip }

$rsp = @('-nologo','-target:library','-nostdlib+','-langversion:12','-nullable-','-warn:4','-nowarn:1701,1702',"-out:$OutDir\NQAdaptiveTrendPullbackV1.dll")
$rsp += $refs | ForEach-Object { "-r:`"$_`"" }
$rsp += $custom | ForEach-Object { "`"$($_.FullName)`"" }
$rsp += "`"$bundle`""
$rspPath = Join-Path $OutDir 'build.rsp'
[IO.File]::WriteAllLines($rspPath, $rsp)

$out = & 'C:\Program Files\dotnet\dotnet.exe' $csc "@$rspPath" 2>&1 | ForEach-Object { $_.ToString() }
$ntVer = (Get-Item (Join-Path $NtBin 'NinjaTrader.Core.dll')).VersionInfo.FileVersion
Write-Host "NinjaTrader assemblies $ntVer; $($custom.Count) Custom source files; diagnostics: $($out.Count)"
if ($out.Count -gt 0) { $out | ForEach-Object { Write-Host $_ }; exit 1 }
Write-Host 'OK: 0 errors, 0 warnings (offline compile, not NinjaTrader''s own).'
