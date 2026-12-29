#Requires -Version 7.4
# Verify both runs before restoring their artifacts on the packaging worker.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
function Get-BuildRun([string] $Id, [string] $Workflow) {
    if ($Id -notmatch '\A[1-9][0-9]{0,18}\z') { throw 'Expected a numeric run ID.' }
    $path = "repos/gaia-framework/gaia-code-windows/actions/runs/$Id"
    $run = gh api $path | ConvertFrom-Json
    if ($LASTEXITCODE -or $run.head_repository.id -ne 1509513993 -or $run.head_branch -cne 'develop' -or
        $run.path -cne ".github/workflows/$Workflow.yml" -or $run.event -cne 'workflow_dispatch' -or
        $run.conclusion -cne 'success' -or $run.head_sha -cne $env:GITHUB_SHA) {
        throw "Run $Id must be a successful $Workflow dispatch on the current develop commit."
    }
    $result = gh api "$path/artifacts?per_page=100" | ConvertFrom-Json
    if ($LASTEXITCODE -or $result.total_count -gt 100) { throw 'Unable to verify run artifacts.' }
    return $result.artifacts | Where-Object { -not $_.expired }
}

$build = @(Get-BuildRun $env:BUILD_ID 'windows-build')
$signing = @(Get-BuildRun $env:SIGNING_ID 'windows-signing')
$payload = @($build | Where-Object name -CEQ "unsigned-$env:PRODUCT-Payload")
$layout = @($build | Where-Object name -CEQ "layout-$env:PRODUCT")
$signed = @($signing | Where-Object { $_.name -cmatch "^signed-$env:PRODUCT-Payload-$env:SIGNING_ID-[0-9]+$" })
if ($payload.Count -ne 1 -or $layout.Count -ne 1 -or $signed.Count -ne 1 -or
    $payload[0].digest -notmatch '\Asha256:([0-9a-f]{64})\z') {
    throw 'Require one matching layout, payload and signed artifact. Use a new dispatch for retries.'
}
"PAYLOAD_HASH=$($payload[0].digest.Substring(7))" | Add-Content -LiteralPath $env:GITHUB_ENV
"SIGNED_OUTPUT=$($signed[0].name)" | Add-Content -LiteralPath $env:GITHUB_ENV
