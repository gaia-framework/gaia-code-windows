#Requires -Version 7.4
# Packaging runs outside the signing job and has no Azure credentials.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Code', 'Agent')][string] $Product,
    [string] $CodeRepository = "$PSScriptRoot/../..",
    [string] $AgentRepository,
    [Parameter(Mandatory)][string] $Published,
    [Parameter(Mandatory)][string] $Signed,
    [Parameter(Mandatory)][string] $Publisher,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9]+\.[0-9]+\.[0-9]+\z')][string] $Version,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-f]{64}\z')][string] $ExpectedArchive
)

$ErrorActionPreference = 'Stop'
$layout = (Resolve-Path -LiteralPath $Published).ProviderPath
$receipt = Get-Content -LiteralPath (Join-Path $Signed 'verification.json') -Raw | ConvertFrom-Json -AsHashtable
if ($Product -eq 'Code') {
    $names = 'GaiaCode.exe', 'GaiaCode.dll', 'GaiaCode.Shared.dll', 'Gaia.Sdk.dll'
    $entry = 'GaiaCode.exe'
} else {
    $names = 'gaia-local-agent.exe', 'Gaia.Agent.Tray.exe'
    $entry = 'Gaia.Agent.Tray.exe'
}
if ($receipt.ApprovedArchive -ne $ExpectedArchive -or $receipt.Verified.Count -ne $names.Count -or
    $receipt.Unsigned.Count -ne $names.Count) {
    throw 'The signed output does not match the requested build.'
}

foreach ($name in $names) {
    $unsigned = Join-Path $layout $name
    $replacement = Join-Path $Signed $name
    $record = @($receipt.Verified | Where-Object { $_.File -ceq $name })
    $auth = Get-AuthenticodeSignature -LiteralPath $replacement
    if ($record.Count -ne 1 -or $record[0].Publisher -cne $Publisher -or
        $receipt.Unsigned[$name] -ne (Get-FileHash -LiteralPath $unsigned).Hash -or
        $record[0].SHA256 -ne (Get-FileHash -LiteralPath $replacement).Hash -or
        $auth.Status -ne 'Valid' -or -not $auth.TimeStamperCertificate -or
        $auth.SignerCertificate.GetNameInfo('SimpleName', $false) -cne $Publisher) {
        throw "Unverified replacement for $name."
    }
}
$appVersion = (Get-Item -LiteralPath (Join-Path $Signed $entry)).VersionInfo.ProductVersion
if (($appVersion -split '\+')[0] -ne $Version) {
    throw 'Installer version must match the signed app.'
}
foreach ($name in $names) {
    Copy-Item -LiteralPath (Join-Path $Signed $name) -Destination (Join-Path $layout $name) -Force
}
if ($Product -eq 'Agent') {
    $installer = (Resolve-Path "$AgentRepository/apps/local-agent/installers/windows").ProviderPath
    dotnet build "$installer/GaiaAgent.wixproj" -c Release -t:Rebuild "-p:AgentDirectory=$layout" "-p:TrayDirectory=$layout" "-p:ProductVersion=$Version"
    if ($LASTEXITCODE) { throw 'Agent packaging failed.' }
    $msi = "$installer/bin/Release/GaiaLocalAgent-preview-x64.msi"
    $wix = "$HOME/.nuget/packages/wixtoolset.sdk/5.0.2/tools/net472/x64/wix.exe"
    $extract = [IO.Directory]::CreateTempSubdirectory('gaia-package-check-').FullName
    try {
        & $wix msi decompile $msi -x "$extract/files" -o "$extract/package.wxs"
        if ($LASTEXITCODE) { throw 'Could not verify packaged agent.' }
        foreach ($name in $names) {
            $id = if ($name -eq $entry) { 'TrayExe' } else { 'AgentExe' }
            if ((Get-FileHash "$extract/files/File/$id").Hash -ne (Get-FileHash "$layout/$name").Hash) {
                throw "Packaged file differs from the signed payload: $name"
            }
        }
    } finally {
        if ((Resolve-Path -LiteralPath $extract).Path -eq $extract -and [IO.Path]::GetFileName($extract).StartsWith('gaia-package-check-')) {
            Remove-Item -LiteralPath $extract -Recurse -Force
        }
    }
    return
}
$installer = (Resolve-Path "$CodeRepository/Installer").ProviderPath
dotnet build "$installer/GaiaCode.wixproj" -c Release -t:Rebuild "-p:CodeDirectory=$layout" "-p:ProductVersion=$Version"
if ($LASTEXITCODE) { throw 'WiX packaging failed.' }
& "$installer/test/Test-Package.ps1" -Published $layout
