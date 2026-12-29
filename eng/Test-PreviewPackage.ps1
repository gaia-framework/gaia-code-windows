#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ProductVersion
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$publish = Join-Path $root "artifacts/preview-$([Guid]::NewGuid())"

dotnet publish "$root/src/GaiaCode.WinUI/GaiaCode.WinUI.csproj" --no-restore -c Release -o $publish
if ($LASTEXITCODE) { throw 'WinUI publish failed.' }

$app = [Diagnostics.FileVersionInfo]::GetVersionInfo("$publish/GaiaCode.dll")
if ($app.ProductVersion.Split('+')[0] -cne $env:GaiaCodeVersion) {
    throw "Expected WinUI $env:GaiaCodeVersion, found $($app.ProductVersion)."
}

dotnet build "$root/Installer/GaiaCode.wixproj" -t:Rebuild -c Release "-p:CodeDirectory=$publish"
if ($LASTEXITCODE) { throw 'WiX build failed.' }

$receipt = @{}
& "$root/Installer/test/Test-Package.ps1" -Published $publish -Receipt $receipt
if ($receipt.ProductVersion -cne $ProductVersion) {
    throw "Expected MSI $ProductVersion, found $($receipt.ProductVersion)."
}

Write-Output "Verified WinUI $env:GaiaCodeVersion and MSI $ProductVersion."
