#requires -Version 5.1
<#
.SYNOPSIS
    Downloads and runs the latest AzStorageZilla installer.
.EXAMPLE
    & ([scriptblock]::Create((irm "https://raw.githubusercontent.com/judgewest2000/AzStorageZilla/main/install.ps1")))
#>
[CmdletBinding()]
param(
    [string]$Version = 'latest'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$repo = 'judgewest2000/AzStorageZilla'
$arch = switch ($env:PROCESSOR_ARCHITECTURE) {
    'AMD64' { 'x64' }
    'ARM64' { 'arm64' }
    'x86' { if ($env:PROCESSOR_ARCHITEW6432 -eq 'AMD64') { 'x64' } elseif ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x86' } }
    default { throw "Unsupported architecture: $env:PROCESSOR_ARCHITECTURE" }
}
$assetName = "AzStorageZilla-Setup-$arch.exe"
$api = if ($Version -eq 'latest') { "https://api.github.com/repos/$repo/releases/latest" } else { "https://api.github.com/repos/$repo/releases/tags/$([Uri]::EscapeDataString($Version))" }
$release = Invoke-RestMethod -Uri $api -Headers @{ 'User-Agent' = 'AzStorageZilla-installer' }
$asset = $release.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1
if (-not $asset) { throw "Release $($release.tag_name) has no asset named $assetName." }
if ($asset.digest -notmatch '^sha256:([a-fA-F0-9]{64})$') { throw 'Release asset has no valid SHA-256 digest.' }
$expectedHash = $Matches[1]
$assetUri = [Uri]$asset.browser_download_url
if ($assetUri.Scheme -ne 'https' -or $assetUri.Host -ne 'github.com' -or -not $assetUri.IsDefaultPort -or $assetUri.UserInfo -or
    -not $assetUri.AbsolutePath.StartsWith("/$repo/releases/download/", [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Release asset has an unexpected download URL.'
}
$installer = Join-Path ([IO.Path]::GetTempPath()) ("AzStorageZilla-Setup-" + [guid]::NewGuid().ToString('N') + '.exe')
try {
    Write-Host "Downloading $assetName..." -ForegroundColor Cyan
    Invoke-WebRequest -Uri $assetUri.AbsoluteUri -OutFile $installer -UseBasicParsing
    if ((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne $expectedHash) { throw 'Downloaded installer failed its SHA-256 check.' }
    $process = Start-Process -FilePath $installer -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Installer exited with code $($process.ExitCode)." }
}
finally {
    if (Test-Path -LiteralPath $installer) { Remove-Item -LiteralPath $installer -Force }
}
