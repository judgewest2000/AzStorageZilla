<#
.SYNOPSIS
    Tests and publishes a self-contained AzStorageZilla build.
.EXAMPLE
    .\publish.ps1 -Runtime win-x64 -Version 1.0.0 -Zip
#>
param(
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')]
    [string]$Runtime = 'win-x64',
    [string]$Version = '1.0.0',
    [switch]$Zip,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$output = Join-Path $PSScriptRoot "publish\$Runtime"
$platform = $Runtime.Substring(4)

if (-not $SkipTests) {
    dotnet test tests\AzStorageZilla.Tests -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
dotnet publish src\AzStorageZilla\AzStorageZilla.csproj "-p:Version=$Version" `
    -c Release -r $Runtime "-p:Platform=$platform" --self-contained true `
    -p:PublishReadyToRun=true -p:DebugType=none -o $output -nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

if ($Zip) {
    $zipPath = Join-Path $PSScriptRoot "publish\AzStorageZilla-$Runtime.zip"
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Compress-Archive -Path "$output\*" -DestinationPath $zipPath
    Write-Host "Zipped to $zipPath"
}
Write-Host "Published to $output\AzStorageZilla.exe" -ForegroundColor Green
