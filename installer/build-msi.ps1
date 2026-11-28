#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Builds an enterprise MSI installer for LiteConnect using WiX Toolset v4+ (optional).
#>
param(
    [string]$Version = "0.2.0",
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$Root       = Split-Path -Parent $PSScriptRoot
$AppProject = [IO.Path]::Combine($Root, "src", "LiteConnect.App", "LiteConnect.App.csproj")
$StageDir   = [IO.Path]::Combine($Root, "publish", "msi-stage-$Runtime")
$OutMsi     = [IO.Path]::Combine($Root, "publish", "LiteConnect-v$Version-$Runtime.msi")
$WxsFile    = Join-Path $PSScriptRoot "LiteConnect.wxs"

Write-Host "Publishing installed-mode binary for $Runtime (no portable.marker)..." -ForegroundColor Cyan
dotnet publish $AppProject `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:Version=$Version `
    -o $StageDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$arch = if ($Runtime -eq "win-arm64") { "arm64" } else { "x64" }
Write-Host "Building MSI ($arch) -> $OutMsi" -ForegroundColor Cyan
wix build $WxsFile `
    -arch $arch `
    -d ProductVersion=$Version `
    -d PublishDir=$StageDir `
    -o $OutMsi

if ($LASTEXITCODE -ne 0) { throw "wix build failed. Ensure WiX v4+ CLI ('dotnet tool install -g wix') is installed." }
Write-Host "[OK] Created $OutMsi" -ForegroundColor Green
