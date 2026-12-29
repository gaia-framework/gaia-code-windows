#Requires -Version 7.4
# Run from Test-SigningGuards in its disposable directory. No network or signing.
[CmdletBinding()]
param([Parameter(Mandatory)][string] $FixtureRoot)

$ErrorActionPreference = 'Stop'
$env:GITHUB_SHA = 'a' * 40
$env:RELEASE_SHA = 'b' * 40
$env:RELEASE_TAG = 'v1.2.3'
$env:ARTIFACT_ID = '123'
$env:APPROVED_HASH = 'c' * 64
$env:EXPECTED_RELEASE = '101'
$tree = 'd' * 40
$source = @{ tree = @{ sha = $tree } }
$tag = @{ object = @{ type = 'commit'; sha = $env:RELEASE_SHA } }
$history = @{ merge_base_commit = @{ sha = $env:RELEASE_SHA } }
$release = @{ id = 101; immutable = $false; tag_name = 'v1.2.3'; draft = $false; prerelease = $false; published_at = '2026-01-01'; assets = @() }
$artifact = @{
    id = 123; expired = $false; size_in_bytes = 500; digest = "sha256:$env:APPROVED_HASH"
    workflow_run = @{ id = 42; head_sha = $env:GITHUB_SHA }; name = 'signed-Code-Installer-42-1'
}
$run = @{
    id = 42; repository = @{ id = 1509513993 }; head_repository = @{ id = 1509513993 }
    event = 'workflow_dispatch'; head_branch = 'develop'; head_sha = $env:GITHUB_SHA
    path = '.github/workflows/windows-signing.yml'; conclusion = 'success'; run_attempt = 1
}
$expectedName = 'GaiaCode-v1.2.3-x64.msi'
$requests = @{ uploads = 0 }
$api = 'repos/gaia-framework/gaia-code-windows'

function gh {
    $global:LASTEXITCODE = 0
    switch ($args[1]) {
        "$api/git/ref/tags/v1.2.3" { return $tag | ConvertTo-Json }
        "$api/git/commits/$env:RELEASE_SHA" { return $source | ConvertTo-Json }
        "$api/git/commits/$env:GITHUB_SHA" { return @{ tree = @{ sha = $tree } } | ConvertTo-Json }
        "$api/compare/$env:RELEASE_SHA...main" { return $history | ConvertTo-Json }
        "$api/releases/tags/v1.2.3" { return $release | ConvertTo-Json }
        "$api/actions/artifacts/123" { return $artifact | ConvertTo-Json }
        "$api/actions/runs/42" { return $run | ConvertTo-Json }
        '--method' {
            if ($args[2] -cne 'POST' -or $args[3] -cne "https://uploads.github.com/$api/releases/101/assets?name=$expectedName" -or
                $args[4] -cne '--input' -or $args[5] -cne $expectedFile) {
                throw 'Unexpected upload request.'
            }
            $requests.uploads++
            return @{ state = 'uploaded'; name = $expectedName; digest = "sha256:$env:EXPECTED_DIGEST" } | ConvertTo-Json
        }
        default { throw "Unexpected GitHub request $args." }
    }
}

$check = { & "$PSScriptRoot/Get-ReleaseRequest.ps1" }
$request = & $check
if ($request.Version -cne '1.2.3' -or $request.Name -cne $expectedName) { throw 'Invalid release plan.' }

$env:RELEASE_TAG = 'v01.2.3'
Assert-Blocked $check 'Specify a stable*'
$env:RELEASE_TAG = 'v1.2.3'
$tag.object.sha = 'e' * 40
Assert-Blocked $check 'The source tag*'
$tag.object.sha = $env:RELEASE_SHA
$history.merge_base_commit.sha = 'e' * 40
Assert-Blocked $check 'The source release*'
$history.merge_base_commit.sha = $env:RELEASE_SHA
$source.tree.sha = 'f' * 40
Assert-Blocked $check 'The develop source*'
$source.tree.sha = $tree
$release.draft = $true
Assert-Blocked $check 'Expected a published*'
$release.draft = $false
$release.immutable = $true
Assert-Blocked $check 'Expected a published*'
$release.immutable = $false
$release.assets = @(@{ name = 'existing.msi' })
Assert-Blocked $check 'Expected a published*'
$release.assets = @()
$artifact.expired = $true
Assert-Blocked $check 'Expected the reviewed*'
$artifact.expired = $false
$artifact.name = 'signed-Agent-Installer-42-1'
Assert-Blocked $check 'Expected the first*'
$artifact.name = 'signed-Code-Installer-42-1'
$run.head_repository.id = 5
Assert-Blocked $check 'Expected the first*'
$run.head_repository.id = 1509513993
$run.event = 'pull_request'
Assert-Blocked $check 'Expected the first*'
$run.event = 'workflow_dispatch'
$run.conclusion = 'failure'
Assert-Blocked $check 'Expected the first*'
$run.conclusion = 'success'
$run.run_attempt = 2
Assert-Blocked $check 'Expected the first*'
$run.run_attempt = 1

$expectedFile = Join-Path $FixtureRoot $expectedName
Set-Content -LiteralPath $expectedFile -Value 'Test bytes'
$publish = { & "$PSScriptRoot/Publish-ReleaseMsi.ps1" -Directory $FixtureRoot }
$env:EXPECTED_DIGEST = '0' * 64
Assert-Blocked $publish 'The release or installer*'
$env:EXPECTED_DIGEST = (Get-FileHash -LiteralPath $expectedFile).Hash.ToLowerInvariant()
$release.id = 102
Assert-Blocked $publish 'The release or installer*'
$release.id = 101
& $publish | Out-Null
if ($requests.uploads -ne 1) { throw 'Expected one synthetic upload.' }

$archive = Join-Path $FixtureRoot 'reviewed.zip'
$msi = Join-Path $FixtureRoot 'GaiaCode-preview-x64.msi'
$receipt = Join-Path $FixtureRoot 'verification.json'
Copy-Item -LiteralPath $expectedFile -Destination $msi
Set-Content -LiteralPath $receipt -Value '{}'
Compress-Archive -LiteralPath $msi,$receipt -DestinationPath $archive
$env:APPROVED_HASH = (Get-FileHash -LiteralPath $archive).Hash
Assert-Blocked {
    & "$PSScriptRoot/Get-VerifiedReleaseMsi.ps1" -Request $request -Archive $archive -Tools $FixtureRoot -Destination "$FixtureRoot/stage"
} 'The signed installer receipt*'
Assert-Blocked {
    & "$PSScriptRoot/Expand-ReviewedArtifact.ps1" -Product Code -Stage Installer -Archive $archive `
        -Sha256 $env:APPROVED_HASH -Destination "$FixtureRoot/rejected"
} 'Unexpected artifact contents*'
Write-Output 'PASS release tag, source, signing origin, archive, receipt, upload identity and no-overwrite checks.'
