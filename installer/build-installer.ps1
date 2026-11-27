#requires -Version 5.1
param(
    [ValidateSet('x86', 'x64', 'ARM64')]
    [string]$Platform = 'x64',
    [Parameter(Mandatory)]
    [string]$Version,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$arch = $Platform.ToLowerInvariant()
& (Join-Path $root 'publish.ps1') -Runtime "win-$arch" -Version $Version -Zip -SkipTests:$SkipTests

$iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
if (-not $iscc) {
    $iscc = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $iscc) { throw 'Inno Setup 6 not found. Install with: winget install JRSoftware.InnoSetup' }
& $iscc "/DArch=$arch" "/DAppVersion=$Version" (Join-Path $PSScriptRoot 'AzStorageZilla.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }
Write-Host "Built AzStorageZilla-Setup-$arch.exe and AzStorageZilla-win-$arch.zip." -ForegroundColor Green
