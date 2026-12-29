#Requires -Version 7.4
# Run in a new pwsh process. Synthetic fixtures only, no sign-in or remote changes.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('gaia-action-test-').FullName

function Assert-Blocked([scriptblock] $Check, [string] $Message) {
    try {
        & $Check
        throw 'Expected rejection did not occur.'
    } catch {
        if ($_.Exception.Message -notlike $Message) { throw }
    }
}

function Test-Archive([string[]] $Names, [switch] $WrongDigest) {
    $archive = Join-Path $root ([guid]::NewGuid().ToString() + '.zip')
    $zip = [IO.Compression.ZipFile]::Open($archive, 'Create')
    try {
        foreach ($item in $Names) {
            $writer = $zip.CreateEntry($item).Open()
            $writer.WriteByte(42)
            $writer.Dispose()
        }
    } finally {
        $zip.Dispose()
    }
    $digest = if ($WrongDigest) { '0' * 64 } else { (Get-FileHash $archive).Hash }
    & "$PSScriptRoot/Expand-ReviewedArtifact.ps1" -Product Agent -Stage Payload -Archive $archive -Sha256 $digest -Destination "$archive.out"
}

function gh {
    $global:LASTEXITCODE = 0
    switch ($args[1]) {
        'repos/gaia-framework/gaia-code-windows/actions/artifacts/123' { return $fixtureArtifact | ConvertTo-Json }
        'repos/gaia-framework/gaia-code-windows/actions/runs/42' { return $fixtureRun | ConvertTo-Json }
        'repos/gaia-framework/gaia-code-windows/actions/runs/43' { return $fixtureSign | ConvertTo-Json }
        'repos/gaia-framework/gaia-code-windows/actions/runs/42/artifacts?per_page=100' {
            return @{ artifacts = @($fixtureArtifact, @{ name = 'layout-Code' }) } | ConvertTo-Json -Depth 5
        }
        'repos/gaia-framework/gaia-code-windows/actions/runs/43/artifacts?per_page=100' {
            return @{ artifacts = @(@{ name = 'signed-Code-Payload-43-1' }) } | ConvertTo-Json -Depth 5
        }
        'repos/gaia-framework/gaia-code-windows/actions/artifacts/123/zip' { return 'Test bytes' }
        default { throw 'Unexpected GitHub request.' }
    }
}

function az {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'account') {
        return @{ user = $fixtureUser; id = $env:AZURE_SUBSCRIPTION_ID; tenantId = $env:AZURE_TENANT_ID } | ConvertTo-Json
    }
    if ($args[0] -ne 'rest' -or $args[2] -ne 'get') { throw 'Only metadata reads are allowed.' }
    if ($args[4] -like '*/permissions?api-version=*') {
        return @{ value = @(@{ dataActions = @($fixtureGrant); notDataActions = @() }) } | ConvertTo-Json -Depth 5
    }
    return @{ properties = $fixtureProfile } | ConvertTo-Json
}

