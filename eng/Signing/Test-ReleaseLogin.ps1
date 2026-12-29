#Requires -Version 7.4
# A successful token exchange alone does not prove that the profile can sign.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$account = az account show --only-show-errors --output json | ConvertFrom-Json
if ($LASTEXITCODE -or -not $env:AZURE_CLIENT_ID -or $account.user.type -ne 'servicePrincipal' -or
    $account.user.name -ne $env:AZURE_CLIENT_ID -or $account.id -ne $env:AZURE_SUBSCRIPTION_ID -or
    $account.tenantId -ne $env:AZURE_TENANT_ID) {
    throw 'Expected the dedicated release identity in the approved tenant and subscription.'
}

foreach ($value in $env:AZURE_SIGNING_RESOURCE_GROUP, $env:AZURE_SIGNING_ACCOUNT, $env:AZURE_SIGNING_PROFILE) {
    if ($value -notmatch '\A[a-z0-9_-]+\z') { throw 'Invalid release configuration.' }
}
if ($env:AZURE_SIGNING_ENDPOINT -notmatch '\Ahttps://[a-z0-9]+\.codesigning\.azure\.net/?\z' -or
    [string]::IsNullOrWhiteSpace($env:AZURE_SIGNING_PUBLISHER)) {
    throw 'Check the protected endpoint and publisher.'
}

$resource = "https://management.azure.com/subscriptions/$($account.id)/resourceGroups/" +
    "$env:AZURE_SIGNING_RESOURCE_GROUP/providers/Microsoft.CodeSigning/codeSigningAccounts/" +
    "$env:AZURE_SIGNING_ACCOUNT/certificateProfiles/$env:AZURE_SIGNING_PROFILE"
function Get-ReleaseMetadata([string] $Path) {
    $response = az rest --method get --url "$resource$Path" --only-show-errors --output json | ConvertFrom-Json
    if ($LASTEXITCODE -or -not $response) { throw 'Unable to inspect the certificate profile.' }
    return $response
}

$profileInfo = (Get-ReleaseMetadata '?api-version=2025-10-13').properties
if ($profileInfo.status -ne 'Active' -or $profileInfo.provisioningState -ne 'Succeeded' -or
    $profileInfo.profileType -ne 'PublicTrust' -or -not $false.Equals($profileInfo.includeStreetAddress) -or
    -not $false.Equals($profileInfo.includePostalCode)) {
    throw 'Require an active Public Trust profile with street and postal code excluded.'
}

$access = Get-ReleaseMetadata '/providers/Microsoft.Authorization/permissions?api-version=2022-04-01'
$signer = $access.value | Where-Object {
    $_.dataActions -contains 'Microsoft.CodeSigning/certificateProfiles/Sign/action' -and
        -not $_.notDataActions -and -not $_.condition -and -not $_.conditionVersion
}
if (-not $signer -or $access.nextLink) { throw 'Missing or indeterminate profile signer grant.' }
Write-Output 'Verified release identity, signing action and certificate profile privacy.'
