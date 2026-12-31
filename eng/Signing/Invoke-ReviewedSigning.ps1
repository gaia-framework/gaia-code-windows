#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Code', 'Agent')][string] $Product,
    [Parameter(Mandatory)][ValidateSet('Payload', 'Installer')][string] $Stage,
    [Parameter(Mandatory)][string] $Archive,
    [Parameter(Mandatory)][string] $Sha256,
    [Parameter(Mandatory)][string] $Tools,
    [Parameter(Mandatory)][string] $Destination,
    [switch] $Sign
)

$ErrorActionPreference = 'Stop'
& "$PSScriptRoot/Expand-ReviewedArtifact.ps1" -Product $Product -Stage $Stage -Archive $Archive -Sha256 $Sha256 -Destination $Destination
$files = @(Get-ChildItem -LiteralPath $Destination -File)
$sdk = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe' |
    Sort-Object FullName -Descending | Select-Object -First 1
$options = @{
    SignTool = $sdk.FullName
    Dlib = Join-Path $Tools 'client/bin/x64/Azure.CodeSigning.Dlib.dll'
    Tenant = $env:AZURE_TENANT_ID
    Subscription = $env:AZURE_SUBSCRIPTION_ID
    Endpoint = $env:AZURE_SIGNING_ENDPOINT
    Account = $env:AZURE_SIGNING_ACCOUNT
    Profile = $env:AZURE_SIGNING_PROFILE
    Publisher = $env:AZURE_SIGNING_PUBLISHER
}
$hashes = @{}
foreach ($file in $files) {
    $hashes[$file.Name] = (Get-FileHash -LiteralPath $file.FullName).Hash
    & "$Tools/Invoke-ArtifactSigning.ps1" @options -File $file.FullName -ExpectedSha256 $hashes[$file.Name]
}
if (-not $Sign) { return }

# This is the only path that requests signatures. Do not sign build scripts,
# third-party dependencies, branch builds or any file outside the reviewed ZIP.
& "$PSScriptRoot/Test-ReleaseLogin.ps1"
$receipts = foreach ($file in $files) {
    if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $hashes[$file.Name]) {
        throw 'A staged file changed after review.'
    }
    & "$Tools/Invoke-ArtifactSigning.ps1" @options -File $file.FullName -ExpectedSha256 $hashes[$file.Name] -Sign | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
    if ($Stage -eq 'Installer') {
        & "$Tools/Test-SignedInstaller.ps1" -Package $file.FullName -Product $Product -Publisher $options.Publisher -Wix "$Tools/wix/tools/net472/x64/wix.exe"
    } else {
        [pscustomobject]@{
            File = $file.Name
            Publisher = $options.Publisher
            SHA256 = (Get-FileHash -LiteralPath $file.FullName).Hash
        }
    }
}
@{
    ApprovedArchive = $Sha256
    Unsigned = $hashes
    Verified = @($receipts)
    WorkflowRevision = $env:GITHUB_SHA
    Run = $env:GITHUB_RUN_ID
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $Destination 'verification.json')
