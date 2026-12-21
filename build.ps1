[CmdletBinding()]
param(
    [switch]$TestBuild,
    [string]$OutFile
)

$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$srcDir = Join-Path $root "src"
$manifest = Join-Path $srcDir "app.manifest"
$windir = $env:WINDIR

$cscCandidates = @(
    (Join-Path $windir "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    (Join-Path $windir "Microsoft.NET\Framework\v4.0.30319\csc.exe")
)
$csc = $null
foreach ($candidate in $cscCandidates) {
    if (Test-Path -LiteralPath $candidate) { $csc = $candidate; break }
}
if (-not $csc) {
    throw ".NET Framework 4.x csc.exe not found. Install .NET Framework 4.8 and run this script again."
}
if (-not (Test-Path -LiteralPath $manifest)) {
    throw "src\app.manifest not found."
}

$fxDir = Split-Path -Parent $csc
$refNames = @(
    "System.dll",
    "System.Core.dll",
    "System.Drawing.dll",
    "System.Windows.Forms.dll",
    "System.Runtime.dll",
    "System.Runtime.WindowsRuntime.dll",
    "System.Runtime.InteropServices.WindowsRuntime.dll",
    "System.IO.Compression.dll",
    "System.IO.Compression.FileSystem.dll"
)
$refs = @()
foreach ($name in $refNames) {
    $path = Join-Path $fxDir $name
    if (-not (Test-Path -LiteralPath $path)) {
        throw "Reference assembly not found: $path"
    }
    $refs += $path
}

$winmdDir = Join-Path $windir "System32\WinMetadata"
$winmdNames = @(
    "Windows.Foundation.winmd",
    "Windows.Graphics.winmd",
    "Windows.Media.winmd",
    "Windows.Storage.winmd",
    "Windows.Globalization.winmd"
)
$winmds = @()
foreach ($name in $winmdNames) {
    $path = Join-Path $winmdDir $name
    if (-not (Test-Path -LiteralPath $path)) {
        throw "Windows metadata not found: $path. Windows 10/11 is required."
    }
    $winmds += $path
}

$sources = @(Get-ChildItem -LiteralPath $srcDir -Filter "*.cs" -File | Sort-Object Name)
if ($sources.Count -eq 0) {
    throw "No source files found in src."
}

if ([string]::IsNullOrWhiteSpace($OutFile)) {
    $name = if ($TestBuild) { "tbh-assistant-test.exe" } else { "tbh-assistant.exe" }
    $outFile = Join-Path $root ("dist\" + $name)
} elseif ([System.IO.Path]::IsPathRooted($OutFile)) {
    $outFile = $OutFile
} else {
    $outFile = Join-Path $root $OutFile
}

$outDir = Split-Path -Parent $outFile
if (-not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
$objDir = Join-Path $root "obj"
if (-not (Test-Path -LiteralPath $objDir)) {
    New-Item -ItemType Directory -Path $objDir -Force | Out-Null
}

$rsp = Join-Path $objDir "build.rsp"
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("/nologo")
$lines.Add("/target:winexe")
$lines.Add("/codepage:65001")
if ($TestBuild) { $lines.Add("/define:SOULTEST") }
$lines.Add('/out:"' + $outFile + '"')
$lines.Add('/win32manifest:"' + $manifest + '"')
foreach ($ref in $refs) { $lines.Add('/r:"' + $ref + '"') }
foreach ($winmd in $winmds) { $lines.Add('/r:"' + $winmd + '"') }
foreach ($source in $sources) { $lines.Add('"' + $source.FullName + '"') }

Set-Content -LiteralPath $rsp -Value $lines -Encoding UTF8
& $csc "@$rsp"
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}

Write-Host ("Build OK: " + $outFile)
