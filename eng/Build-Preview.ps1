#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$WindowsRepository,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").ProviderPath
$sdk = (Resolve-Path -LiteralPath "$WindowsRepository/src/Gaia.Sdk/Gaia.Sdk.csproj").ProviderPath
$feed = Join-Path $root 'artifacts/sdk-feed'
$project = [xml](Get-Content "$root/src/GaiaCode.Shared/GaiaCode.Shared.csproj" -Raw)
$reference = $project.SelectSingleNode("//PackageReference[@Include='Gaia.Sdk']")
if ($reference.Version -notmatch '^\[(\d+\.\d+\.\d+-pilot\.\d+)\]$') {
    throw 'The preview requires an exact Gaia.Sdk pilot package pin.'
}
$version = $Matches[1]

dotnet pack $sdk -c Release "-p:PackageVersion=$version" -o $feed
if ($LASTEXITCODE) { throw "Could not pack Gaia.Sdk $version from the companion checkout." }

dotnet restore "$root/src/GaiaCode.sln" --configfile "$root/src/NuGet.Config"
if ($LASTEXITCODE) { throw 'Preview restore failed.' }

dotnet build "$root/src/GaiaCode.sln" -c $Configuration --no-restore
if ($LASTEXITCODE) { throw 'Preview build failed.' }

# NuGet can reuse a cached copy of this unpublished version before it checks source mappings.
$expected = Get-FileHash -LiteralPath "$WindowsRepository/src/Gaia.Sdk/bin/Release/net10.0/Gaia.Sdk.dll"
$actual = Get-FileHash -LiteralPath "$root/src/GaiaCode.WinUI/bin/$Configuration/net10.0-windows10.0.22621.0/win-x64/Gaia.Sdk.dll"
if ($actual.Hash -ne $expected.Hash) {
    throw 'The build reused a different Gaia.Sdk. Set NUGET_PACKAGES to a fresh directory for this checkout and retry.'
}

dotnet test "$root/src/GaiaCode.Tests/GaiaCode.Tests.csproj" -c $Configuration --no-build
if ($LASTEXITCODE) { throw 'Preview tests failed.' }