try {
    $agent = 'gaia-local-agent.exe'
    $tray = 'Gaia.Agent.Tray.exe'
    Test-Archive @($agent, $tray)
    Assert-Blocked { Test-Archive @($agent, $tray) -WrongDigest } 'Archive does not match*'
    Assert-Blocked { Test-Archive @($agent, $tray, 'extra.dll') } 'Unexpected artifact*'
    Assert-Blocked { Test-Archive @($agent, $agent) } 'Missing, duplicate*'
    Assert-Blocked { Test-Archive @($agent, "../$tray") } 'Missing, duplicate*'

    $env:ARTIFACT_ID = '123'
    $env:BUILD_ID = '42'
    $env:SIGNING_ID = '43'
    $env:PRODUCT = 'Code'
    $env:STAGE = 'Payload'
    $env:GITHUB_SHA = 'a' * 40
    $env:GITHUB_ENV = "$root/env"
    'Test bytes' > "$root/sample"
    $env:APPROVED_HASH = (Get-FileHash "$root/sample").Hash
    $fixtureArtifact = @{
        name = 'unsigned-Code-Payload'; id = 123; expired = $false
        size_in_bytes = 12; digest = "sha256:$env:APPROVED_HASH"
        workflow_run = @{ id = 42; head_sha = $env:GITHUB_SHA }
    }
    $fixtureRun = @{
        id = 42; event = 'workflow_dispatch'; head_branch = 'develop'
        head_sha = $env:GITHUB_SHA; path = '.github/workflows/windows-build.yml'
        conclusion = 'success'; repository = @{ id = 1509513993 }; head_repository = @{ id = 1509513993 }
    }
    $fixtureSign = $fixtureRun.Clone()
    $fixtureSign.id = 43
    $fixtureSign.path = '.github/workflows/windows-signing.yml'
    & "$PSScriptRoot/Test-BuildInputs.ps1"
    if ((Get-Content $env:GITHUB_ENV) -notcontains 'SIGNED_OUTPUT=signed-Code-Payload-43-1') { throw 'Missing signed output.' }
    $readArtifact = { & "$PSScriptRoot/Get-ReviewedArtifact.ps1" -Destination "$root/reviewed.zip" }
    $fixtureArtifact.expired = $true
    Assert-Blocked $readArtifact 'Missing, expired*'
    $fixtureArtifact.expired = $false
    $fixtureRun.event = 'pull_request'
    Assert-Blocked $readArtifact 'Require a successful*'
    $fixtureRun.event = 'workflow_dispatch'
    $fixtureRun.head_repository.id = 4
    Assert-Blocked $readArtifact 'Require a successful*'
    $fixtureRun.head_repository.id = 1509513993
    $fixtureSign.head_sha = 'b' * 40
    Assert-Blocked { & "$PSScriptRoot/Test-BuildInputs.ps1" } 'Run 43 must*'
    & $readArtifact

    $env:AZURE_CLIENT_ID = [guid]::NewGuid().ToString()
    $env:AZURE_SUBSCRIPTION_ID = [guid]::NewGuid().ToString()
    $env:AZURE_TENANT_ID = [guid]::NewGuid().ToString()
    $env:AZURE_SIGNING_ACCOUNT = 'test'
    $env:AZURE_SIGNING_PROFILE = 'test'
    $env:AZURE_SIGNING_RESOURCE_GROUP = 'test'
    $env:AZURE_SIGNING_ENDPOINT = 'https://eus.codesigning.azure.net'
    $env:AZURE_SIGNING_PUBLISHER = 'Test'
    $fixtureUser = @{ type = 'servicePrincipal'; name = $env:AZURE_CLIENT_ID }
    $fixtureGrant = 'Microsoft.CodeSigning/certificateProfiles/Sign/action'
    $fixtureProfile = @{
        status = 'Active'; provisioningState = 'Succeeded'; profileType = 'PublicTrust'
        includeStreetAddress = $false; includePostalCode = $false
    }
    $checkLogin = { & "$PSScriptRoot/Test-ReleaseLogin.ps1" }
    & $checkLogin
    $fixtureProfile.includeStreetAddress = $true
    Assert-Blocked $checkLogin 'Require an active*'
    $fixtureProfile.includeStreetAddress = $false
    $fixtureGrant = 'Microsoft.CodeSigning/identityValidations/read'
    Assert-Blocked $checkLogin 'Missing or indeterminate*'
    $fixtureUser.type = 'user'
    Assert-Blocked $checkLogin 'Expected the dedicated*'
    $releaseFixtures = New-Item -ItemType Directory -Path (Join-Path $root 'release')
    & "$PSScriptRoot/Test-ReleaseGuards.ps1" -FixtureRoot $releaseFixtures.FullName
    Write-Output 'PASS archive, source run, login and signing policy checks.'
} finally {
    if ((Resolve-Path -LiteralPath $root).Path -eq $root -and [IO.Path]::GetFileName($root).StartsWith('gaia-action-test-')) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
